using System.Globalization;
using System.Text.RegularExpressions;

namespace NsgLog.Web.Import;

/// <summary>
/// Reads the VBO format of Racelogic VBOX, which RaceBox, Dragy, RaceChrono and other GPS loggers export: a line "File created on …",
/// sections in brackets (<c>[header]</c> the channels by long name, <c>[channel units]</c> when given, <c>[comments]</c>,
/// <c>[column names]</c>, <c>[data]</c>), the values separated by spaces. The time is the UTC time of day <c>hhmmss.ss</c>; latitude and
/// longitude are in minutes, and a longitude east of Greenwich is negative (VBOX counts west as positive). Names and units of the usual
/// channels are made readable ("velocity kmh" → Speed in km/h); a channel it does not know keeps its name.
/// </summary>
public static partial class VboReader
{
    /// <summary>Whether a text is a VBO file: it starts with "File created" or has the sections [column names] and [data].</summary>
    public static bool Recognises(string text)
    {
        var head = text.Length > 4096 ? text[..4096] : text;
        return head.TrimStart('﻿', ' ', '\r', '\n').StartsWith("File created", StringComparison.OrdinalIgnoreCase)
               || (head.Contains("[column names]", StringComparison.OrdinalIgnoreCase) && text.Contains("[data]", StringComparison.OrdinalIgnoreCase));
    }

    public static ParsedLog Read(string text, string fileName)
    {
        var sections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var current = string.Empty;
        string? created = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r').Trim('﻿').Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('[') && line.EndsWith(']')) { current = line[1..^1].Trim(); sections.TryAdd(current, []); continue; }
            if (current.Length == 0) { if (line.StartsWith("File created", StringComparison.OrdinalIgnoreCase)) created = line; continue; }
            sections[current].Add(line);
        }

        var columns = sections.GetValueOrDefault("column names") is [var names, ..] ? Fields(names) : [];
        var rows = sections.GetValueOrDefault("data") ?? [];
        if (columns.Count < 2 || rows.Count == 0) throw new LogFormatException("Die VBO-Datei hat keine Spaltennamen oder keine Daten.");

        // The long names of [header] (one per line, as many as columns) say more: "velocity kmh" carries the unit.
        var longNames = sections.GetValueOrDefault("header") ?? [];
        if (longNames.Count != columns.Count) longNames = columns;
        var units = sections.GetValueOrDefault("channel units") is { } u && u.Count == columns.Count ? u : null;

        var metadata = new List<KeyValuePair<string, string>>();
        if (created is not null) metadata.Add(new("File created", created["File created".Length..].Trim().TrimStart(':').Replace("on ", "").Trim()));
        string? generator = null;
        foreach (var comment in sections.GetValueOrDefault("comments") ?? [])
        {
            var colon = comment.IndexOf(':');
            if (colon > 0) metadata.Add(new(comment[..colon].Trim(), comment[(colon + 1)..].Trim()));
            else if (GeneratedRegex().Match(comment) is { Success: true } g) generator = g.Groups[1].Value.Trim();
            else metadata.Add(new("Kommentar", comment));
        }

        // The values.
        var timeCol = columns.FindIndex(c => c.Equals("time", StringComparison.OrdinalIgnoreCase));
        if (timeCol < 0) throw new LogFormatException("Die VBO-Datei hat keine Spalte „time“.");
        var times = new List<double>(rows.Count);
        var values = columns.Select(_ => new List<float>(rows.Count)).ToArray();
        double days = 0, last = double.NegativeInfinity;
        var shortRows = 0;
        foreach (var row in rows)
        {
            var cells = Fields(row);
            if (cells.Count < columns.Count) { shortRows++; continue; }
            if (!TimeOfDay(cells[timeCol], out var seconds)) { shortRows++; continue; }
            if (seconds + days < last - 43200) days += 86400; // past midnight
            last = seconds + days;
            times.Add(last);
            for (var c = 0; c < columns.Count; c++)
            {
                if (c == timeCol) continue;
                values[c].Add(double.TryParse(cells[c], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (float)v : float.NaN);
            }
        }

        if (times.Count == 0) throw new LogFormatException("Die VBO-Datei enthält keine lesbaren Datenzeilen.");

        var offset = times[0];
        var relative = times.Select(t => Math.Round(t - offset, 6)).ToArray();
        var channels = new List<ParsedChannel>();
        var series = new List<float[]>();
        for (var c = 0; c < columns.Count; c++)
        {
            if (c == timeCol) continue;
            var (name, unit, convert) = Describe(columns[c], longNames[c], units?[c]);
            var data = values[c].ToArray();
            if (convert is not null) for (var i = 0; i < data.Length; i++) data[i] = convert(data[i]);
            channels.Add(new ParsedChannel(longNames[c], name, unit, false, null));
            series.Add(data);
        }

        var warnings = new List<string>();
        if (shortRows > 0) warnings.Add($"{shortRows} Datenzeilen waren unvollständig und wurden übersprungen.");
        var startUtc = StartUtc(created, metadata, offset);
        return new ParsedLog
        {
            Metadata = metadata,
            Channels = channels,
            Time = relative,
            Values = [.. series],
            TimeOffset = offset,
            SampleInterval = CsvLogReader.MedianStep(relative),
            Source = generator is null ? "VBO" : generator.Split(' ')[0],
            StartUtc = startUtc,
            RecordedAt = CsvLogReader.DateFromFileName(fileName) ?? (startUtc is { } utc ? CsvLogReader.ToLocal(utc) : null),
            Warnings = warnings,
        };
    }

