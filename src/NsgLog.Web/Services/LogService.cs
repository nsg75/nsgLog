using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NsgLog.Web.Analysis;
using NsgLog.Web.Data;
using NsgLog.Web.Import;
using NsgLog.Web.Infrastructure;
using NsgLog.Web.Storage;

namespace NsgLog.Web.Services;

public sealed record ImportResult(LogEntry? Log, LogEntry? Duplicate, string? Error, IReadOnlyList<string> Warnings)
{
    public bool Succeeded => Log is not null;
}

/// <summary>Everything about the logs: import, list, change, cut out, delete. The pages and endpoints call this; nothing else touches the tables of the logs.</summary>
public sealed class LogService(AppDbContext db, SeriesStore series, NsgPaths paths, ILogger<LogService> logger)
{
    public const long MaxFileBytes = 100L * 1024 * 1024;

    public async Task<ImportResult> ImportAsync(Stream content, string fileName, bool release, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0) return new ImportResult(null, null, "Die Datei ist leer.", []);
        if (buffer.Length > MaxFileBytes) return new ImportResult(null, null, "Die Datei ist größer als 100 MB.", []);
        var bytes = buffer.ToArray();

        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var duplicate = await db.Logs.AsNoTracking().FirstOrDefaultAsync(l => l.FileSha256 == sha, ct);
        if (duplicate is not null) return new ImportResult(null, duplicate, null, []);

        ParsedLog parsed;
        try
        {
            parsed = CsvLogReader.Read(Decode(bytes), fileName);
        }
        catch (LogFormatException ex)
        {
            return new ImportResult(null, null, ex.Message, []);
        }

        var log = new LogEntry
        {
            PublicId = NewPublicId(),
            Title = DefaultTitle(parsed.RecordedAt, fileName),
            OriginalFileName = Path.GetFileName(fileName),
            FileSha256 = sha,
            FileSize = bytes.Length,
            Status = release ? LogStatus.Released : LogStatus.Draft,
            RecordedAt = parsed.RecordedAt,
            Duration = parsed.Time.Length > 0 ? parsed.Time[^1] : 0,
            SampleInterval = parsed.SampleInterval,
            SampleCount = parsed.Time.Length,
            ChannelCount = parsed.Channels.Count,
            TimeOffset = parsed.TimeOffset,
            Source = parsed.Source,
            MapName = parsed.MapName,
            MetadataJson = JsonSerializer.Serialize(parsed.Metadata.ToDictionary(kv => kv.Key, kv => kv.Value)),
            Channels = BuildChannels(parsed.Channels.Select(c => (c.Header, c.Name, c.Unit, c.IsText, c.Labels)).ToList(), parsed.Values),
        };

        db.Logs.Add(log);
        await db.SaveChangesAsync(ct);
        try
        {
            await File.WriteAllBytesAsync(paths.OriginalFile(log.Id), bytes, ct);
            await series.WriteAsync(log.Id, parsed.Time, parsed.Values, ct);
        }
        catch
        {
            db.Logs.Remove(log);
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }

