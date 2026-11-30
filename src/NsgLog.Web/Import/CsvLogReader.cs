using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NsgLog.Web.Import;

/// <summary>A column as read from the file.</summary>
public sealed record ParsedChannel(string Header, string Name, string? Unit, bool IsText, IReadOnlyList<string>? Labels);

/// <summary>A log as read from its file: the times (seconds from the first row), one array of values per channel (NaN = no value).</summary>
public sealed class ParsedLog
{
    public required IReadOnlyList<KeyValuePair<string, string>> Metadata { get; init; }
    public required IReadOnlyList<ParsedChannel> Channels { get; init; }
    public required double[] Time { get; init; }
    public required float[][] Values { get; init; }
    /// <summary>The time of the first row in the file (the times start at 0).</summary>
    public double TimeOffset { get; init; }
    /// <summary>The usual time between two rows (median).</summary>
    public double SampleInterval { get; init; }
    /// <summary>The file has no time column: the rows are numbered instead.</summary>
    public bool TimeIsRowNumber { get; init; }
    /// <summary>The logger, when the format was recognised (e.g. "MHD 5.24", "RaceBox").</summary>
    public string? Source { get; init; }
    public string? MapName { get; init; }
    /// <summary>When it was recorded, in the local time of the logger (from the file name or the time column).</summary>
    public DateTime? RecordedAt { get; init; }
    /// <summary>The moment of the first row in UTC, when the file says it (a time column with date and zone, e.g. RaceBox).</summary>
    public DateTime? StartUtc { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class LogFormatException(string message) : Exception(message);

/// <summary>
/// Reads a log in CSV form without knowing its columns. Worked out from the file: the separator and the decimal mark; the lines before
/// the table (<c>#Key: Value</c>, <c>Key,Value</c>, <c>Key: Value</c>, comments); the header row, a row of units under it, units in the
/// header (<c>Name (Unit)</c>, <c>Name [Unit]</c>); the time column (seconds, milliseconds, clock time, ISO timestamps) and the kind of
/// each column. A known logger (MHD, RaceBox) only adds what it names (version, map, units the file leaves out); every other file is read
/// the same way.
/// </summary>
public static partial class CsvLogReader
{
    public const int MaxRows = 2_000_000;

    public static ParsedLog Read(string text, string fileName)
    {
        var lines = text.Split('\n').Select(Clean).ToArray();
        var metadata = new List<KeyValuePair<string, string>>();
        var warnings = new List<string>();

        // 1. Where the table starts: the first line that looks like a header and is followed by rows of the same width with numbers.
        //    Everything before it is metadata or a comment.
        var (headerAt, unitsAt, separator) = FindTable(lines);
        if (headerAt < 0) throw new LogFormatException("In der Datei ist keine Tabelle mit Messwerten zu finden – ist das eine CSV-Datei?");
        for (var i = 0; i < headerAt; i++) AddMetadata(metadata, lines[i], separator);

        // 2. The header, and a row of units under it.
        var headers = Split(lines[headerAt], separator).Select(h => h.Trim()).ToList();
        var unitRow = unitsAt >= 0 ? Split(lines[unitsAt], separator).Select(u => CleanUnit(u)).ToList() : null;

        // 3. The rows, as text.
        var rows = new List<string[]>();
        var shortRows = 0;
        for (var at = Math.Max(headerAt, unitsAt) + 1; at < lines.Length; at++)
        {
            var line = lines[at];
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var cells = Split(line, separator);
            // A repeated header (some loggers write it again after a pause) is no row of values.
            if (cells.Count == headers.Count && cells.Select(c => c.Trim()).SequenceEqual(headers)) continue;
            if (cells.Count != headers.Count && !(cells.Count == headers.Count + 1 && cells[^1].Trim().Length == 0)) shortRows++;
            var row = new string[headers.Count];
            for (var i = 0; i < row.Length; i++) row[i] = i < cells.Count ? cells[i].Trim() : string.Empty;
            rows.Add(row);
            if (rows.Count > MaxRows) throw new LogFormatException($"Die Datei hat mehr als {MaxRows:N0} Zeilen.");
        }

        if (rows.Count == 0) throw new LogFormatException("Die Datei enthält keine Messwerte.");
        if (shortRows > 0) warnings.Add($"{shortRows} Zeilen hatten nicht so viele Werte wie die Kopfzeile Spalten; fehlende Werte sind leer.");

        // 4. The decimal mark: with ";" (or a tab) as separator a comma in the numbers is a decimal comma.
        var decimalComma = separator != ',' && rows.Take(50).SelectMany(r => r).Any(c => DecimalCommaRegex().IsMatch(c));

        // 5. Each column: numbers or text.
        var numbers = new float[headers.Count][];
        var isText = new bool[headers.Count];
        var labels = new List<string>?[headers.Count];
        var filledAny = new bool[headers.Count];
        for (var col = 0; col < headers.Count; col++)
        {
            var values = new float[rows.Count];
            int numeric = 0, filled = 0;
            for (var r = 0; r < rows.Count; r++)
            {
                var cell = rows[r][col];
                if (cell.Length == 0) { values[r] = float.NaN; continue; }
                filled++;
                if (TryNumber(cell, decimalComma, out var v)) { values[r] = (float)v; numeric++; }
                else values[r] = float.NaN;
            }

            filledAny[col] = filled > 0;
            if (filled > 0 && numeric < filled * 0.9)
            {
                // Text: each distinct value gets a number (its position), drawn as steps.
                isText[col] = true;
                var lookup = new Dictionary<string, int>(StringComparer.Ordinal);
                var list = new List<string>();
                for (var r = 0; r < rows.Count; r++)
                {
                    var cell = rows[r][col];
                    if (cell.Length == 0) { values[r] = float.NaN; continue; }
                    if (!lookup.TryGetValue(cell, out var index)) { index = list.Count; lookup[cell] = index; list.Add(cell); }
                    values[r] = index;
                }

                labels[col] = list;
            }

            numbers[col] = values;
        }

        // 6. The time column: named so, else the first column when it is numbers that rise; else the row number.
        var timeCol = headers.FindIndex(h => TimeHeaderRegex().IsMatch(SplitUnit(h).Name));
        if (timeCol < 0 && !isText[0] && Rises(numbers[0])) timeCol = 0;
        double[] time;
        DateTime? startUtc = null;
        var timeIsRow = false;
        if (timeCol >= 0 && isText[timeCol])
        {
            var clock = ParseClockTimes(rows, timeCol);
            if (clock is null)
            {
                timeIsRow = true;
                time = [];
            }
            else
            {
                time = clock.Value.Seconds;
                startUtc = clock.Value.FirstUtc;
            }
        }
        else if (timeCol >= 0)
        {
            // Full precision for the time: the cells again as double; milliseconds become seconds.
            time = new double[rows.Count];
            for (var r = 0; r < rows.Count; r++) time[r] = TryNumber(rows[r][timeCol], decimalComma, out var t) ? t : double.NaN;
            var unit = unitRow is not null && timeCol < unitRow.Count && unitRow[timeCol].Length > 0 ? unitRow[timeCol] : SplitUnit(headers[timeCol]).Unit;
            var scale = TimeScale(headers[timeCol], unit, time);
            if (scale.Factor != 1)
            {
                for (var r = 0; r < time.Length; r++) time[r] *= scale.Factor;
                if (scale.Guessed) warnings.Add("Die Zeitspalte wurde als Millisekunden gelesen.");
            }
        }
        else
        {
            timeIsRow = true;
            time = [];
        }

        if (timeIsRow)
        {
            time = Enumerable.Range(0, rows.Count).Select(i => (double)i).ToArray();
            warnings.Add("Keine Zeitspalte erkannt: die Zeilen sind durchnummeriert.");
            // A column named like a time whose cells are no times stays a channel of its own.
            timeCol = -1;
        }

        var keep = Enumerable.Range(0, rows.Count).Where(r => !double.IsNaN(time[r])).ToArray();
        if (keep.Length < rows.Count) warnings.Add($"{rows.Count - keep.Length} Zeilen ohne Zeitwert wurden übersprungen.");
        if (keep.Length == 0) throw new LogFormatException("Keine Zeile hat einen Zeitwert.");

        var offset = time[keep[0]];
        var times = keep.Select(r => Math.Round(time[r] - offset, 6)).ToArray();

        // 7. What a known logger adds (it never removes a column the file has, except a plain row counter).
        var format = KnownFormat.Detect(metadata, headers);

        // 8. The channels: every column except the time, a column without name and values, and a row counter of a known format.
        var channels = new List<ParsedChannel>();
        var values2 = new List<float[]>();
        string? source = format?.Source, map = null;
        for (var col = 0; col < headers.Count; col++)
        {
            if (col == timeCol) continue;
            if (headers[col].Length == 0 && !filledAny[col]) continue;
            if (format?.Skip.Contains(headers[col]) == true) continue;
            var header = headers[col].Length > 0 ? headers[col] : $"Spalte {col + 1}";
            var (name, unit) = SplitUnit(header);
            if (unit is null && unitRow is not null && col < unitRow.Count && unitRow[col].Length > 0) unit = unitRow[col];
            if (unit is null && format?.Units.TryGetValue(name, out var known) == true) unit = known;

            // MHD names its version and map in the header of the last column ("MHD 5.24 00003076501103 55p_VO_xyz.mhd").
            var mhd = MhdHeaderRegex().Match(header);
            if (mhd.Success)
            {
                source = $"MHD {mhd.Groups[1].Value}";
                map = mhd.Groups[3].Value;
            }

            channels.Add(new ParsedChannel(headers[col], name, unit, isText[col], labels[col]));
            values2.Add(keep.Length == rows.Count ? numbers[col] : keep.Select(r => numbers[col][r]).ToArray());
        }

        if (channels.Count == 0) throw new LogFormatException("Die Datei enthält außer der Zeit keine Spalten.");

        return new ParsedLog
        {
            Metadata = metadata,
            Channels = channels,
            Time = times,
            Values = [.. values2],
            TimeOffset = offset,
            SampleInterval = MedianStep(times),
            TimeIsRowNumber = timeIsRow,
            Source = source,
            MapName = map,
            StartUtc = startUtc,
            RecordedAt = DateFromFileName(fileName) ?? (startUtc is { } utc ? ToLocal(utc) : null),
            Warnings = warnings,
        };
    }

    /// <summary>"Boost (Bar)" → ("Boost", "Bar"); "RPM [rpm]" → ("RPM", "rpm"); "IAT (*C)" → ("IAT", "°C"); "Gear (-)" → ("Gear", null).</summary>
    public static (string Name, string? Unit) SplitUnit(string header)
    {
        var m = UnitRegex().Match(header);
        if (!m.Success) return (header.Trim(), null);
        var unit = CleanUnit(m.Groups[2].Value);
        return (m.Groups[1].Value.Trim(), unit.Length == 0 ? null : unit);
    }

    public static double MedianStep(double[] times)
    {
        if (times.Length < 2) return 0;
        var steps = new double[times.Length - 1];
        for (var i = 1; i < times.Length; i++) steps[i - 1] = times[i] - times[i - 1];
        Array.Sort(steps);
        return Math.Round(steps[steps.Length / 2], 6);
    }

    /// <summary>"2026-06-06_12_11_26_…" → 06.06.2026 12:11:26 (the logger's local time).</summary>
    public static DateTime? DateFromFileName(string fileName)
    {
        var m = FileDateRegex().Match(Path.GetFileName(fileName));
        if (!m.Success) return null;
        return DateTime.TryParseExact(
            $"{m.Groups[1].Value} {m.Groups[2].Value}:{m.Groups[3].Value}:{m.Groups[4].Value}",
            "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;
    }

    // ---- where the table starts ---------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The header row (and a row of units under it): a row of names followed by rows of values of the same width. Of several such tables
    /// (RaceBox has a small one of run times above its data) the one with the most rows wins; counted up to 50 rows, the earlier on a tie.
    /// </summary>
    private static (int Header, int Units, char Separator) FindTable(string[] lines)
    {
        const int enough = 50;
        (int Header, int Units, char Separator, int Rows, int Width) best = (-1, -1, ',', 0, 0);
        for (var i = 0; i < lines.Length && i < 500 && best.Rows < enough; i++)
        {
            var line = lines[i];
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var separator = DetectSeparator(line);
            var cells = Split(line, separator);
            if (cells.Count < 2 || !MostlyNames(cells)) continue;

            // The next line with content: a row of units may come first, then the rows of values.
            var next = NextLines(lines, i + 1, 1);
            if (next.Count == 0) continue;
            var units = -1;
            var from = next[0];
            var first = Split(lines[from], separator);
            if (Fits(first, cells) && !MostlyValues(first) && LooksLikeUnits(first))
            {
                units = from;
                from++;
            }

            // The table with more rows wins; with as many rows, the wider one.
            var rows = ValueRows(lines, from, separator, cells, enough);
            if (rows > best.Rows || (rows == best.Rows && rows > 0 && cells.Count > best.Width)) best = (i, units, separator, rows, cells.Count);
        }

        return best.Rows > 0 ? (best.Header, best.Units, best.Separator) : (-1, -1, ',');
    }

    /// <summary>How many rows of values that fit the header follow from <paramref name="from"/> (blank and "#" lines skipped), up to <paramref name="max"/>.</summary>
    private static int ValueRows(string[] lines, int from, char separator, List<string> header, int max)
    {
        var count = 0;
        for (var i = from; i < lines.Length && count < max; i++)
        {
            if (lines[i].Length == 0 || lines[i].StartsWith('#')) continue;
            var row = Split(lines[i], separator);
            if (!Fits(row, header) || !MostlyValues(row)) break;
            count++;
        }

        return count;
    }

    /// <summary>A row fits the header when it is as wide, or one wider or narrower only by an empty cell at the end (a trailing separator).</summary>
    private static bool Fits(List<string> row, List<string> header)
        => row.Count == header.Count
           || (row.Count == header.Count + 1 && row[^1].Trim().Length == 0)
           || (row.Count + 1 == header.Count && header[^1].Trim().Length == 0);

    private static List<int> NextLines(string[] lines, int from, int count)
    {
        var found = new List<int>();
        for (var i = from; i < lines.Length && found.Count < count; i++)
        {
            if (lines[i].Length > 0 && !lines[i].StartsWith('#')) found.Add(i);
        }

        return found;
    }


    private static bool MostlyNames(List<string> cells)
    {
        var filled = cells.Where(c => c.Trim().Length > 0).ToList();
        return filled.Count >= 2 && filled.Count(c => !LooksLikeValue(c.Trim())) * 2 > filled.Count;
    }

    private static bool MostlyValues(List<string> cells)
    {
        var filled = cells.Where(c => c.Trim().Length > 0).ToList();
        return filled.Count > 0 && filled.Count(c => LooksLikeValue(c.Trim())) * 2 >= filled.Count;
    }

    /// <summary>A row of units: short cells such as "rpm", "°C", "[bar]", "(s)", "%", or empty.</summary>
    private static bool LooksLikeUnits(List<string> cells)
        => cells.All(c => c.Trim().Length <= 12) && cells.Any(c => c.Trim().Length > 0);

    private static bool LooksLikeValue(string cell)
        => double.TryParse(cell.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _)
           || ClockRegex().IsMatch(cell);

    /// <summary>
    /// A line before the table: "Key: Value" (also after "#") when the colon comes before the separator of the table, else
    /// "Key,Value[,…]" split at that separator; anything else is a comment.
    /// </summary>
    private static void AddMetadata(List<KeyValuePair<string, string>> metadata, string line, char separator)
    {
        if (line.Length == 0) return;
        string key, value;
        var body = line.TrimStart('#').Trim();
        var colon = body.IndexOf(':');
        var split = body.IndexOf(separator);
        if (colon > 0 && (split < 0 || colon < split))
        {
            key = body[..colon].Trim();
            value = body[(colon + 1)..].Trim();
        }
        else if (split > 0)
        {
            var cells = Split(body, separator).Select(c => c.Trim()).ToList();
            key = cells[0];
            value = string.Join(", ", cells.Skip(1).Where(c => c.Length > 0));
        }
        else
        {
            return;
        }

        if (key.Length == 0 || value.Length == 0 || key.Equals("Encoding", StringComparison.OrdinalIgnoreCase)) return;
        var unique = key;
        for (var n = 2; metadata.Any(kv => kv.Key == unique); n++) unique = $"{key} ({n})";
        metadata.Add(new(unique, value));
    }

    // ---- values and time ----------------------------------------------------------------------------------------------------------------

    private static string Clean(string line) => line.TrimEnd('\r').Trim('﻿').Trim();

    /// <summary>"[rpm]" → "rpm", "(*C)" → "°C", "-" → "".</summary>
    private static string CleanUnit(string unit)
    {
        var u = unit.Trim().Trim('[', ']', '(', ')').Trim().Replace('*', '°');
        return u is "-" or "--" ? string.Empty : u;
    }

    private static char DetectSeparator(string header)
    {
        var candidates = new[] { ',', ';', '\t', '|' };
        return candidates.OrderByDescending(c => header.Count(ch => ch == c)).First();
    }

    /// <summary>Splits a line at the separator; a cell in double quotes may hold the separator ("" is a quote).</summary>
    private static List<string> Split(string line, char separator)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"' && sb.ToString().Trim().Length == 0) { sb.Clear(); quoted = true; }
            else if (c == separator) { cells.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }

        cells.Add(sb.ToString());
        return cells;
    }

    private static bool TryNumber(string cell, bool decimalComma, out double value)
    {
        var s = decimalComma ? cell.Replace(',', '.') : cell;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    private static bool Rises(float[] values)
    {
        var last = float.NegativeInfinity;
        int seen = 0, falls = 0;
        foreach (var v in values)
        {
            if (float.IsNaN(v)) continue;
            if (v < last) falls++;
            last = v;
            seen++;
        }

        return seen > 1 && falls <= seen / 100;
    }

    /// <summary>
    /// The factor that turns the time column into seconds: milliseconds (named so: "Time (ms)", "time_ms", "Millis") or, without a name,
    /// whole numbers more than ten apart (no logger writes one row every ten seconds); microseconds when named so.
    /// </summary>
    private static (double Factor, bool Guessed) TimeScale(string header, string? unit, double[] time)
    {
        var u = (unit ?? string.Empty).ToLowerInvariant();
        var h = header.ToLowerInvariant();
        if (u is "ms" or "msec" or "millis" || MillisHeaderRegex().IsMatch(h)) return (0.001, false);
        if (u is "us" or "µs" || h.Contains("micros", StringComparison.Ordinal)) return (0.000001, false);
        if (u is "s" or "sec" or "sek") return (1, false);
        var sample = time.Where(t => !double.IsNaN(t)).Take(200).ToArray();
        if (sample.Length > 2 && sample.All(t => Math.Abs(t - Math.Round(t)) < 1e-9) && MedianStep(sample) >= 10) return (0.001, true);
        return (1, false);
    }

    /// <summary>A time column written as clock time ("12:11:26.512") or as a date with time ("2026-06-06T10:11:15.520Z"): seconds since the first row.</summary>
    private static (double[] Seconds, DateTime? FirstUtc)? ParseClockTimes(List<string[]> rows, int col)
    {
        var result = new double[rows.Count];
        DateTime? first = null;
        var hasDate = false;
        double days = 0, last = double.NegativeInfinity;
        for (var r = 0; r < rows.Count; r++)
        {
            var cell = rows[r][col];
            if (cell.Length == 0) { result[r] = double.NaN; continue; }

            // A clock time without a date: "12:11:26.512", "11:26.5" (minutes and seconds); past midnight it goes on counting.
            var clock = ClockOnlyRegex().Match(cell);
            if (clock.Success)
            {
                var seconds = (clock.Groups[1].Success ? int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 : 0)
                    + int.Parse(clock.Groups[2].Value, CultureInfo.InvariantCulture) * 60
                    + double.Parse(clock.Groups[3].Value.Replace(',', '.'), CultureInfo.InvariantCulture);
                if (seconds + days < last - 43200) days += 86400;
                result[r] = last = seconds + days;
                continue;
            }

            if (!DateTime.TryParse(cell, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var dt)
                && !DateTime.TryParse(cell, CultureInfo.GetCultureInfo("de-DE"), DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out dt)) return null;
            hasDate = true;
            first ??= dt;
            result[r] = (dt - first.Value).TotalSeconds;
        }

        // Only a time with a zone is a moment (ISO with Z or offset); a date without one is the logger's local time.
        var zoned = hasDate && rows.Select(row => row[col]).FirstOrDefault(c => c.Length > 0) is { } sample && ZoneRegex().IsMatch(sample);
        return (result, zoned ? first : null);
    }

    /// <summary>A moment in UTC as the local time of nsgLog's time zone (TZ, Europe/Berlin by default).</summary>
    public static DateTime ToLocal(DateTime utc)
    {
        var zone = Environment.GetEnvironmentVariable("TZ") is { Length: > 0 } tz ? tz : "Europe/Berlin";
        try
        {
            return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(zone));
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        }
    }

    [GeneratedRegex(@"^(.*?)\s*[\(\[]([^()\[\]]*)[\)\]]\s*$")]
    private static partial Regex UnitRegex();

    [GeneratedRegex(@"^(time|zeit|t|timestamp|zeitstempel|time[ _]?stamp|sec(onds)?|sekunden|time[ _]?s|time[ _]?ms|elapsed( time)?|log ?time|device ?time)$", RegexOptions.IgnoreCase)]
    private static partial Regex TimeHeaderRegex();

    [GeneratedRegex(@"(^|[ _\(\[])(ms|msec|millis(econds)?)([ _\)\]]|$)|time_?ms", RegexOptions.IgnoreCase)]
    private static partial Regex MillisHeaderRegex();

    [GeneratedRegex(@"^MHD\s+([\d.]+)\s+(\S+)\s+(.+?)(\.mhd)?$", RegexOptions.IgnoreCase)]
    private static partial Regex MhdHeaderRegex();

    [GeneratedRegex(@"^-?\d+,\d+$")]
    private static partial Regex DecimalCommaRegex();

    [GeneratedRegex(@"^\d{1,4}([:\-/.T ]\d{1,2}){1,6}([.,]\d+)?(Z|[+\-]\d{2}:?\d{2})?$")]
    private static partial Regex ClockRegex();

    [GeneratedRegex(@"(Z|[+\-]\d{2}:?\d{2})$")]
    private static partial Regex ZoneRegex();

    [GeneratedRegex(@"^(?:(\d{1,2}):)?(\d{1,2}):(\d{2}(?:[.,]\d+)?)$")]
    private static partial Regex ClockOnlyRegex();

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2})[_ T](\d{2})[_:\-.](\d{2})[_:\-.](\d{2})")]
    private static partial Regex FileDateRegex();
}
