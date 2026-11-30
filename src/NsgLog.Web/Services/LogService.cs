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

    /// <summary>Imports a file as a log of <paramref name="ownerId"/> with the given visibility; the same file of the same owner is not imported twice.</summary>
    public async Task<ImportResult> ImportAsync(Stream content, string fileName, bool release, int ownerId, Visibility visibility, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length == 0) return new ImportResult(null, null, "Die Datei ist leer.", []);
        if (buffer.Length > MaxFileBytes) return new ImportResult(null, null, "Die Datei ist größer als 100 MB.", []);
        var bytes = buffer.ToArray();

        // A compressed log (COBB Accessport keeps its logs as .csv.gz): unpacked first; the original file stays as it was uploaded.
        var text = bytes;
        var parseName = fileName;
        if (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            try
            {
                using var gzip = new System.IO.Compression.GZipStream(new MemoryStream(bytes), System.IO.Compression.CompressionMode.Decompress);
                using var unpacked = new MemoryStream();
                await gzip.CopyToAsync(unpacked, ct);
                if (unpacked.Length > MaxFileBytes * 4) return new ImportResult(null, null, "Die entpackte Datei ist zu groß.", []);
                text = unpacked.ToArray();
                parseName = fileName.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? fileName[..^3] : fileName;
            }
            catch (InvalidDataException)
            {
                return new ImportResult(null, null, "Die gepackte Datei ist beschädigt.", []);
            }
        }

        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var duplicate = await db.Logs.AsNoTracking().FirstOrDefaultAsync(l => l.OwnerId == ownerId && l.FileSha256 == sha, ct);
        if (duplicate is not null) return new ImportResult(null, duplicate, null, []);

        ParsedLog parsed;
        try
        {
            parsed = LogFileReader.Read(Decode(text), parseName);
        }
        catch (LogFormatException ex)
        {
            return new ImportResult(null, null, ex.Message, []);
        }

        var log = new LogEntry
        {
            PublicId = NewPublicId(),
            Title = DefaultTitle(parsed.RecordedAt, fileName, parsed.Source),
            OriginalFileName = Path.GetFileName(fileName),
            FileSha256 = sha,
            FileSize = bytes.Length,
            Status = release ? LogStatus.Released : LogStatus.Draft,
            OwnerId = ownerId,
            Visibility = visibility,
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

    /// <summary>The logs of one owner with this status, newest first.</summary>
    public Task<List<LogEntry>> ListAsync(int ownerId, LogStatus status, string? search, CancellationToken ct)
        => Search(db.Logs.AsNoTracking().Where(l => l.OwnerId == ownerId && l.Status == status), search)
            .OrderByDescending(l => l.RecordedAt ?? l.CreatedUtc).ThenByDescending(l => l.Id).ToListAsync(ct);

    /// <summary>The released logs of the others that a signed-in user may see ("Von anderen"), with their owner, newest first.</summary>
    public Task<List<LogEntry>> ListOthersAsync(int userId, string? search, CancellationToken ct)
        => Search(db.Logs.AsNoTracking().Include(l => l.Owner)
                .Where(l => l.OwnerId != userId && l.Status == LogStatus.Released && l.Visibility != Visibility.Private), search, own: false)
            .OrderByDescending(l => l.RecordedAt ?? l.CreatedUtc).ThenByDescending(l => l.Id).ToListAsync(ct);

    public Task<int> CountAsync(int ownerId, LogStatus status, CancellationToken ct)
        => db.Logs.CountAsync(l => l.OwnerId == ownerId && l.Status == status, ct);

    /// <summary>All logs with this status, of every owner (the numbers MatOS shows, nothing of their content).</summary>
    public Task<int> CountAllAsync(LogStatus status, CancellationToken ct) => db.Logs.CountAsync(l => l.Status == status, ct);

    /// <summary>The logs with the text in title or notes; in one's own logs also in file name and map (which others do not see).</summary>
    private static IQueryable<LogEntry> Search(IQueryable<LogEntry> query, string? search, bool own = true)
    {
        if (string.IsNullOrWhiteSpace(search)) return query;
        var s = search.Trim();
        return own
            ? query.Where(l => EF.Functions.Like(l.Title, $"%{s}%") || EF.Functions.Like(l.OriginalFileName, $"%{s}%")
                || (l.MapName != null && EF.Functions.Like(l.MapName, $"%{s}%")) || (l.Notes != null && EF.Functions.Like(l.Notes, $"%{s}%")))
            : query.Where(l => EF.Functions.Like(l.Title, $"%{s}%") || (l.Notes != null && EF.Functions.Like(l.Notes, $"%{s}%")));
    }

    public Task<LogEntry?> FindAsync(int id, CancellationToken ct)
        => db.Logs.Include(l => l.Channels.OrderBy(c => c.Index)).FirstOrDefaultAsync(l => l.Id == id, ct);

    /// <summary>The log of a link, with its channels and owner. The caller checks with <see cref="Access"/> who may see it.</summary>
    public Task<LogEntry?> FindByPublicIdAsync(string publicId, CancellationToken ct)
        => db.Logs.AsNoTracking().Include(l => l.Owner).Include(l => l.Channels.OrderBy(c => c.Index))
            .FirstOrDefaultAsync(l => l.PublicId == publicId, ct);

    public Task<string?> TitleOfAsync(int id, CancellationToken ct)
        => db.Logs.Where(l => l.Id == id).Select(l => l.Title).FirstOrDefaultAsync(ct);

    /// <summary>Title, notes and visibility of a log (its owner only: the caller checks).</summary>
    public async Task<bool> UpdateAsync(int id, string title, string? notes, Visibility visibility, CancellationToken ct)
    {
        var log = await db.Logs.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (log is null) return false;
        log.Title = string.IsNullOrWhiteSpace(title) ? log.Title : title.Trim();
        log.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        log.Visibility = Enum.IsDefined(visibility) ? visibility : Visibility.Private;
        await db.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ReleaseAsync(int id, CancellationToken ct)
        => await db.Logs.Where(l => l.Id == id && l.Status == LogStatus.Draft)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Status, LogStatus.Released), ct) > 0;

    /// <summary>Deletes the logs of <paramref name="ownerId"/> with these public ids (the choice of a list); answers how many there were.</summary>
    public async Task<int> DeleteManyAsync(int ownerId, IEnumerable<string> publicIds, CancellationToken ct)
    {
        var wanted = publicIds.Distinct().ToList();
        var ids = await db.Logs.Where(l => l.OwnerId == ownerId && wanted.Contains(l.PublicId)).Select(l => l.Id).ToListAsync(ct);
        foreach (var id in ids) await DeleteAsync(id, ct);
        return ids.Count;
    }

    /// <summary>Releases the drafts of <paramref name="ownerId"/> with these public ids; answers how many were drafts.</summary>
    public async Task<int> ReleaseManyAsync(int ownerId, IEnumerable<string> publicIds, CancellationToken ct)
    {
        var wanted = publicIds.Distinct().ToList();
        return await db.Logs.Where(l => l.OwnerId == ownerId && wanted.Contains(l.PublicId) && l.Status == LogStatus.Draft)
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
    /// came from and has the owner, the visibility and the status of its source (a cut-out of a draft is a draft, released with it).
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
            OwnerId = source.OwnerId,
            Visibility = source.Visibility,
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

    /// <summary>
    /// Merges several logs into a new one, aligned as a comparison aligns them: a log is taken from its start on at x = time − start + offset.
    /// The new log has every x of every log (so nothing is lost of a faster logger); each log's channels are interpolated onto them
    /// (numbers linearly, text as the last value), only between two of its own rows that are close (no line across a gap of the
    /// recording) and never beyond its own first and last row. A name that is already taken gets the logger or title of its log added.
    /// The logs stay as they are. The new log belongs to <paramref name="userId"/>, who must be able to see every log of it; it gets his
    /// usual visibility, but never a more open one than a log of another owner in it.
    /// </summary>
    public async Task<LogEntry?> MergeAsync(IReadOnlyList<ComparisonItemState> parts, int userId, CancellationToken ct)
    {
        var merger = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (merger is null) return null;
        var sources = new List<(LogEntry Log, SeriesData Data, double[] X, int From)>();
        foreach (var part in parts.DistinctBy(p => p.LogPublicId).Take(ComparisonService.MaxLogs))
        {
            var log = await db.Logs.VisibleTo(new Viewer(userId)).Include(l => l.Channels.OrderBy(c => c.Index))
                .FirstOrDefaultAsync(l => l.PublicId == part.LogPublicId, ct);
            if (log is null) continue;
            var data = await series.ReadAsync(log.Id, log.Channels.Select(c => c.Index), ct);
            var from = Array.FindIndex(data.Time, t => t >= part.Start);
            if (from < 0) continue;
            var x = data.Time.Skip(from).Select(t => Math.Round(t - part.Start + part.Offset, 4)).ToArray();
            sources.Add((log, data, x, from));
        }

        if (sources.Count < 2) return null;

        // Every x of every log, once.
        var grid = sources.SelectMany(s => s.X).Distinct().Order().ToArray();
        var origin = grid[0];
        var time = grid.Select(x => Math.Round(x - origin, 6)).ToArray();

        var columns = new List<(string Header, string Name, string? Unit, bool IsText, IReadOnlyList<string>? Labels)>();
        var values = new List<float[]>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var metadata = new Dictionary<string, string>();
        foreach (var (log, data, x, from) in sources)
        {
            // Of another owner's log the merger gets what he sees of it: no position (GPS), no VIN, no map.
            var foreign = log.OwnerId != userId;
            var label = log.Source ?? log.Title;
            var gap = Math.Max(log.SampleInterval * 5, 0.5);
            foreach (var channel in log.Channels.OrderBy(c => c.Index))
            {
                if (foreign && PrivateChannels.IsPrivate(channel.Name)) continue;
                var name = channel.Name;
                if (!names.Add(name))
                {
                    name = $"{channel.Name} ({label})";
                    for (var n = 2; !names.Add(name); n++) name = $"{channel.Name} ({label} {n})";
                }

                var isText = channel.Kind == ChannelKind.Text;
                var own = data.Channels[channel.Index].Skip(from).ToArray();
                values.Add(Resampling.Resample(x, own, grid, gap, isText));
                var labels = channel.LabelsJson is null ? null : JsonSerializer.Deserialize<List<string>>(channel.LabelsJson);
                columns.Add((name == channel.Name ? channel.Header : $"{channel.Header} ({label})", name, channel.Unit, isText, labels));
            }

            foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(log.MetadataJson) ?? [])
            {
                if (foreign && PrivateChannels.IsPrivateKey(key)) continue;
                metadata.TryAdd(metadata.ContainsKey(key) ? $"{label}: {key}" : key, value);
            }
        }

        var first = sources[0].Log;
        var mine = sources.Select(s => s.Log).Where(l => l.OwnerId == userId).ToList();
        var titles = string.Join(" + ", sources.Select(s => s.Log.Title));
        var merged = new LogEntry
        {
            PublicId = NewPublicId(),
            Title = titles.Length <= 200 ? titles : titles[..197] + "…",
            OriginalFileName = mine.FirstOrDefault()?.OriginalFileName ?? "zusammengefuehrt.csv",
            Status = sources.All(s => s.Log.Status == LogStatus.Released) ? LogStatus.Released : LogStatus.Draft,
            OwnerId = userId,
            Visibility = Access.MergedVisibility(merger.DefaultVisibility, userId, sources.Select(s => s.Log)),
            RecordedAt = first.RecordedAt,
            Duration = time[^1],
            SampleInterval = CsvLogReader.MedianStep(time),
            SampleCount = time.Length,
            ChannelCount = columns.Count,
            Source = string.Join(" + ", sources.Select(s => s.Log.Source ?? "CSV").Distinct()),
            MapName = mine.Select(l => l.MapName).FirstOrDefault(m => m is not null),
            MetadataJson = JsonSerializer.Serialize(metadata),
            Notes = "Zusammengeführt aus: " + string.Join(", ", sources.Select(s => s.Log.Title)),
            Channels = BuildChannels(columns, values),
        };

        db.Logs.Add(merged);
        await db.SaveChangesAsync(ct);
        await series.WriteAsync(merged.Id, time, values, ct);
        logger.LogInformation("Merged {Count} logs into log {Id} ({Rows} rows, {Channels} channels)", sources.Count, merged.Id, time.Length, columns.Count);
        return merged;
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

    // "06.06.2026 12:11 · RaceBox": the moment, and the logger when it is known (two loggers of one run have the same moment).
    private static string DefaultTitle(DateTime? recordedAt, string fileName, string? source)
    {
        var title = recordedAt is { } at ? at.ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture) : Path.GetFileNameWithoutExtension(fileName);
        var logger = source?.Split(' ')[0];
        return logger is { Length: > 0 } && !title.Contains(logger, StringComparison.OrdinalIgnoreCase) ? $"{title} · {logger}" : title;
    }

    private static string Seconds(double s) => s.ToString("0.#", CultureInfo.GetCultureInfo("de-DE")) + " s";

    private static string Quote(string s) => s.Contains(',') || s.Contains('"') ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    private static string NewPublicId()
    {
        const string alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return RandomNumberGenerator.GetString(alphabet, 14);
    }
}
