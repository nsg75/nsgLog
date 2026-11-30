using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages;

/// <summary>The released logs, newest first, with a search.</summary>
public sealed class IndexModel(LogService logs) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<LogEntry> Logs { get; private set; } = [];
    public int Drafts { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        Logs = await logs.ListAsync(LogStatus.Released, Q, ct);
        Drafts = await logs.CountAsync(LogStatus.Draft, ct);
    }
}
