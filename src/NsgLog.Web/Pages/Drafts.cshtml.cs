using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages;

/// <summary>What was imported but not released yet: open one (to cut it first), or release or delete the chosen ones.</summary>
public sealed class DraftsModel(LogService logs) : PageModel
{
    public List<LogEntry> Drafts { get; private set; } = [];
    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync(CancellationToken ct) => Drafts = await logs.ListAsync(LogStatus.Draft, null, ct);

    public async Task<IActionResult> OnPostReleaseAsync([FromForm(Name = "logs")] List<string> chosen, CancellationToken ct)
    {
        var released = await logs.ReleaseManyAsync(chosen, ct);
        Message = released == 1 ? "1 Log ist freigegeben und steht jetzt in der Liste." : $"{released} Logs sind freigegeben und stehen jetzt in der Liste.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReleaseAllAsync(CancellationToken ct)
    {
        var all = await logs.ListAsync(LogStatus.Draft, null, ct);
        var released = await logs.ReleaseManyAsync(all.Select(l => l.PublicId), ct);
        Message = released == 1 ? "1 Log ist freigegeben." : $"{released} Logs sind freigegeben.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync([FromForm(Name = "logs")] List<string> chosen, CancellationToken ct)
    {
        var deleted = await logs.DeleteManyAsync(chosen, ct);
        Message = deleted == 1 ? "1 Entwurf ist gelöscht." : $"{deleted} Entwürfe sind gelöscht.";
        return RedirectToPage();
    }
}
