using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages.Compare;

/// <summary>The saved comparisons, and the start of a new one (from the list of logs or from a log).</summary>
public sealed class IndexModel(ComparisonService comparisons) : PageModel
{
    public List<Comparison> Comparisons { get; private set; } = [];

    public async Task OnGetAsync(CancellationToken ct) => Comparisons = await comparisons.ListAsync(ct);

    public async Task<IActionResult> OnPostNewAsync([FromForm] List<string> logs, CancellationToken ct)
    {
        var comparison = await comparisons.CreateAsync(logs, ct);
        return comparison is null ? RedirectToPage("/Index") : Redirect($"/v/{comparison.PublicId}");
    }
}
