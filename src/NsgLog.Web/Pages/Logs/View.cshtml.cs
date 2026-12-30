using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using NsgLog.Web.Analysis;
using NsgLog.Web.Data;
using NsgLog.Web.Endpoints;
using NsgLog.Web.Infrastructure;
using NsgLog.Web.Services;

namespace NsgLog.Web.Pages.Logs;

/// <summary>
/// One log: the chart with the channels to choose, the statistics of the visible range, the runs, and saving a range as a new log.
/// Who sees it follows its visibility (<see cref="Access"/>); only its owner changes it and sees where it was driven (GPS) and the VIN.
/// </summary>
public sealed partial class ViewModel(LogService logs) : PageModel
{
    public LogEntry Log { get; private set; } = null!;
    /// <summary>The owner looks at it: everything may be changed.</summary>
    public bool Owner { get; private set; }
    public bool SignedIn => Viewer.IsSignedIn;
    public string? SourceTitle { get; private set; }
    public string? SourcePublicId { get; private set; }
    public IReadOnlyList<KeyValuePair<string, string>> Metadata { get; private set; } = [];
    public string MetaJson { get; private set; } = "{}";
    [TempData] public string? Message { get; set; }

    private Viewer Viewer => Viewer.Of(User);

    public async Task<IActionResult> OnGetAsync(string publicId, CancellationToken ct)
    {
        var log = await logs.FindByPublicIdAsync(publicId, ct);
        if (log is null || !Access.CanView(log, Viewer)) return NotFound();
        Log = log;
        Owner = Access.CanManage(log, Viewer);

        if (log.SourceLogId is { } sourceId && await logs.FindAsync(sourceId, ct) is { } source && Access.CanView(source, Viewer))
        {
            SourceTitle = source.Title;
            SourcePublicId = source.PublicId;
        }

        // The VIN and the map (and anything named like them) only for the owner.
        var metadata = JsonSerializer.Deserialize<Dictionary<string, string>>(log.MetadataJson) ?? [];
        Metadata = metadata.Where(kv => Owner || !PrivateChannels.IsPrivateKey(kv.Key)).ToList();

        var runs = await logs.DetectRunsAsync(log, ct);
        MetaJson = JsonSerializer.Serialize(new
        {
            publicId = log.PublicId,
            duration = log.Duration,
            interval = log.SampleInterval,
            owner = Owner,
            channels = log.Channels.OrderBy(c => c.Index).Where(c => Owner || !PrivateChannels.IsPrivate(c)).Select(c => new
            {
                i = c.Index,
                name = c.Name,
                unit = c.Unit,
                text = c.Kind == ChannelKind.Text,
                constant = c.IsConstant,
                min = c.Min,
                max = c.Max,
                labels = c.LabelsJson is null ? null : JsonSerializer.Deserialize<List<string>>(c.LabelsJson),
            }),
            runs = runs.Select(r => new { start = r.Start, end = r.End }),
        });
        // The default encoder writes < > & as < …: a channel name cannot end the <script> block it is put into.
        return Page();
    }

    public async Task<IActionResult> OnPostCutAsync(string publicId, string start, string end, CancellationToken ct)
    {
        if (await OwnLogAsync(publicId, ct) is not { } log) return NotFound();
        if (!double.TryParse(start, NumberStyles.Float, CultureInfo.InvariantCulture, out var s)
            || !double.TryParse(end, NumberStyles.Float, CultureInfo.InvariantCulture, out var e))
        {
            return BadRequest();
        }

        var cut = await logs.CutAsync(log.Id, s, e, null, ct);
        if (cut is null)
        {
            Message = "Der Bereich ist zu kurz für ein eigenes Log.";
            return Redirect($"/l/{publicId}");
        }

        Message = "Der Bereich ist als neues Log gespeichert. Das Original bleibt unverändert.";
        return Redirect($"/l/{cut.PublicId}");
    }

    public async Task<IActionResult> OnPostUpdateAsync(string publicId, string title, string? notes, Visibility visibility, CancellationToken ct)
    {
        if (await OwnLogAsync(publicId, ct) is not { } log) return NotFound();
        await logs.UpdateAsync(log.Id, title, notes, visibility, ct);
        Message = "Gespeichert.";
        return Redirect($"/l/{publicId}");
    }

    public async Task<IActionResult> OnPostReleaseAsync(string publicId, CancellationToken ct)
    {
        if (await OwnLogAsync(publicId, ct) is not { } log) return NotFound();
        await logs.ReleaseAsync(log.Id, ct);
        Message = "Freigegeben: das Log steht jetzt in der Liste.";
        return Redirect($"/l/{publicId}");
    }

    public async Task<IActionResult> OnPostDeleteAsync(string publicId, CancellationToken ct)
    {
        if (await OwnLogAsync(publicId, ct) is not { } log) return NotFound();
        var wasDraft = log.Status == LogStatus.Draft;
        await logs.DeleteAsync(log.Id, ct);
        return Redirect(wasDraft ? "/Drafts" : "/");
    }

    /// <summary>The log of the link when the one who asks owns it; else null (answered as not there).</summary>
    private async Task<LogEntry?> OwnLogAsync(string publicId, CancellationToken ct)
        => await logs.FindByPublicIdAsync(publicId, ct) is { } log && Access.CanManage(log, Viewer) ? log : null;

    public string Seconds(double? value) => value is null ? "–" : value.Value.ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " s";
}
