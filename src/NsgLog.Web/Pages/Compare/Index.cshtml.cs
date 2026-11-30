using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages.Compare;

/// <summary>My saved comparisons (the chosen ones can be deleted), and the start of a new one (from a list of logs or from a log).</summary>
public sealed class IndexModel(ComparisonService comparisons) : PageModel
{
    public List<Comparison> Comparisons { get; private set; } = [];
    [TempData] public string? Message { get; set; }

    private int UserId => Viewer.Of(User).UserId!.Value;

    public async Task OnGetAsync(CancellationToken ct) => Comparisons = await comparisons.ListAsync(UserId, ct);

    public async Task<IActionResult> OnPostNewAsync([FromForm] List<string> logs, CancellationToken ct)
    {
        var comparison = await comparisons.CreateAsync(UserId, logs, ct);
        return comparison is null ? RedirectToPage("/Index") : Redirect($"/v/{comparison.PublicId}");
    }

    public async Task<IActionResult> OnPostDeleteAsync([FromForm(Name = "comparisons")] List<string> chosen, CancellationToken ct)
    {
        var deleted = await comparisons.DeleteManyAsync(UserId, chosen, ct);
        Message = deleted switch
        {
            0 => "Es war kein Vergleich ausgewählt.",
            1 => "1 Vergleich ist gelöscht. Die Logs darin bleiben erhalten.",
            _ => $"{deleted} Vergleiche sind gelöscht. Die Logs darin bleiben erhalten.",
        };
        return RedirectToPage();
    }
}
