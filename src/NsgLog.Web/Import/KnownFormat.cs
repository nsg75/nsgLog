namespace NsgLog.Web.Import;

/// <summary>
/// What a known logger adds to a file that the generic reader reads anyway: its name, the units of columns whose header names none,
/// and a plain row counter to leave out. Recognised by its metadata or its header; nothing here is needed to read a file.
/// </summary>
public sealed record KnownFormat(string Source, IReadOnlyDictionary<string, string> Units, IReadOnlySet<string> Skip)
{
    private static readonly KnownFormat RaceBox = new(
        "RaceBox",
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Speed"] = "km/h",
            ["Altitude"] = "m",
            ["Latitude"] = "°",
            ["Longitude"] = "°",
            ["GForceX"] = "g",
            ["GForceY"] = "g",
            ["GForceZ"] = "g",
            ["GyroX"] = "°/s",
            ["GyroY"] = "°/s",
            ["GyroZ"] = "°/s",
        },
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Record" });

    public static KnownFormat? Detect(IReadOnlyList<KeyValuePair<string, string>> metadata, IReadOnlyList<string> headers)
    {
        string? Meta(string key) => metadata.FirstOrDefault(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;

        // RaceBox (Mini, Micro): "Format,RaceBox CSV" above the table, or its typical columns.
        if (Meta("Format")?.StartsWith("RaceBox", StringComparison.OrdinalIgnoreCase) == true
            || (headers.Contains("GForceX", StringComparer.OrdinalIgnoreCase) && headers.Contains("Record", StringComparer.OrdinalIgnoreCase)))
        {
            return RaceBox;
        }

        return null;
    }
}
