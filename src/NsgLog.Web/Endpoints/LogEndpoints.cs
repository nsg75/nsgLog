using NsgLog.Web.Data;
using NsgLog.Web.Services;
using NsgLog.Web.Storage;

namespace NsgLog.Web.Endpoints;

/// <summary>The data behind the view of a log: the values of the shown channels, and the file of the log.</summary>
public static class LogEndpoints
{
    public static void MapLogEndpoints(this WebApplication app)
    {
        // The times and the values of the asked channels: /data/logs/{publicId}/series?ch=0,3,7. Null where a row has no value.
        app.MapGet("/data/logs/{publicId}/series", async (string publicId, string? ch, HttpContext http, LogService logs, SeriesStore series, CancellationToken ct) =>
        {
            var log = await logs.FindByPublicIdAsync(publicId, ct);
            if (log is null || !CanView(log, http)) return Results.NotFound();
            var data = await series.ReadAsync(log.Id, Visible(log, Channels(ch), http), ct);
            // Never cached: whether the log is public may change at any time.
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Json(new { time = data.Time, values = Values(data) });
        }).AllowAnonymous();

        // The values of a log as part of a comparison: open with the comparison's link while the comparison is public, also for a log
        // that is not public on its own (the comparison shows it).
        app.MapGet("/data/compare/{comparisonId}/series/{publicId}", async (string comparisonId, string publicId, string? ch, HttpContext http,
            ComparisonService comparisons, SeriesStore series, CancellationToken ct) =>
        {
            var comparison = await comparisons.FindAsync(comparisonId, ct);
            var log = comparison?.Items.Select(i => i.Log).FirstOrDefault(l => l?.PublicId == publicId);
            if (comparison is null || log is null || !(comparison.IsPublic || http.User.Identity?.IsAuthenticated == true)) return Results.NotFound();
            var data = await series.ReadAsync(log.Id, Visible(log, Channels(ch), http), ct);
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Json(new { time = data.Time, values = Values(data) });
        }).AllowAnonymous();

        // The file of the log: the original for an imported log, a CSV made from the values for a cut-out. Signed in only (the file names the VIN).
        app.MapGet("/data/logs/{publicId}/file", async (string publicId, LogService logs, Infrastructure.NsgPaths paths, CancellationToken ct) =>
        {
            var log = await logs.FindByPublicIdAsync(publicId, ct);
            if (log is null) return Results.NotFound();
            var original = paths.OriginalFile(log.Id);
            if (log.SourceLogId is null && File.Exists(original))
            {
                return Results.File(original, "text/csv", log.OriginalFileName);
            }

            var name = Path.GetFileNameWithoutExtension(log.OriginalFileName).Replace(".mhd", "") + $"_{log.RangeStart:0.0}-{log.RangeEnd:0.0}s.csv";
            return Results.File(await logs.ExportCsvAsync(log, ct), "text/csv", name);
        }).RequireAuthorization();
    }

    /// <summary>The asked channels a visitor may have: everything for a signed-in person, nothing that says where (GPS) for anyone else.</summary>
    private static List<int> Visible(LogEntry log, List<int> asked, HttpContext http)
        => http.User.Identity?.IsAuthenticated == true
            ? asked
            : asked.Where(i => log.Channels.FirstOrDefault(c => c.Index == i) is { } c && !Infrastructure.PrivateChannels.IsPrivate(c.Name)).ToList();

    /// <summary>The channel indexes of <c>?ch=0,3,7</c> (at most 64).</summary>
    private static List<int> Channels(string? ch)
        => (ch ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, out var i) ? i : -1).Where(i => i >= 0).Take(64).ToList();

    /// <summary>The values per channel for JSON: null where a row has no value.</summary>
    private static Dictionary<string, float?[]> Values(SeriesData data)
        => data.Channels.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value.Select(v => float.IsNaN(v) ? (float?)null : v).ToArray());

    /// <summary>A released, public log for everyone; anything else for a signed-in person only.</summary>
    public static bool CanView(LogEntry log, HttpContext http)
        => http.User.Identity?.IsAuthenticated == true || (log.IsPublic && log.Status == LogStatus.Released);
}
