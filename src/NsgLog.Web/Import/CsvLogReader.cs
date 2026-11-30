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
    /// <summary>The moment of the first row in UTC, when the file says it (a time with zone, a Unix time).</summary>
    public DateTime? StartUtc { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed class LogFormatException(string message) : Exception(message);

/// <summary>
/// Reads a log in CSV form without knowing its columns. Worked out from the file:
/// <list type="bullet">
/// <item>the separator and the decimal mark;</item>
/// <item>the lines before the table: <c>#Key: Value</c>, <c>Key = Value</c>, <c>Key,Value</c>, several pairs in one row (MoTeC), a row of names over a row
/// of values (JB4), <c>[Section]</c> lines, free text;</item>
/// <item>the header row, with up to three rows under it before the values (units, sources: RaceChrono, VCDS, AiM, MoTeC, HP Tuners), units in
/// the header (<c>Name (Unit)</c>, <c>Name[Unit]</c>);</item>
/// <item>the time column (seconds, milliseconds, Unix time, clock time, ISO timestamps) and the kind of each column;</item>
/// <item>values one per row (<c>SECONDS;PID;VALUE;UNITS</c>, Car Scanner), turned into one column per value.</item>
/// </list>
/// Left out: row counters, columns without values, a column that only names the logger (MHD, COBB, SimosTools), text that is different in
/// every row (a second time column). A known logger (<see cref="KnownFormat"/>) only adds its name, missing units and the count of its time.
/// </summary>
public static partial class CsvLogReader
{
    public const int MaxRows = 2_000_000;

    public static ParsedLog Read(string text, string fileName)
    {
        var lines = text.Split('\n').Select(Clean).ToArray();
        if (lines.FirstOrDefault(l => l.Length > 0) is { } first && first.StartsWith("%DataLog%", StringComparison.OrdinalIgnoreCase))
        {
            throw new LogFormatException("Logs aus Haltech NSP werden noch nicht unterstützt: ihre Werte müssen je nach Kanaltyp umgerechnet werden.");
        }

        var warnings = new List<string>();

        // 1. Where the table starts. Everything before it is metadata or a comment.
        var table = FindTable(lines);
        if (table.Header < 0) throw new LogFormatException("In der Datei ist keine Tabelle mit Messwerten zu finden – ist das eine CSV-Datei?");
        var separator = table.Separator;
        var preamble = lines.Take(table.Header).Where(l => l.Length > 0).ToList();
        var metadata = ReadMetadata(preamble, separator);

        // 2. The header, and a row of units under it.
        var headers = Split(lines[table.Header], separator).Select(h => h.Trim()).ToList();
        var unitRow = table.Units >= 0 ? Split(lines[table.Units], separator).Select(CleanUnit).ToList() : null;

        // 3. The rows, as text.
        var rows = new List<string[]>();
        var shortRows = 0;
        for (var at = table.LastHeaderRow + 1; at < lines.Length; at++)
        {
            var line = lines[at];
            if (line.Length == 0 || line.StartsWith('#') || IsSection(line)) continue;
            var cells = Split(line, separator);
            // A marker line inside the data (MegaSquirt "MARK 001") and a repeated header are no rows of values.
            if (cells.Count == 1 && headers.Count > 2) continue;
            if (cells.Count >= headers.Count && cells.Take(headers.Count).Select(c => c.Trim()).SequenceEqual(headers)) continue;
            if (!Fits(cells, headers)) shortRows++;
            var row = new string[headers.Count];
            for (var i = 0; i < row.Length; i++) row[i] = i < cells.Count ? cells[i].Trim() : string.Empty;
            rows.Add(row);
            if (rows.Count > MaxRows) throw new LogFormatException($"Die Datei hat mehr als {MaxRows:N0} Zeilen.");
        }

        if (rows.Count == 0) throw new LogFormatException("Die Datei enthält keine Messwerte.");
        if (shortRows > 0) warnings.Add($"{shortRows} Zeilen hatten nicht so viele Werte wie die Kopfzeile Spalten; fehlende Werte sind leer.");

        // 4. The decimal mark: with ";" (or a tab) as separator a comma in the numbers is a decimal comma.
        var decimalComma = separator != ',' && rows.Take(50).SelectMany(r => r).Any(c => DecimalCommaRegex().IsMatch(c));

        var format = KnownFormat.Detect(metadata, headers, preamble, fileName);

        // Values one per row: one column per value.
        if (LongFormat(headers) is { } longFormat)
        {
            return ReadLongFormat(rows, headers, longFormat, decimalComma, metadata, warnings, fileName, format?.Source ?? "Car Scanner");
        }

        // 5. Each column: numbers or text.
        var columns = ReadColumns(rows, headers.Count, decimalComma);

        // 6. The time column: the one a known format names, else one named like a time, else the first column of rising numbers (not a counter).
        var timeCol = format?.TimeColumn is { } named ? headers.FindIndex(h => h.Equals(named, StringComparison.OrdinalIgnoreCase)) : -1;
        if (timeCol < 0) timeCol = headers.FindIndex(h => TimeHeaderRegex().IsMatch(SplitUnit(h).Name));
        if (timeCol < 0)
        {
            // Only the first column (the second after a counter or an empty marker column): a rising column further right is a distance or the like.
            var firstCol = columns.Length > 1 && (IsCounter(headers[0], columns[0].Numbers) || !columns[0].Filled) ? 1 : 0;
            if (!columns[firstCol].IsText && Rises(columns[firstCol].Numbers)) timeCol = firstCol;
        }

        double[] time;
        DateTime? startUtc = null;
        var timeIsRow = false;
        if (timeCol >= 0 && columns[timeCol].IsText)
        {
            var clock = ParseClockTimes(rows, timeCol);
            if (clock is null) timeIsRow = true;
            time = clock?.Seconds ?? [];
            startUtc = clock?.FirstUtc;
        }
        else if (timeCol >= 0)
        {
            // Full precision for the time: the cells again as double; milliseconds and tenths become seconds; a Unix time is a moment.
            time = new double[rows.Count];
            for (var r = 0; r < rows.Count; r++) time[r] = TryNumber(rows[r][timeCol], decimalComma, out var t) ? t : double.NaN;
            var unit = unitRow is not null && timeCol < unitRow.Count && unitRow[timeCol].Length > 0 ? unitRow[timeCol] : SplitUnit(headers[timeCol]).Unit;
            var firstTime = time.FirstOrDefault(t => !double.IsNaN(t));
            if (firstTime is > 1e12 and < 1e14) { Scale(time, 0.001); startUtc = DateTime.UnixEpoch.AddSeconds(firstTime / 1000); }
            else if (firstTime is > 1e9 and < 1e11 && (unit is null || unit.Contains("unix", StringComparison.OrdinalIgnoreCase) || unit is "s")) startUtc = DateTime.UnixEpoch.AddSeconds(firstTime);
            else if (format?.TimeFactor is { } factor) Scale(time, factor);
            else
            {
                var scale = TimeScale(headers[timeCol], unit, time);
                Scale(time, scale.Factor);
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

        // A first row whose time lies after the next one is a leftover of an earlier recording (Hondata): left out.
        var keep = Enumerable.Range(0, rows.Count).Where(r => !double.IsNaN(time[r])).ToList();
        for (var n = 0; n < 3 && keep.Count > 2 && time[keep[0]] > time[keep[1]] && time[keep[1]] <= time[keep[2]]; n++) keep.RemoveAt(0);
        if (keep.Count < rows.Count) warnings.Add($"{rows.Count - keep.Count} Zeilen ohne passenden Zeitwert wurden übersprungen.");
        if (keep.Count == 0) throw new LogFormatException("Keine Zeile hat einen Zeitwert.");

        var offset = time[keep[0]];
        var times = keep.Select(r => Math.Round(time[r] - offset, 6)).ToArray();
        if (startUtc is not null && keep[0] != 0) startUtc = startUtc.Value.AddSeconds(time[keep[0]] - time.First(t => !double.IsNaN(t)));

        // 7. The channels.
        var channels = new List<ParsedChannel>();
        var series = new List<float[]>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? source = format?.Source, map = null;
        var timeName = timeCol >= 0 ? SplitUnit(headers[timeCol]).Name : null;
        for (var col = 0; col < headers.Count; col++)
        {
            if (col == timeCol) continue;
            var column = columns[col];
            var header = headers[col];
            if (!column.Filled) continue;                                                      // no values at all
            if (format?.Skip.Contains(header) == true || IsCounter(header, column.Numbers)) continue;
            if (KnownFormat.PseudoColumn(header) is { } pseudo)                                // names the logger, its value is always 0
            {
                source = pseudo.Source;
                if (pseudo.Key == "Map") map = pseudo.Value;
                metadata.Add(new(pseudo.Key, pseudo.Value));
                continue;
            }

            var (name, unit) = SplitUnit(header.Length > 0 ? header : $"Spalte {col + 1}");
            if (timeName is not null && name.Equals(timeName, StringComparison.OrdinalIgnoreCase)) continue; // the time of each value (VCDS)
            if (column.IsText && column.Labels!.Count > 50 && column.Labels.Count > column.FilledCount * 0.9)
            {
                warnings.Add($"Die Spalte „{name}“ hat in fast jeder Zeile einen anderen Text (etwa eine zweite Uhrzeit) und wurde ausgelassen.");
                continue;
            }

            if (unit is null && unitRow is not null && col < unitRow.Count && unitRow[col].Length > 0) unit = unitRow[col];
            if (unit is null && format?.Units.TryGetValue(name, out var known) == true) unit = known;
            var unique = name;
            for (var n = 2; !names.Add(unique); n++) unique = $"{name} ({n})";

            var values = keep.Count == rows.Count ? column.Numbers : keep.Select(r => column.Numbers[r]).ToArray();
            channels.Add(new ParsedChannel(header, unique, unit, column.IsText, column.Labels));
            series.Add(Resampling.Densify(times, values, column.IsText));
        }

        if (channels.Count == 0) throw new LogFormatException("Die Datei enthält außer der Zeit keine Spalten mit Werten.");

        return new ParsedLog
        {
            Metadata = metadata,
            Channels = channels,
            Time = times,
            Values = [.. series],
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

    /// <summary>"Boost (Bar)" → ("Boost", "Bar"); "Accel. Pedal[%]" → ("Accel. Pedal", "%"); "IAT (*C)" → ("IAT", "°C"); "Gear (-)" → ("Gear", null).</summary>
    public static (string Name, string? Unit) SplitUnit(string header)
    {
        var m = UnitRegex().Match(header);
        if (!m.Success) return (CleanName(header), null);
        var unit = CleanUnit(m.Groups[2].Value);
        var name = CleanName(m.Groups[1].Value);
        return name.Length == 0 ? (CleanName(header), null) : (name, unit.Length == 0 ? null : unit);
    }

    public static double MedianStep(double[] times) => times.Length < 2 ? 0 : Math.Round(Resampling.MedianStep(times), 6);

    /// <summary>"2026-06-06_12_11_26_…" → 06.06.2026 12:11:26 (the logger's local time).</summary>
    public static DateTime? DateFromFileName(string fileName)
    {
        var name = Path.GetFileName(fileName);
        var m = FileDateRegex().Match(name);
        if (m.Success)
        {
            return DateTime.TryParseExact($"{m.Groups[1].Value} {m.Groups[2].Value}:{m.Groups[3].Value}:{m.Groups[4].Value}",
                "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;
        }

        // "romraiderlog_20260101_120000.csv", "log-20260101-120000.csv"
        var compact = CompactFileDateRegex().Match(name);
        return compact.Success && DateTime.TryParseExact(compact.Groups[1].Value + compact.Groups[2].Value, "yyyyMMddHHmmss",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && at.Year is > 1990 and < 2200 ? at : null;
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

    // ---- where the table starts ---------------------------------------------------------------------------------------------------------

    private sealed record Table(int Header, int Units, int LastHeaderRow, char Separator);

    /// <summary>
    /// The header row: a row of names followed, after up to three rows of units or sources, by rows of values of the same width. Of several
    /// such tables (RaceBox has a small one of run times above its data) the one with the most rows wins (counted up to 50), then the one with
    /// fewer rows between names and values, then the wider one.
    /// </summary>
    private static Table FindTable(string[] lines)
    {
        const int enough = 50;
        (Table Table, int Rows, int Info, int Width) best = (new Table(-1, -1, -1, ','), 0, 0, 0);
        for (var i = 0; i < lines.Length && i < 500; i++)
        {
            var line = lines[i];
            if (line.Length == 0 || line.StartsWith('#') || IsSection(line)) continue;
            var separator = DetectSeparator(line);
            var cells = Split(line, separator);
            if (cells.Count < 2 || !MostlyNames(cells)) continue;

            // Rows of units or sources under the names (not values), up to three; the first that looks like units is the units.
            int units = -1, info = 0, last = i;
            var next = NextLine(lines, i + 1);
            while (next >= 0 && info < 3)
            {
                var row = Split(lines[next], separator);
                if (!Fits(row, cells) || MostlyValues(row)) break;
                if (units < 0 && LooksLikeUnits(row)) units = next;
                info++;
                last = next;
                next = NextLine(lines, next + 1);
            }

            var rows = next < 0 ? 0 : ValueRows(lines, next, separator, cells, enough);
            // A row of units or sources under the header of the best table so far is part of that table, not a header of its own; a row of
            // names there (VCDS: the names under the row of groups) may take over.
            var insideBest = best.Rows > 0 && i <= best.Table.LastHeaderRow;
            var better = rows > best.Rows
                         || (rows == best.Rows && rows > 0 && !(insideBest && LooksLikeUnits(cells))
                             && (info < best.Info || (info == best.Info && cells.Count > best.Width)));
            if (better) best = (new Table(i, units, last, separator), rows, info, cells.Count);
            if (best.Rows >= enough && i > best.Table.Header + 4) break;
        }

        return best.Rows > 0 ? best.Table : new Table(-1, -1, -1, ',');
    }

    /// <summary>The next line with content from <paramref name="from"/> on (blank, "#" and "[Section]" lines skipped), or −1.</summary>
    private static int NextLine(string[] lines, int from)
    {
        for (var i = from; i < lines.Length; i++)
        {
            if (lines[i].Length > 0 && !lines[i].StartsWith('#') && !IsSection(lines[i])) return i;
        }

        return -1;
    }

    /// <summary>How many rows of values that fit the header follow from <paramref name="from"/> (blank, "#" and section lines skipped), up to <paramref name="max"/>.</summary>
    private static int ValueRows(string[] lines, int from, char separator, List<string> header, int max)
    {
        var count = 0;
        for (var i = from; i >= 0 && i < lines.Length && count < max; i = NextLine(lines, i + 1))
        {
            var row = Split(lines[i], separator);
            if (row.Count == 1 && header.Count > 2) continue; // a marker line
            if (!Fits(row, header) || !MostlyValues(row)) break;
            count++;
        }

        return count;
    }

    /// <summary>A row fits the header when it is as wide, or wider or narrower only by empty cells at the end (trailing separators).</summary>
    private static bool Fits(List<string> row, List<string> header)
    {
        if (row.Count == header.Count) return true;
        var (longer, shorter) = row.Count > header.Count ? (row, header) : (header, row);
        return longer.Count - shorter.Count <= 4 && longer.Skip(shorter.Count).All(c => c.Trim().Length == 0);
    }

    private static bool MostlyNames(List<string> cells)
    {
        var filled = cells.Where(c => c.Trim().Length > 0).ToList();
        return filled.Count >= 2 && filled.Count(c => !LooksLikeValue(c.Trim())) * 2 > filled.Count;
    }

    private static bool MostlyValues(List<string> cells)
    {
        var filled = cells.Where(c => c.Trim().Length > 0 && !IsPlaceholder(c.Trim())).ToList();
        return filled.Count > 0 && filled.Count(c => LooksLikeValue(c.Trim())) * 2 >= filled.Count;
    }

    /// <summary>A row of units: short cells such as "rpm", "°C", "[bar]", "(s)", "%", "unix time", or empty.</summary>
    private static bool LooksLikeUnits(List<string> cells)
        => cells.All(c => c.Trim().Length <= 12) && cells.Any(c => c.Trim().Length > 0);

    private static bool LooksLikeValue(string cell)
        => double.TryParse(cell.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out _) || ClockRegex().IsMatch(cell);

    private static bool IsSection(string line) => line.Length > 2 && line[0] == '[' && line[^1] == ']' && !line.Contains(',') && !line.Contains(';');

    // ---- metadata -----------------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The lines before the table: a row of names over a row of values (JB4) is zipped into pairs; "Key: Value" and "Key = Value" (also after
    /// "#") when the sign comes before the separator; else the row split at the separator, each run of filled cells a pair ("Sample Rate","10","Hz"
    /// → Sample Rate = 10 Hz; MoTeC writes two pairs in a row); a short line of free text is kept as "Info".
    /// </summary>
    private static List<KeyValuePair<string, string>> ReadMetadata(List<string> lines, char separator)
    {
        var metadata = new List<KeyValuePair<string, string>>();
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (IsSection(line)) continue;
            var cells = Split(line, separator).Select(c => c.Trim()).ToList();
            // A dense row of names (no empty cell between them, no number) over a row with numbers: name/value pairs (JB4).
            var named = cells.TakeWhile(c => c.Length > 0).ToList();
            if (i + 1 < lines.Count && !line.StartsWith('#') && named.Count >= 3 && cells.Skip(named.Count).All(c => c.Length == 0)
                && !named.Any(LooksLikeValue))
            {
                var values = Split(lines[i + 1], separator).Select(c => c.Trim()).ToList();
                if (values.Count >= named.Count / 2 && values.Any(v => v.Length > 0 && LooksLikeValue(v)))
                {
                    for (var c = 0; c < cells.Count && c < values.Count; c++) Add(metadata, cells[c], values[c]);
                    i++;
                    continue;
                }
            }

            var body = line.TrimStart('#').Trim();
            var sign = body.IndexOfAny([':', '=']);
            var split = body.IndexOf(separator);
            if (sign > 0 && sign <= 40 && (split < 0 || sign < split))
            {
                Add(metadata, body[..sign], body[(sign + 1)..]);
            }
            else if (split > 0)
            {
                var run = new List<string>();
                foreach (var cell in cells.Append(string.Empty))
                {
                    if (cell.Length > 0) { run.Add(cell); continue; }
                    if (run.Count >= 2) Add(metadata, run[0], string.Join(" ", run.Skip(1)));
                    run.Clear();
                }
            }
            else if (body.Length is > 0 and <= 160)
            {
                Add(metadata, "Info", body);
            }
        }

        return metadata;
    }

    private static void Add(List<KeyValuePair<string, string>> metadata, string key, string value)
    {
        key = key.Trim().Trim('"');
        value = value.Trim().Trim('"');
        if (key.Length == 0 || value.Length == 0 || key.Equals("Encoding", StringComparison.OrdinalIgnoreCase)) return;
        var unique = key;
        for (var n = 2; metadata.Any(kv => kv.Key == unique); n++) unique = $"{key} ({n})";
        metadata.Add(new(unique, value));
    }

    // ---- columns ------------------------------------------------------------------------------------------------------------------------

    private sealed record Column(float[] Numbers, bool IsText, List<string>? Labels, bool Filled, int FilledCount);

    private static Column[] ReadColumns(List<string[]> rows, int count, bool decimalComma)
    {
        var columns = new Column[count];
        for (var col = 0; col < count; col++)
        {
            var values = new float[rows.Count];
            int numeric = 0, filled = 0;
            for (var r = 0; r < rows.Count; r++)
            {
                var cell = rows[r][col];
                if (cell.Length == 0 || IsPlaceholder(cell)) { values[r] = float.NaN; continue; }
                filled++;
                if (TryNumber(cell, decimalComma, out var v)) { values[r] = (float)v; numeric++; }
                else values[r] = float.NaN;
            }

            if (filled == 0 || numeric >= filled * 0.9)
            {
                columns[col] = new Column(values, false, null, filled > 0, filled);
                continue;
            }

            // Text: each distinct value gets a number (its position), drawn as steps.
            var lookup = new Dictionary<string, int>(StringComparer.Ordinal);
            var list = new List<string>();
            for (var r = 0; r < rows.Count; r++)
            {
                var cell = rows[r][col];
                if (cell.Length == 0 || IsPlaceholder(cell)) { values[r] = float.NaN; continue; }
                if (!lookup.TryGetValue(cell, out var index)) { index = list.Count; lookup[cell] = index; list.Add(cell); }
                values[r] = index;
            }

            columns[col] = new Column(values, true, list, true, filled);
        }

        return columns;
    }

    /// <summary>"-", "N/A", "NaN" and the like: no value (Torque writes "-" until a value answers).</summary>
    private static bool IsPlaceholder(string cell) => cell is "-" or "--" or "—" or "N/A" or "n/a" or "NA" or "NaN" or "nan" or "null" or "NULL";

    /// <summary>A row counter (Record, Frame, Sample, LogID …): named so, whole numbers rising by one.</summary>
    private static bool IsCounter(string header, float[] values)
    {
        if (!CounterRegex().IsMatch(header.Trim())) return false;
        var seen = values.Where(v => !float.IsNaN(v)).Take(200).ToArray();
        return seen.Length > 1 && seen.Zip(seen.Skip(1)).All(p => p.Second - p.First == 1);
    }

    // ---- values one per row (Car Scanner) ------------------------------------------------------------------------------------------------

    private sealed record Long(int Time, int Name, int Value, int Unit);

    /// <summary>A file with a column of names and a column of values (and a time): one value per row.</summary>
    private static Long? LongFormat(List<string> headers)
    {
        int Find(params string[] names) => headers.FindIndex(h => names.Contains(h.Trim(), StringComparer.OrdinalIgnoreCase));
        var name = Find("PID", "Parameter", "Sensor", "Name");
        var value = Find("VALUE", "Wert");
        var time = Find("SECONDS", "TIME", "Zeit", "Timestamp");
        return name >= 0 && value >= 0 && time >= 0 ? new Long(time, name, value, Find("UNITS", "UNIT", "Einheit")) : null;
    }

    private static ParsedLog ReadLongFormat(List<string[]> rows, List<string> headers, Long spec, bool decimalComma,
        List<KeyValuePair<string, string>> metadata, List<string> warnings, string fileName, string source)
    {
        // Per value name its own times and values; the other numeric columns (a position) once per time.
        var byName = new Dictionary<string, (List<double> X, List<float> V, string? Unit)>(StringComparer.Ordinal);
        var order = new List<string>();
        var extraOrder = new List<string>(); // the other columns (a position) after the measured values
        var extra = Enumerable.Range(0, headers.Count).Where(c => c != spec.Time && c != spec.Name && c != spec.Value && c != spec.Unit && headers[c].Length > 0).ToList();
        foreach (var row in rows)
        {
            if (!TryNumber(row[spec.Time], decimalComma, out var t)) continue;
            var name = row[spec.Name];
            if (name.Length == 0) continue;
            if (!byName.TryGetValue(name, out var entry))
            {
                entry = ([], [], spec.Unit >= 0 && row[spec.Unit].Length > 0 ? CleanUnit(row[spec.Unit]) : null);
                byName[name] = entry;
                order.Add(name);
            }

            entry.X.Add(t);
            entry.V.Add(TryNumber(row[spec.Value], decimalComma, out var v) ? (float)v : float.NaN);
            foreach (var c in extra)
            {
                var key = headers[c].Trim();
                if (!byName.TryGetValue(key, out var e))
                {
                    e = ([], [], null);
                    byName[key] = e;
                    extraOrder.Add(key);
                }

                if (e.X.Count > 0 && e.X[^1] == t) continue;
                e.X.Add(t);
                e.V.Add(TryNumber(row[c], decimalComma, out var w) ? (float)w : float.NaN);
            }
        }

        var grid = byName.Values.SelectMany(e => e.X).Distinct().Order().ToArray();
        if (grid.Length == 0) throw new LogFormatException("Die Datei enthält keine Messwerte mit Zeit.");
        var channels = new List<ParsedChannel>();
        var series = new List<float[]>();
        foreach (var name in order.Concat(extraOrder))
        {
            var (x, v, unit) = byName[name];
            if (v.All(float.IsNaN)) continue;
            var sorted = x.Select((t, i) => (t, v: v[i])).OrderBy(p => p.t).ToList();
            var xs = sorted.Select(p => p.t).ToArray();
            var gap = Math.Max(Resampling.MedianStep(xs) * 5, 1e-9);
            channels.Add(new ParsedChannel(name, CleanName(name), unit, false, null));
            series.Add(Resampling.Resample(xs, sorted.Select(p => p.v).ToArray(), grid, gap, false));
        }

        var offset = grid[0];
        var times = grid.Select(t => Math.Round(t - offset, 6)).ToArray();
        return new ParsedLog
        {
            Metadata = metadata,
            Channels = channels,
            Time = times,
            Values = [.. series],
            TimeOffset = offset,
            SampleInterval = MedianStep(times),
            Source = source,
            RecordedAt = DateFromFileName(fileName),
            Warnings = warnings,
        };
    }

    // ---- values and time ----------------------------------------------------------------------------------------------------------------

    private static string Clean(string line) => line.TrimEnd('\r').Trim('﻿').Trim();

    /// <summary>"Engine_Speed_" → "Engine_Speed", double spaces made single.</summary>
    private static string CleanName(string name) => SpacesRegex().Replace(name, " ").Trim().Trim('_', '"').Trim();

    /// <summary>"[rpm]" → "rpm", "(*C)" → "°C", ".C" → "°C", "-", "()", "0-n" → "".</summary>
    private static string CleanUnit(string unit)
    {
        var u = unit.Trim().Trim('"').Trim().Trim('[', ']', '(', ')').Trim().Replace('*', '°');
        if (u is ".C" or ".F") u = "°" + u[1];
        return u is "-" or "--" or "0-n" ? string.Empty : u;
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

    private static void Scale(double[] values, double factor)
    {
        if (factor == 1) return;
        for (var i = 0; i < values.Length; i++) values[i] *= factor;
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
    /// The factor that turns the time column into seconds: milliseconds (named so: "Time (ms)", "Time (msec)", "time_ms") or, without a
    /// name, whole numbers more than ten apart (no logger writes one row every ten seconds); microseconds when named so.
    /// </summary>
    private static (double Factor, bool Guessed) TimeScale(string header, string? unit, double[] time)
    {
        var u = (unit ?? string.Empty).ToLowerInvariant();
        var h = header.ToLowerInvariant();
        if (u is "ms" or "msec" or "millis" || MillisHeaderRegex().IsMatch(h)) return (0.001, false);
        if (u is "us" or "µs" || h.Contains("micros", StringComparison.Ordinal)) return (0.000001, false);
        if (u is "s" or "sec" or "sek" or "sec.ms") return (1, false);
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

    [GeneratedRegex(@"^(.*?)\s*[\(\[]([^()\[\]]*)[\)\]]\s*$")]
    private static partial Regex UnitRegex();

    [GeneratedRegex(@"^(time|zeit|t|timestamp|zeitstempel|time[ _]?stamp|sec(onds)?|sekunden|time[ _]?s|time[ _]?ms|elapsed( time)?|log ?time|device ?time|offset|log ?entry ?seconds|duration|stamp|marke)$", RegexOptions.IgnoreCase)]
    private static partial Regex TimeHeaderRegex();

    [GeneratedRegex(@"^(record|frame|sample|samples|log ?id|index|idx|nr|no|#|line|zeile)$", RegexOptions.IgnoreCase)]
    private static partial Regex CounterRegex();

    [GeneratedRegex(@"(^|[ _\(\[])(ms|msec|millis(econds)?)([ _\)\]]|$)|time_?ms", RegexOptions.IgnoreCase)]
    private static partial Regex MillisHeaderRegex();

    [GeneratedRegex(@"^-?\d+,\d+$")]
    private static partial Regex DecimalCommaRegex();

    [GeneratedRegex(@"^\d{1,4}([:\-/.T ]\d{1,2}){1,6}([.,]\d+)?(Z|[+\-]\d{2}:?\d{2})?$")]
    private static partial Regex ClockRegex();

    [GeneratedRegex(@"(Z|[+\-]\d{2}:?\d{2})$")]
    private static partial Regex ZoneRegex();

    [GeneratedRegex(@"^(?:(\d{1,2}):)?(\d{1,2}):(\d{2}(?:[.,]\d+)?)$")]
    private static partial Regex ClockOnlyRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex SpacesRegex();

    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2})[_ T](\d{2})[_:\-.](\d{2})[_:\-.](\d{2})")]
    private static partial Regex FileDateRegex();

    [GeneratedRegex(@"(?<!\d)(\d{8})[_\-T](\d{6})(?!\d)")]
    private static partial Regex CompactFileDateRegex();
}
