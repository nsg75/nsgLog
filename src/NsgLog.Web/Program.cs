using System.Globalization;
using System.Security.Claims;
using MatPlatform;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using NsgLog.Web.Data;
using NsgLog.Web.Endpoints;
using NsgLog.Web.Infrastructure;
using NsgLog.Web.Platform;
using NsgLog.Web.Services;
using NsgLog.Web.Storage;

var builder = WebApplication.CreateBuilder(args);

var paths = NsgPaths.Resolve(builder.Configuration, builder.Environment.ContentRootPath);
paths.EnsureDirectories();
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton<SeriesStore>();
builder.Services.AddSingleton<IconSprite>();
builder.Services.AddScoped<LogService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<ComparisonService>();

// The Mat platform contract (MatDesign docs/PLATFORM.md): MAT_API_KEY, the optional MATIDENTITY_* variables and what MatOS sets
// (MAT_FRAME_ANCESTORS, MAT_PUBLIC_URL, MAT_INTERNAL_URL). MatPlatform (a copy in MatPlatform/) serves /api; NsgPlatform describes nsgLog.
var platform = builder.AddMatPlatform<NsgPlatform>(NsgPlatform.Describe, options =>
{
    options.DataDirectory = paths.DataRoot;
    options.ConnectionsAccess = http => Task.FromResult(http.User.IsInRole(Roles.Admin));
    options.UiLanguage = _ => "de";
});

builder.Services.AddDbContext<AppDbContext>(o => o.UseSqlite(paths.ConnectionString));

// Keys must survive a restart of the container, else every cookie breaks.
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(paths.KeysDirectory))
    .SetApplicationName("nsgLog");

builder.Services.AddAuthentication(NsgAuth.Scheme)
    .AddCookie(NsgAuth.Scheme, options =>
    {
        options.Cookie.Name = "nsglog.auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.LoginPath = "/Account/Login";
        options.LogoutPath = "/Account/Logout";
        options.AccessDeniedPath = "/AccessDenied";
        options.ReturnUrlParameter = "returnUrl";
        options.ExpireTimeSpan = NsgAuth.SessionLifetime;
        options.SlidingExpiration = true;
        options.Events.OnValidatePrincipal = async context =>
        {
            // A session that ended (sign-out, MatIdentity's back-channel logout) signs the request out.
            var session = context.Principal?.FindFirstValue(NsgAuth.SessionClaim);
            var accounts = context.HttpContext.RequestServices.GetRequiredService<AccountService>();
            if (session is null || !await accounts.IsSessionActiveAsync(session))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(NsgAuth.Scheme);
            }
        };
        options.Events.OnRedirectToLogin = context => ApiStatusOrRedirect(context, StatusCodes.Status401Unauthorized);
        options.Events.OnRedirectToAccessDenied = context => ApiStatusOrRedirect(context, StatusCodes.Status403Forbidden);
    })
    // The sign-in through MatIdentity, only when MATIDENTITY_AUTHORITY is set.
    .AddMatIdentitySignIn<NsgIdentityUsers>(platform, o => o.CookieScheme = NsgAuth.Scheme);

builder.Services.AddAuthorization(o => o.AddPolicy(Roles.Admin, p => p.RequireRole(Roles.Admin)));
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    // Administration: who uses nsgLog and its connections, never the content of others.
    options.Conventions.AuthorizeFolder("/Admin", Roles.Admin);
    options.Conventions.AllowAnonymousToPage("/Account/Login");
    options.Conventions.AllowAnonymousToPage("/Account/Logout");
    options.Conventions.AllowAnonymousToPage("/AccessDenied");
    options.Conventions.AllowAnonymousToPage("/Error");
    // The view of one log: open to everyone with its link while the log is public (the page checks it).
    options.Conventions.AllowAnonymousToPage("/Logs/View");
    // A saved comparison: open with its link while it is public (the page checks it).
    options.Conventions.AllowAnonymousToPage("/Compare/View");
});

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    // Numbers posted by forms are invariant ("12.5"); the pages format with an explicit culture.
    options.SetDefaultCulture(CultureInfo.InvariantCulture.Name);
    options.SupportedCultures = [CultureInfo.InvariantCulture];
    options.SupportedUICultures = [CultureInfo.InvariantCulture];
    options.RequestCultureProviders.Clear();
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    // Behind Matcad, whose address in the Docker network is not fixed. Only address and scheme: Matcad passes the host as it is.
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = LogService.MaxFileBytes + 1024 * 1024);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = LogService.MaxFileBytes + 1024 * 1024);

// The sign-in form is sent at most a few times a minute from the same address.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(SubmitLimit.Policy, SubmitLimit.Partition);
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.EnsureCreatedAsync();
    // Tables and columns a later version added (an existing database keeps its data).
    var added = await SchemaUpgrader.UpgradeAsync(db);
    foreach (var name in added) app.Logger.LogInformation("Added {Name} to the database", name);
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    await scope.ServiceProvider.GetRequiredService<AccountService>()
        .SeedAsync(app.Configuration["NSGLOG_ADMIN_PASSWORD"], app.Environment.IsDevelopment(), CancellationToken.None);
    await DataFixups.OwnersAndVisibilityAsync(db, added, app.Logger);
    app.Logger.LogInformation("nsgLog {Version}, data in {DataRoot}, MatIdentity {Identity}", NsgPlatform.Version, paths.DataRoot,
        platform.IdentityEnabled ? "on" : "off");
}

// No other site may show nsgLog in a frame, unless MatOS names itself in MAT_FRAME_ANCESTORS (MatPlatform writes frame-ancestors then).
app.Use((context, next) =>
{
    context.Response.OnStarting(static state =>
    {
        var headers = ((HttpResponse)state).Headers;
        if (!headers.ContainsKey(Microsoft.Net.Http.Headers.HeaderNames.XFrameOptions)) headers.XFrameOptions = "SAMEORIGIN";
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "same-origin";
        return Task.CompletedTask;
    }, context.Response);
    return next(context);
});

app.UseForwardedHeaders();
app.UseRequestLocalization();
if (!app.Environment.IsDevelopment()) app.UseExceptionHandler("/Error");
app.UseWhen(c => !c.Request.Path.StartsWithSegments("/api") && !c.Request.Path.StartsWithSegments("/data"),
    branch => branch.UseStatusCodePagesWithReExecute("/Error", "?code={0}"));

app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapRazorPages();
app.MapLogEndpoints();
app.MapMatPlatform();

await app.RunAsync();

static Task ApiStatusOrRedirect(RedirectContext<CookieAuthenticationOptions> context, int status)
{
    if (context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/data"))
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }

    context.Response.Redirect(context.RedirectUri);
    return Task.CompletedTask;
}

/// <summary>For the tests (WebApplicationFactory).</summary>
public partial class Program;
