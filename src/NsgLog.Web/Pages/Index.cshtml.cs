using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages;

/// <summary>The released logs, newest first, with a search; the chosen ones can be compared or deleted.</summary>
public sealed class IndexModel(LogService logs) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<LogEntry> Logs { get; private set; } = [];
    public int Drafts { get; private set; }
    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Logs = await logs.ListAsync(LogStatus.Released, Q, ct);
        Drafts = await logs.CountAsync(LogStatus.Draft, ct);
    }

    public async Task<IActionResult> OnPostDeleteAsync([FromForm(Name = "logs")] List<string> chosen, CancellationToken ct)
    {
        var deleted = await logs.DeleteManyAsync(chosen, ct);
        Message = deleted switch
        {
            0 => "Es war kein Log ausgewählt.",
            1 => "1 Log ist gelöscht.",
            _ => $"{deleted} Logs sind gelöscht.",
        };
        return RedirectToPage(new { q = Q });
    }
}
