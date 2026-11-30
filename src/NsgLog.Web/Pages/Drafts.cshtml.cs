using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages;

/// <summary>What was imported but not released yet: release it, open it (to cut it first), or delete it.</summary>
public sealed class DraftsModel(LogService logs) : PageModel
{
    public List<LogEntry> Drafts { get; private set; } = [];
    [TempData] public string? Message { get; set; }

    public async Task OnGetAsync(CancellationToken ct) => Drafts = await logs.ListAsync(LogStatus.Draft, null, ct);

    public async Task<IActionResult> OnPostReleaseAsync(int id, CancellationToken ct)
    {
        if (await logs.ReleaseAsync(id, ct)) Message = $"„{await logs.TitleOfAsync(id, ct)}“ ist freigegeben.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostReleaseAllAsync(CancellationToken ct)
    {
        var all = await logs.ListAsync(LogStatus.Draft, null, ct);
        foreach (var log in all) await logs.ReleaseAsync(log.Id, ct);
        Message = all.Count == 1 ? "1 Log ist freigegeben." : $"{all.Count} Logs sind freigegeben.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDeleteAsync(int id, CancellationToken ct)
    {
        var title = await logs.TitleOfAsync(id, ct);
        if (await logs.DeleteAsync(id, ct)) Message = $"„{title}“ ist gelöscht.";
        return RedirectToPage();
    }
}
