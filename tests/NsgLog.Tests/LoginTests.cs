using MatPlatform;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using NsgLog.Web.Pages.Account;

namespace NsgLog.Tests;

/// <summary>The sign-in page with MatIdentity on: which addresses stay on the page, and which go straight on to MatIdentity.</summary>
public sealed class LoginTests
{
    private static async Task<LoginModel> OpenAsync(string query)
    {
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString(query);
        var page = new PageContext(new ActionContext(http, new RouteData(), new CompiledPageActionDescriptor()));
        var model = new LoginModel(null!, new MatPlatformSettings { AppId = "nsglog", Authority = "https://identity.example.test" }, NullLogger<LoginModel>.Instance) { PageContext = page };
        model.OnPageHandlerExecuting(new PageHandlerExecutingContext(page, new List<IFilterMetadata>(), null, new Dictionary<string, object?>(), model));
        // Going on to MatIdentity fails here (there is no such service in the test): the page then says so with SsoError.
        Assert.IsType<PageResult>(await model.OnGetAsync());
        return model;
    }

    [Theory]
    [InlineData("?local=1")]
    [InlineData("?local=true")]
    [InlineData("?local=True&returnUrl=%2FDrafts")]
    public async Task The_local_form_opens_without_MatIdentity(string query)
    {
        var model = await OpenAsync(query);
        Assert.True(model.Local);
        Assert.True(model.ShowLocalForm);
        Assert.False(model.SsoError);
    }

    [Theory]
    [InlineData("?signedOut=1")]
    [InlineData("?signedOut=True")]
    public async Task After_the_sign_out_nobody_is_signed_in_again(string query)
    {
        var model = await OpenAsync(query);
        Assert.True(model.SignedOut);
        Assert.False(model.SsoError);
    }

    [Fact]
    public async Task A_failed_sign_in_ends_at_the_local_form_with_its_message()
    {
        var model = await OpenAsync("?local=1&ssoError=1");
        Assert.True(model is { Local: true, SsoError: true, ShowLocalForm: true });
    }

    [Theory]
    [InlineData("")]
    [InlineData("?local=0")]
    [InlineData("?local=false&signedOut=")]
    public async Task Everything_else_goes_to_MatIdentity(string query)
    {
        var model = await OpenAsync(query);
        Assert.False(model.Local);
        Assert.False(model.SignedOut);
        Assert.True(model.SsoError); // it was tried
    }
}
