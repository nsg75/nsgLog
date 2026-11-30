using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages;

/// <summary>My released logs, newest first, with a search; the chosen ones can be compared or deleted.</summary>
public sealed class IndexModel(LogService logs) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<LogEntry> Logs { get; private set; } = [];
    public int Drafts { get; private set; }
    [TempData] public string? Message { get; set; }

    private int UserId => Viewer.Of(User).UserId!.Value;

    public async Task OnGetAsync(CancellationToken ct)
    {
        Logs = await logs.ListAsync(UserId, LogStatus.Released, Q, ct);
        Drafts = await logs.CountAsync(UserId, LogStatus.Draft, ct);
    }

    public async Task<IActionResult> OnPostDeleteAsync([FromForm(Name = "logs")] List<string> chosen, CancellationToken ct)
    {
        var deleted = await logs.DeleteManyAsync(UserId, chosen, ct);
        Message = deleted switch
        {
            0 => "Es war kein Log ausgewählt.",
            1 => "1 Log ist gelöscht.",
            _ => $"{deleted} Logs sind gelöscht.",
        };
        return RedirectToPage(new { q = Q });
    }
}
