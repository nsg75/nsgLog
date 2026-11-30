using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NsgLog.Web.Data;

namespace NsgLog.Web.Services;

public static class NsgAuth
{
    public const string Scheme = "NsgLog";
    public const string SessionClaim = "nsglog:session";
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(30);
}

/// <summary>The people and their sessions: the local sign-in, the sign-in through MatIdentity, the sign-out and the check of a session on every request.</summary>
public sealed class AccountService(AppDbContext db, ILogger<AccountService> logger)
{
    private static readonly PasswordHasher<User> Hasher = new();

    /// <summary>The local administrator "admin": its password from <c>NSGLOG_ADMIN_PASSWORD</c> (set by MatOS), "admin" in development, else none.</summary>
    public async Task SeedAsync(string? adminPassword, bool development, CancellationToken ct)
    {
        var admin = await db.Users.FirstOrDefaultAsync(u => u.UserName == "admin", ct);
        var password = !string.IsNullOrEmpty(adminPassword) ? adminPassword : development ? "admin" : null;
        if (admin is null)
        {
            admin = new User { UserName = "admin", DisplayName = "Administrator", Role = Roles.Admin };
            if (password is not null) admin.PasswordHash = Hasher.HashPassword(admin, password);
            db.Users.Add(admin);
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Created the local administrator (password {Set})", password is null ? "not set" : "set");
        }
        else if (password is not null
                 && (admin.PasswordHash is null
                     || (!string.IsNullOrEmpty(adminPassword) && Hasher.VerifyHashedPassword(admin, admin.PasswordHash, adminPassword) == PasswordVerificationResult.Failed)))
        {
            // The variable is the password of the local administrator: a new value in MatOS sets it. An administrator without one
            // (created before the variable was there) gets it, in development "admin".
            admin.PasswordHash = Hasher.HashPassword(admin, password);
            await db.SaveChangesAsync(ct);
        }

        await db.Sessions.Where(s => s.ExpiresUtc < DateTime.UtcNow.AddDays(-7)).ExecuteDeleteAsync(ct);
    }

