using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages;

/// <summary>The released logs other users share ("Benutzer" or "Öffentlich"), newest first, with a search; the chosen ones can be compared.</summary>
public sealed class OthersModel(LogService logs) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Q { get; set; }
    public List<LogEntry> Logs { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => Logs = await logs.ListOthersAsync(Viewer.Of(User).UserId!.Value, Q, ct);
}
