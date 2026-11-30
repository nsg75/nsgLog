using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Data;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages.Compare;

/// <summary>
/// A comparison: several logs in one chart, each from its start point and shifted by its offset; aligned by an event, on the time or on a
/// channel such as the RPM. Open without signing in while it is public; changing it needs a signed-in person.
/// </summary>
public sealed class ViewModel(ComparisonService comparisons) : PageModel
{
    public Comparison Comparison { get; private set; } = null!;
    public bool Owner => User.Identity?.IsAuthenticated == true;
    public string MetaJson { get; private set; } = "{}";
    [TempData] public string? Message { get; set; }

    public async Task<IActionResult> OnGetAsync(string publicId, CancellationToken ct)
    {
        var comparison = await comparisons.FindAsync(publicId, ct);
        if (comparison is null || !(comparison.IsPublic || Owner)) return NotFound();
        Comparison = comparison;

        var candidates = Owner ? await comparisons.CandidatesAsync(ct) : [];
        // The default encoder writes < > & as < …: a title cannot end the <script> block it is put into.
        MetaJson = JsonSerializer.Serialize(new
        {
            publicId = comparison.PublicId,
            owner = Owner,
            xAxis = comparison.XAxis,
            channels = JsonSerializer.Deserialize<List<string>>(comparison.ChannelsJson) ?? [],
            items = comparison.Items.OrderBy(i => i.Order).Where(i => i.Log is not null).Select(i => Item(i.Log!, i.Start, i.Offset)),
            candidates = candidates.Select(l => new { publicId = l.PublicId, title = l.Title, duration = l.Duration }),
        });
        return Page();
    }

    /// <summary>A log the page adds (the owner picks it from the list): its channels, so the page can draw it before saving.</summary>
    public async Task<IActionResult> OnGetLogAsync(string publicId, string log, [FromServices] LogService logs, CancellationToken ct)
    {
        if (!Owner) return Forbid();
        var entry = await logs.FindByPublicIdAsync(log, ct);
        return entry is null ? NotFound() : new JsonResult(Item(entry, 0, 0));
    }

    public async Task<IActionResult> OnPostSaveAsync(string publicId, [FromBody] ComparisonState state, CancellationToken ct)
    {
        if (!Owner) return Forbid();
        return await comparisons.SaveAsync(publicId, state, ct) ? new JsonResult(new { saved = true }) : NotFound();
    }

    public async Task<IActionResult> OnPostUpdateAsync(string publicId, string title, bool isPublic, CancellationToken ct)
    {
        if (!Owner) return Forbid();
        await comparisons.UpdateAsync(publicId, title, isPublic, ct);
        Message = "Gespeichert.";
        return Redirect($"/v/{publicId}");
    }

    public async Task<IActionResult> OnPostDeleteAsync(string publicId, CancellationToken ct)
    {
        if (!Owner) return Forbid();
        await comparisons.DeleteAsync(publicId, ct);
        return Redirect("/Compare");
    }

    private static object Item(LogEntry log, double start, double offset) => new
    {
        publicId = log.PublicId,
        title = log.Title,
        start,
        offset,
        duration = log.Duration,
        interval = log.SampleInterval,
        channels = log.Channels.OrderBy(c => c.Index).Select(c => new
        {
            i = c.Index,
            name = c.Name,
            unit = c.Unit,
            text = c.Kind == ChannelKind.Text,
            constant = c.IsConstant,
            labels = c.LabelsJson is null ? null : JsonSerializer.Deserialize<List<string>>(c.LabelsJson),
        }),
    };
}
