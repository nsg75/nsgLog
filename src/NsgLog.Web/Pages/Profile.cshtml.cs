using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages;

/// <summary>My profile: who I am in nsgLog, and the visibility my new logs get.</summary>
public sealed class ProfileModel(AccountService accounts) : PageModel
{
    public new User User { get; private set; } = null!;
    [TempData] public string? Message { get; set; }

    private int UserId => Viewer.Of(base.User).UserId!.Value;

    public async Task<IActionResult> OnGetAsync(CancellationToken ct)
    {
        if (await accounts.FindAsync(UserId, ct) is not { } user) return NotFound();
        User = user;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Visibility visibility, CancellationToken ct)
    {
        await accounts.SetDefaultVisibilityAsync(UserId, visibility, ct);
        Message = "Gespeichert. Neue Logs bekommen jetzt diese Sichtbarkeit.";
        return RedirectToPage();
    }
}
