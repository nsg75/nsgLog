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
    /// <summary>The time of the first row in the file.</summary>
    public double TimeOffset { get; init; }
    /// <summary>The usual time between two rows (median).</summary>
    public double SampleInterval { get; init; }
    /// <summary>The file has no time column: the rows are numbered instead.</summary>
    public bool TimeIsRowNumber { get; init; }
    public string? Source { get; init; }
    public string? MapName { get; init; }
    public DateTime? RecordedAt { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class LogFormatException(string message) : Exception(message);

/// <summary>
/// Reads a log in CSV form without knowing its columns: the separator, the decimal mark, the lines <c>#Key: Value</c> at the top, the header
/// (<c>Name (Unit)</c>), the time column and the kind of each column are worked out from the file. Recognising a known logger (MHD) only adds
/// what it names (version and map); every other file is read the same way.
/// </summary>
public static partial class CsvLogReader
{
    public const int MaxRows = 2_000_000;

    public static ParsedLog Read(string text, string fileName)
    {
        var lines = text.Split('\n');
        var metadata = new List<KeyValuePair<string, string>>();
        var warnings = new List<string>();

        // 1. The lines before the header: "#Key: Value" (a "#" line without a colon is a comment), blank lines.
        var at = 0;
        for (; at < lines.Length; at++)
        {
            var line = Clean(lines[at]);
            if (line.Length == 0) continue;
            if (!line.StartsWith('#')) break;
            var body = line[1..].Trim();
            var colon = body.IndexOf(':');
            if (colon > 0)
            {
                var key = body[..colon].Trim();
                if (!key.Equals("Encoding", StringComparison.OrdinalIgnoreCase))
                {
                    metadata.Add(new(key, body[(colon + 1)..].Trim()));
                }
            }
        }

        if (at >= lines.Length) throw new LogFormatException("Die Datei enthält keine Kopfzeile mit Spalten.");

        // 2. The header and the separator.
        var headerLine = Clean(lines[at++]);
        var separator = DetectSeparator(headerLine);
        var headers = Split(headerLine, separator).Select(h => h.Trim()).ToList();
        if (headers.Count < 2) throw new LogFormatException("Die Kopfzeile hat weniger als zwei Spalten – ist das eine CSV-Datei?");

        // 3. The rows, as text.
        var rows = new List<string[]>();
        var shortRows = 0;
        for (; at < lines.Length; at++)
        {
            var line = Clean(lines[at]);
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var cells = Split(line, separator);
            if (cells.Count != headers.Count) shortRows++;
            var row = new string[headers.Count];
            for (var i = 0; i < row.Length; i++) row[i] = i < cells.Count ? cells[i].Trim() : string.Empty;
            rows.Add(row);
            if (rows.Count > MaxRows) throw new LogFormatException($"Die Datei hat mehr als {MaxRows:N0} Zeilen.");
        }

        if (rows.Count == 0) throw new LogFormatException("Die Datei enthält keine Messwerte.");
        if (shortRows > 0) warnings.Add($"{shortRows} Zeilen hatten nicht so viele Werte wie die Kopfzeile Spalten; fehlende Werte sind leer.");

        // 4. The decimal mark: with ";" as separator a comma in the numbers is a decimal comma.
        var decimalComma = separator == ';' && rows.Take(50).SelectMany(r => r).Any(c => DecimalCommaRegex().IsMatch(c));

        // 5. Each column: numbers or text.
        var numbers = new float[headers.Count][];
        var isText = new bool[headers.Count];
        var labels = new List<string>?[headers.Count];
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
        var timeCol = headers.FindIndex(h => TimeHeaderRegex().IsMatch(h));
        if (timeCol < 0 && !isText[0] && Rises(numbers[0])) timeCol = 0;
        double[] time;
        double[]? textTime = null;
        if (timeCol >= 0 && isText[timeCol]) textTime = ParseClockTimes(rows, timeCol);
        var timeIsRow = timeCol < 0 || (isText[timeCol] && textTime is null);
        if (timeIsRow)
        {
            time = Enumerable.Range(0, rows.Count).Select(i => (double)i).ToArray();
            warnings.Add("Keine Zeitspalte erkannt: die Zeilen sind durchnummeriert.");
            // A column named like a time whose cells are no times stays a channel of its own.
            timeCol = -1;
        }
        else if (textTime is not null)
        {
            time = textTime;
        }
        else
        {
            // Full precision for the time: parse the cells again as double.
            time = new double[rows.Count];
            for (var r = 0; r < rows.Count; r++)
            {
                time[r] = TryNumber(rows[r][timeCol], decimalComma, out var t) ? t : double.NaN;
            }
        }

        var keep = Enumerable.Range(0, rows.Count).Where(r => !double.IsNaN(time[r])).ToArray();
        if (keep.Length < rows.Count) warnings.Add($"{rows.Count - keep.Length} Zeilen ohne Zeitwert wurden übersprungen.");
        if (keep.Length == 0) throw new LogFormatException("Keine Zeile hat einen Zeitwert.");

        var offset = time[keep[0]];
        var times = keep.Select(r => Math.Round(time[r] - offset, 6)).ToArray();

        // 7. The channels: every column except the time.
        var channels = new List<ParsedChannel>();
        var values2 = new List<float[]>();
        string? source = null, map = null;
        for (var col = 0; col < headers.Count; col++)
        {
            if (col == timeCol) continue;
            var header = headers[col].Length > 0 ? headers[col] : $"Spalte {col + 1}";
            var (name, unit) = SplitUnit(header);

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
            RecordedAt = DateFromFileName(fileName),
            Warnings = warnings,
        };
    }

    /// <summary>"Boost (Bar)" → ("Boost", "bar" as written); "IAT (*C)" → ("IAT", "°C"); "Gear (-)" → ("Gear", null).</summary>
    public static (string Name, string? Unit) SplitUnit(string header)
    {
        var m = UnitRegex().Match(header);
        if (!m.Success) return (header.Trim(), null);
        var unit = m.Groups[2].Value.Trim().Replace('*', '°');
        return (m.Groups[1].Value.Trim(), unit is "" or "-" ? null : unit);
    }

    public static double MedianStep(double[] times)
    {
        if (times.Length < 2) return 0;
        var steps = new double[times.Length - 1];
        for (var i = 1; i < times.Length; i++) steps[i - 1] = times[i] - times[i - 1];
        Array.Sort(steps);
        return Math.Round(steps[steps.Length / 2], 6);
    }

    private static string Clean(string line) => line.TrimEnd('\r').Trim('﻿').Trim();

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
            else if (c == '"' && sb.Length == 0) quoted = true;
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

    /// <summary>A time column written as clock time ("12:11:26.512" or a date with time): seconds since the first row, or null when it is not one.</summary>
    private static double[]? ParseClockTimes(List<string[]> rows, int col)
    {
        var result = new double[rows.Count];
        DateTime? first = null;
        for (var r = 0; r < rows.Count; r++)
        {
            var cell = rows[r][col];
            if (cell.Length == 0) { result[r] = double.NaN; continue; }
            if (TimeSpan.TryParse(cell, CultureInfo.InvariantCulture, out var span)) { result[r] = span.TotalSeconds; continue; }
            if (!DateTime.TryParse(cell, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                && !DateTime.TryParse(cell, CultureInfo.GetCultureInfo("de-DE"), DateTimeStyles.None, out dt)) return null;
            first ??= dt;
            result[r] = (dt - first.Value).TotalSeconds;
        }

        return result;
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

    [GeneratedRegex(@"^(.*?)\s*\(([^()]*)\)\s*$")]
    private static partial Regex UnitRegex();

    [GeneratedRegex(@"^(time|zeit|t|timestamp|zeitstempel|time\s*\(.*\)|zeit\s*\(.*\)|sec(onds)?|sekunden)$", RegexOptions.IgnoreCase)]
    private static partial Regex TimeHeaderRegex();

    [GeneratedRegex(@"^MHD\s+([\d.]+)\s+(\S+)\s+(.+?)(\.mhd)?$", RegexOptions.IgnoreCase)]
    private static partial Regex MhdHeaderRegex();

    [GeneratedRegex(@"^-?\d+,\d+$")]
    private static partial Regex DecimalCommaRegex();

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2})[_ T](\d{2})[_:\-.](\d{2})[_:\-.](\d{2})")]
    private static partial Regex FileDateRegex();
}
