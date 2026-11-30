using System.Text.RegularExpressions;

namespace NsgLog.Web.Import;

/// <summary>
/// What a known logger adds to a file that the generic reader reads anyway: its name, the units of columns whose header names none,
/// columns to leave out, and how its time column counts (JB4: tenths of a second). Recognised by the lines above the table, the header or
/// the file name; nothing here is needed to read a file.
/// </summary>
public sealed partial record KnownFormat(string Source)
{
    public IReadOnlyDictionary<string, string> Units { get; init; } = new Dictionary<string, string>();
    public IReadOnlySet<string> Skip { get; init; } = new HashSet<string>();
    /// <summary>The time column counts in these seconds (0.1: tenths); null = worked out by the reader.</summary>
    public double? TimeFactor { get; init; }
    /// <summary>The name of the time column, when it is not one the reader would take by itself (VCDS: "STAMP").</summary>
    public string? TimeColumn { get; init; }

    private static readonly StringComparer Ignore = StringComparer.OrdinalIgnoreCase;

    public static KnownFormat? Detect(IReadOnlyList<KeyValuePair<string, string>> metadata, IReadOnlyList<string> headers, IReadOnlyList<string> preamble, string fileName)
    {
        string? Meta(string key) => metadata.FirstOrDefault(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;
        bool Has(string header) => headers.Contains(header, Ignore);
        bool Above(string text) => preamble.Any(l => l.Contains(text, StringComparison.OrdinalIgnoreCase));

        // RaceBox: "Format,RaceBox CSV" above the table, or its typical columns.
        if (Meta("Format")?.StartsWith("RaceBox", StringComparison.OrdinalIgnoreCase) == true || (Has("GForceX") && Has("Record")))
        {
            return new KnownFormat("RaceBox")
            {
                Units = new Dictionary<string, string>(Ignore)
                {
                    ["Speed"] = "km/h", ["Altitude"] = "m", ["Latitude"] = "°", ["Longitude"] = "°",
                    ["GForceX"] = "g", ["GForceY"] = "g", ["GForceZ"] = "g", ["GyroX"] = "°/s", ["GyroY"] = "°/s", ["GyroZ"] = "°/s", ["LeanAngle"] = "°",
                },
            };
        }

        // JB4 (Burger Motorsports): settings rows (Firmware, …) above "timestamp,rpm,ecu_psi,…"; the time counts tenths of a second.
        if (Has("timestamp") && (Has("ecu_psi") || Meta("Firmware") is not null && Has("rpm")))
        {
            return new KnownFormat("JB4")
            {
                TimeFactor = 0.1,
                Units = new Dictionary<string, string>(Ignore)
                {
                    // Only the units that are certain; the temperatures depend on the settings of the JB4.
                    ["rpm"] = "rpm", ["ecu_psi"] = "psi", ["boost"] = "psi", ["target"] = "psi", ["pedal"] = "%", ["throttle"] = "%", ["wgdc"] = "%",
                },
            };
        }

        // VCDS (Ross-Tech): every measured value has its own time column ("STAMP", German "MARKE"); the first one is the time of the row.
        var stamp = headers.FirstOrDefault(h => h.Equals("STAMP", StringComparison.OrdinalIgnoreCase) || h.Equals("MARKE", StringComparison.OrdinalIgnoreCase));
        if (stamp is not null && headers.Count(h => h.Equals(stamp, StringComparison.OrdinalIgnoreCase)) > 1)
        {
            return new KnownFormat("VCDS") { TimeColumn = stamp };
        }

        if (Above("RaceChrono")) return new KnownFormat("RaceChrono");
        if (Meta("Format")?.Contains("AiM", StringComparison.OrdinalIgnoreCase) == true) return new KnownFormat("AiM");
        if (Meta("Format")?.Contains("MoTeC", StringComparison.OrdinalIgnoreCase) == true) return new KnownFormat("MoTeC");
        if (Above("ME7-Logger") || Above("ME7Logger")) return new KnownFormat("ME7Logger");
        if (Above("MS3 Format") || Above("MS2 Format") || Above("MSnS")) return new KnownFormat("MegaSquirt");
        if (Meta("StartTime") is not null && headers.Any(h => h.StartsWith("Time", StringComparison.OrdinalIgnoreCase))) return new KnownFormat("OBDLink");
        if (Has("Device Time") && Has("GPS Time")) return new KnownFormat("Torque");
        if (Has("LogEntrySeconds")) return new KnownFormat("EvoScan");
        if (headers.Any(h => h.StartsWith("(BM3)", StringComparison.OrdinalIgnoreCase))) return new KnownFormat("bootmod3");
        if (Path.GetFileName(fileName).StartsWith("romraiderlog", StringComparison.OrdinalIgnoreCase)) return new KnownFormat("RomRaider");
        if (Above("PC Datalog")) return new KnownFormat("Link");
        return null;
    }

    /// <summary>
    /// A column that is no measurement but names the logger (its value is always 0): MHD's tune file, COBB's "AP Info:[…]", SimosTools'
    /// "SimosTools [R1.74:…]". Answers the logger and what to keep as metadata, or null.
    /// </summary>
    public static (string Source, string Key, string Value)? PseudoColumn(string header)
    {
        var mhd = MhdRegex().Match(header);
        if (mhd.Success) return ($"MHD {mhd.Groups[1].Value}", "Map", mhd.Groups[3].Value);
        if (header.StartsWith("AP Info:", StringComparison.OrdinalIgnoreCase)) return ("COBB Accessport", "AP Info", header["AP Info:".Length..].Trim());
        var simos = SimosRegex().Match(header);
        if (simos.Success) return ("SimosTools", "SimosTools", simos.Groups[1].Value);
        return null;
    }

    [GeneratedRegex(@"^MHD\s+([\d.]+)\s+(\S+)\s+(.+?)(\.(mhd|bin))?$", RegexOptions.IgnoreCase)]
    private static partial Regex MhdRegex();

    [GeneratedRegex(@"^SimosTools\s*\[(.*)\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SimosRegex();
}