    public async Task<User?> CheckPasswordAsync(string userName, string password, CancellationToken ct)
    {
        var name = userName.Trim();
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserName == name || u.Email == name, ct);
        if (user?.PasswordHash is null) return null;
        var result = Hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed) return null;
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = Hasher.HashPassword(user, password);
            await db.SaveChangesAsync(ct);
        }

        return user;
    }

    /// <summary>
    /// The person MatIdentity signed in: found by <c>sub</c>; an unlinked account with the same e-mail is not linked by the address (the caller
    /// asks for its password first); else a new account. The role follows the claim when MatIdentity sends one.
    /// </summary>
    public async Task<(User? User, int? LinkAccount)> FindOrCreateExternalAsync(string subject, string? email, string? name, string? userName, string? role, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.ExternalSubject == subject, ct);
        if (user is null && !string.IsNullOrWhiteSpace(email))
        {
            var matches = await db.Users.Where(u => u.ExternalSubject == null && u.Email == email).Select(u => u.Id).ToListAsync(ct);
            if (matches.Count == 1) return (null, matches[0]);
        }

        if (user is null)
        {
            var baseName = string.IsNullOrWhiteSpace(userName) ? email ?? subject : userName;
            var unique = baseName;
            for (var i = 2; await db.Users.AnyAsync(u => u.UserName == unique, ct); i++) unique = $"{baseName}{i}";
            // The first person through MatIdentity runs nsgLog (as the local "admin" did before); everyone after is a user.
            var first = !await db.Users.AnyAsync(u => u.ExternalSubject != null, ct);
            user = new User { UserName = unique, ExternalSubject = subject, Email = email, DisplayName = name ?? baseName, Role = first ? Roles.Admin : Roles.User };
            db.Users.Add(user);
            logger.LogInformation("Created the account {UserName} ({Role})", unique, user.Role);
        }

        if (!string.IsNullOrWhiteSpace(name)) user.DisplayName = name;
        if (!string.IsNullOrWhiteSpace(email)) user.Email = email;
        // When MatIdentity decides the roles of nsgLog, its claim wins: "admin" or "user".
        if (!string.IsNullOrWhiteSpace(role)) user.Role = role.Equals("admin", StringComparison.OrdinalIgnoreCase) ? Roles.Admin : Roles.User;
        await db.SaveChangesAsync(ct);
        return (user, null);
    }

    public Task<User?> FindAsync(int id, CancellationToken ct) => db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);

    /// <summary>The visibility new logs of the user get (his profile).</summary>
    public async Task SetDefaultVisibilityAsync(int id, Visibility visibility, CancellationToken ct)
    {
        if (!Enum.IsDefined(visibility)) visibility = Visibility.Private;
        await db.Users.Where(u => u.Id == id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DefaultVisibility, visibility), ct);
    }

    public sealed record UserOverview(User User, int Logs, int Drafts, int Comparisons, DateTime? LastSeenUtc);

    /// <summary>Who uses nsgLog, for the administrators: how many logs and comparisons, when last signed in. Nothing of the content.</summary>
    public async Task<List<UserOverview>> OverviewAsync(CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking().OrderBy(u => u.DisplayName).ToListAsync(ct);
        var logs = await db.Logs.GroupBy(l => new { l.OwnerId, l.Status }).Select(g => new { g.Key.OwnerId, g.Key.Status, Count = g.Count() }).ToListAsync(ct);
        var comparisons = await db.Comparisons.GroupBy(c => c.OwnerId).Select(g => new { OwnerId = g.Key, Count = g.Count() }).ToListAsync(ct);
        var seen = await db.Sessions.GroupBy(s => s.UserId).Select(g => new { UserId = g.Key, Last = g.Max(s => s.CreatedUtc) }).ToListAsync(ct);
        return users.Select(u => new UserOverview(u,
            logs.Where(l => l.OwnerId == u.Id && l.Status == LogStatus.Released).Sum(l => l.Count),
            logs.Where(l => l.OwnerId == u.Id && l.Status == LogStatus.Draft).Sum(l => l.Count),
            comparisons.FirstOrDefault(c => c.OwnerId == u.Id)?.Count ?? 0,
            seen.FirstOrDefault(s => s.UserId == u.Id)?.Last)).ToList();
    }

    public async Task LinkAsync(int userId, string subject, CancellationToken ct)
    {
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.ExternalSubject, subject), ct);
        logger.LogInformation("Linked user {Id} with MatIdentity", userId);
    }

    /// <summary>Starts a session and signs the user in with nsgLog's cookie.</summary>
    public async Task SignInAsync(HttpContext http, User user, bool persistent, string? idToken, string? identitySessionId)
    {
        var session = new UserSession
        {
            UserId = user.Id,
            IdToken = idToken,
            IdentitySessionId = identitySessionId,
            ExpiresUtc = DateTime.UtcNow.Add(NsgAuth.SessionLifetime),
        };
        db.Sessions.Add(session);
        await db.SaveChangesAsync();

        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim(ClaimTypes.Role, user.Role),
            new Claim(NsgAuth.SessionClaim, session.Id),
            .. user.Email is null ? Array.Empty<Claim>() : [new Claim(ClaimTypes.Email, user.Email)],
        ], NsgAuth.Scheme);

        await http.SignInAsync(NsgAuth.Scheme, new ClaimsPrincipal(identity), new AuthenticationProperties
        {
            IsPersistent = persistent,
            ExpiresUtc = persistent ? session.ExpiresUtc : null,
        });
    }

    /// <summary>Ends the session of the request; answers the ID token of its sign-in at MatIdentity (for the sign-out there) when it has one.</summary>
    public async Task<string?> SignOutAsync(HttpContext http)
    {
        string? idToken = null;
        if (http.User.FindFirstValue(NsgAuth.SessionClaim) is { } id)
        {
            var session = await db.Sessions.FirstOrDefaultAsync(s => s.Id == id);
            if (session is not null)
            {
                idToken = session.IdToken;
                session.EndedUtc = DateTime.UtcNow;
                session.IdToken = null;
                await db.SaveChangesAsync();
            }
        }

        await http.SignOutAsync(NsgAuth.Scheme);
        return idToken;
    }

    public async Task<bool> IsSessionActiveAsync(string sessionId)
        => await db.Sessions.AnyAsync(s => s.Id == sessionId && s.EndedUtc == null && s.ExpiresUtc > DateTime.UtcNow);

    /// <summary>The back-channel logout of MatIdentity: with <paramref name="sid"/> the sessions that began with it, with the subject alone every session of the person.</summary>
    public async Task<int> EndIdentitySessionsAsync(string? subject, string? sid, CancellationToken ct)
    {
        var query = db.Sessions.Where(s => s.EndedUtc == null);
        if (!string.IsNullOrEmpty(sid)) query = query.Where(s => s.IdentitySessionId == sid);
        else if (!string.IsNullOrEmpty(subject)) query = query.Where(s => s.User!.ExternalSubject == subject);
        else return 0;
        var ended = await query.ExecuteUpdateAsync(s => s.SetProperty(x => x.EndedUtc, DateTime.UtcNow).SetProperty(x => x.IdToken, (string?)null), ct);
        if (ended > 0) logger.LogInformation("MatIdentity ended {Count} session(s)", ended);
        return ended;
    }
}