    /// <summary>The readable name and unit of a VBO channel, and how to convert its values (positions from minutes to degrees).</summary>
    private static (string Name, string? Unit, Func<float, float>? Convert) Describe(string column, string longName, string? unit)
    {
        var key = column.ToLowerInvariant();
        var given = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
        switch (key)
        {
            case "sats" or "satellites": return ("Satellites", null, null);
            case "lat" or "latitude": return ("Latitude", "°", v => v / 60f);
            case "long" or "lng" or "longitude": return ("Longitude", "°", v => -v / 60f);
            case "heading": return ("Heading", "°", null);
            case "height" or "altitude": return ("Height", given ?? "m", null);
            case "vert-vel" or "vertical velocity": return ("Vertical velocity", given ?? "km/h", null);
            case "velocity" or "speed":
            {
                var l = longName.ToLowerInvariant();
                return ("Speed", given ?? (l.Contains("mph") ? "mph" : l.Contains("knot") ? "kn" : "km/h"), null);
            }
        }

        if (key.EndsWith("acc", StringComparison.Ordinal) || key.Contains("accel", StringComparison.Ordinal)) return (column, given ?? "g", null);
        if (key.Contains("gyro", StringComparison.Ordinal) || key.Contains("rotation", StringComparison.Ordinal)) return (column, given ?? "°/s", null);
        return (column, given, null);
    }

    /// <summary>"101115.52" → 10:11:15.52 as seconds of the day.</summary>
    private static bool TimeOfDay(string cell, out double seconds)
    {
        seconds = 0;
        if (!double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var hhmmss) || hhmmss < 0) return false;
        var h = Math.Floor(hhmmss / 10000);
        var m = Math.Floor((hhmmss - h * 10000) / 100);
        var s = hhmmss - h * 10000 - m * 100;
        if (h >= 24 || m >= 60 || s >= 60) return false;
        seconds = h * 3600 + m * 60 + s;
        return true;
    }

    /// <summary>The UTC moment of the first row: the date of "File created on dd/mm/yyyy" (or of "UTC Date Started") with its time of day.</summary>
    private static DateTime? StartUtc(string? created, List<KeyValuePair<string, string>> metadata, double firstSecondOfDay)
    {
        var source = metadata.FirstOrDefault(kv => kv.Key.Contains("UTC Date", StringComparison.OrdinalIgnoreCase)).Value ?? created;
        if (source is null || DateRegex().Match(source) is not { Success: true } m) return null;
        int a = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), b = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        var year = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        // Racelogic writes day/month; a first number above 12 can only be the day, a second one above 12 only the day as well.
        var (day, month) = b > 12 ? (b, a) : (a, b);
        if (month is < 1 or > 12 || day is < 1 or > 31) return null;
        try
        {
            return new DateTime(year, month, day, 0, 0, 0, DateTimeKind.Utc).AddSeconds(firstSecondOfDay);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static List<string> Fields(string line) => line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).ToList();

    [GeneratedRegex(@"^Generated by\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex GeneratedRegex();

    [GeneratedRegex(@"(\d{1,2})[/.\-](\d{1,2})[/.\-](\d{4})")]
    private static partial Regex DateRegex();
}

/// <summary>Picks the reader of a log file by what it is: VBO, else CSV.</summary>
public static class LogFileReader
{
    public static ParsedLog Read(string text, string fileName)
        => VboReader.Recognises(text) ? VboReader.Read(text, fileName) : CsvLogReader.Read(text, fileName);
}