        logger.LogInformation("Imported log {Id} ({File}, {Rows} rows, {Channels} channels)", log.Id, log.OriginalFileName, log.SampleCount, log.ChannelCount);
        return new ImportResult(log, null, null, parsed.Warnings);
    }

    public Task<List<LogEntry>> ListAsync(LogStatus status, string? search, CancellationToken ct)
    {
        var query = db.Logs.AsNoTracking().Where(l => l.Status == status);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim();
            query = query.Where(l => EF.Functions.Like(l.Title, $"%{s}%") || EF.Functions.Like(l.OriginalFileName, $"%{s}%")
                || (l.MapName != null && EF.Functions.Like(l.MapName, $"%{s}%")) || (l.Notes != null && EF.Functions.Like(l.Notes, $"%{s}%")));
        }

        return query.OrderByDescending(l => l.RecordedAt ?? l.CreatedUtc).ThenByDescending(l => l.Id).ToListAsync(ct);
    }

    public Task<int> CountAsync(LogStatus status, CancellationToken ct) => db.Logs.CountAsync(l => l.Status == status, ct);

    public Task<LogEntry?> FindAsync(int id, CancellationToken ct)
        => db.Logs.Include(l => l.Channels.OrderBy(c => c.Index)).FirstOrDefaultAsync(l => l.Id == id, ct);

    public Task<LogEntry?> FindByPublicIdAsync(string publicId, CancellationToken ct)
        => db.Logs.AsNoTracking().Include(l => l.Channels.OrderBy(c => c.Index)).FirstOrDefaultAsync(l => l.PublicId == publicId, ct);

    public Task<string?> TitleOfAsync(int id, CancellationToken ct)
        => db.Logs.Where(l => l.Id == id).Select(l => l.Title).FirstOrDefaultAsync(ct);

    public async Task<bool> UpdateAsync(int id, string title, string? notes, bool isPublic, CancellationToken ct)
    {
        var log = await db.Logs.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (log is null) return false;
        log.Title = string.IsNullOrWhiteSpace(title) ? log.Title : title.Trim();
        log.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        log.IsPublic = isPublic;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ReleaseAsync(int id, CancellationToken ct)
        => await db.Logs.Where(l => l.Id == id && l.Status == LogStatus.Draft)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Status, LogStatus.Released), ct) > 0;

    /// <summary>Deletes the logs with these public ids (the choice of a list); answers how many there were.</summary>
    public async Task<int> DeleteManyAsync(IEnumerable<string> publicIds, CancellationToken ct)
    {
        var wanted = publicIds.Distinct().ToList();
        var ids = await db.Logs.Where(l => wanted.Contains(l.PublicId)).Select(l => l.Id).ToListAsync(ct);
        foreach (var id in ids) await DeleteAsync(id, ct);
        return ids.Count;
    }

    /// <summary>Releases the drafts with these public ids; answers how many were drafts.</summary>
    public async Task<int> ReleaseManyAsync(IEnumerable<string> publicIds, CancellationToken ct)
    {
        var wanted = publicIds.Distinct().ToList();
        return await db.Logs.Where(l => wanted.Contains(l.PublicId) && l.Status == LogStatus.Draft)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Status, LogStatus.Released), ct);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken ct)
    {
        var log = await db.Logs.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (log is null) return false;
        db.Logs.Remove(log);
        // A cut-out keeps its values when its source goes; it only forgets where it came from.
        await db.Logs.Where(l => l.SourceLogId == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.SourceLogId, (int?)null), ct);
        await db.SaveChangesAsync(ct);
        series.Delete(id);
        var original = paths.OriginalFile(id);
        if (File.Exists(original)) File.Delete(original);
        return true;
    }

    /// <summary>
    /// Saves the range [start, end] of a log as a new log (a cut-out). The source stays as it is; the new log starts at 0, remembers where it
    /// came from and has the status of its source (a cut-out of a draft is a draft, released with it).
    /// </summary>
    public async Task<LogEntry?> CutAsync(int sourceId, double start, double end, string? title, CancellationToken ct)
    {
        var source = await FindAsync(sourceId, ct);
        if (source is null || !(end > start)) return null;

        var data = await series.ReadAsync(source.Id, source.Channels.Select(c => c.Index), ct);
        var rows = Enumerable.Range(0, data.Time.Length).Where(i => data.Time[i] >= start && data.Time[i] <= end).ToArray();
        if (rows.Length < 2) return null;

        var first = data.Time[rows[0]];
        var time = rows.Select(i => Math.Round(data.Time[i] - first, 6)).ToArray();
        var ordered = source.Channels.OrderBy(c => c.Index).ToList();
        var values = ordered.Select(c => rows.Select(i => data.Channels[c.Index][i]).ToArray()).ToArray();

        var log = new LogEntry
        {
            PublicId = NewPublicId(),
            Title = string.IsNullOrWhiteSpace(title) ? $"{source.Title} ({Seconds(first)}–{Seconds(data.Time[rows[^1]])})" : title.Trim(),
            OriginalFileName = source.OriginalFileName,
            Status = source.Status,
            IsPublic = source.IsPublic,
            RecordedAt = source.RecordedAt,
            Duration = time[^1],
            SampleInterval = CsvLogReader.MedianStep(time),
            SampleCount = time.Length,
            ChannelCount = ordered.Count,
            TimeOffset = source.TimeOffset + first,
            Source = source.Source,
            MapName = source.MapName,
            MetadataJson = source.MetadataJson,
            Notes = source.Notes,
            SourceLogId = source.SourceLogId ?? source.Id,
            RangeStart = (source.RangeStart ?? 0) + first,
            RangeEnd = (source.RangeStart ?? 0) + data.Time[rows[^1]],
            Channels = BuildChannels(ordered.Select(c => (c.Header, c.Name, c.Unit, c.Kind == ChannelKind.Text,
                c.LabelsJson is null ? null : (IReadOnlyList<string>?)JsonSerializer.Deserialize<List<string>>(c.LabelsJson))).ToList(), values),
        };

        db.Logs.Add(log);
        await db.SaveChangesAsync(ct);
        await series.WriteAsync(log.Id, time, values, ct);
        return log;
    }

    /// <summary>The runs of a log (pedal at or above the threshold), for the button "Lauf erkennen".</summary>
    public async Task<IReadOnlyList<TimeRange>> DetectRunsAsync(LogEntry log, CancellationToken ct)
    {
        var numbers = log.Channels.Where(c => c.Kind == ChannelKind.Number && !c.IsConstant).ToList();
        var guess = RunDetector.GuessPedalChannel(numbers.Select(c => c.Name).ToList());
        if (guess is null) return [];
        var channel = numbers[guess.Value];
        var data = await series.ReadAsync(log.Id, [channel.Index], ct);
        // A pedal in % has 95 as threshold; a pedal in another scale 95 % of its largest value.
        var threshold = channel.Unit == "%" || channel.Max is null ? RunDetector.DefaultThreshold : channel.Max.Value * 0.95;
        return RunDetector.Detect(data.Time, data.Channels[channel.Index], threshold);
    }

    /// <summary>The log as CSV (time and every channel), for a cut-out that has no file of its own.</summary>
    public async Task<byte[]> ExportCsvAsync(LogEntry log, CancellationToken ct)
    {
        var ordered = log.Channels.OrderBy(c => c.Index).ToList();
        var data = await series.ReadAsync(log.Id, ordered.Select(c => c.Index), ct);
        var labels = ordered.ToDictionary(c => c.Index, c => c.LabelsJson is null ? null : JsonSerializer.Deserialize<List<string>>(c.LabelsJson));
        var sb = new StringBuilder();
        sb.Append("Time,").AppendJoin(',', ordered.Select(c => Quote(c.Header))).Append('\n');
        for (var r = 0; r < data.Time.Length; r++)
        {
            sb.Append(data.Time[r].ToString("0.###", CultureInfo.InvariantCulture));
            foreach (var c in ordered)
            {
                var v = data.Channels[c.Index][r];
                sb.Append(',');
                if (float.IsNaN(v)) continue;
                if (labels[c.Index] is { } l && (int)v < l.Count) sb.Append(Quote(l[(int)v]));
                else sb.Append(v.ToString("R", CultureInfo.InvariantCulture));
            }

            sb.Append('\n');
        }

        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    private static List<LogChannel> BuildChannels(
        IReadOnlyList<(string Header, string Name, string? Unit, bool IsText, IReadOnlyList<string>? Labels)> columns, IReadOnlyList<float[]> values)
    {
        var list = new List<LogChannel>();
        for (var i = 0; i < columns.Count; i++)
        {
            var (header, name, unit, isText, labels) = columns[i];
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var v in values[i])
            {
                if (float.IsNaN(v)) continue;
                if (v < min) min = v;
                if (v > max) max = v;
            }

            var any = min <= max;
            list.Add(new LogChannel
            {
                Index = i,
                Header = header,
                Name = name,
                Unit = unit,
                Kind = isText ? ChannelKind.Text : ChannelKind.Number,
                IsConstant = !any || min == max,
                Min = any ? min : null,
                Max = any ? max : null,
                LabelsJson = labels is null ? null : JsonSerializer.Serialize(labels),
            });
        }

        return list;
    }

    private static string Decode(byte[] bytes)
    {
        // UTF-8 (with or without BOM); a file that is not valid UTF-8 is read as Latin-1 (ISO-8859-1), the usual alternative of loggers.
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static string DefaultTitle(DateTime? recordedAt, string fileName)
        => recordedAt is { } at ? at.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : Path.GetFileNameWithoutExtension(fileName);

    private static string Seconds(double s) => s.ToString("0.#", CultureInfo.GetCultureInfo("de-DE")) + " s";

    private static string Quote(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    private static string NewPublicId()
    {
        const string alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return RandomNumberGenerator.GetString(alphabet, 14);
    }
}
