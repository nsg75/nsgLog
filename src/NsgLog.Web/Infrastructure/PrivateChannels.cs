using System.Text.RegularExpressions;
using NsgLog.Web.Data;

namespace NsgLog.Web.Infrastructure;

/// <summary>
/// What only the owner of a log sees (Access.SeesPrivateData): the channels that say where someone was (GPS position: latitude,
/// longitude) and the lines of the file that name the car (VIN) or its tune (map). Nobody else gets them: not in the list of channels, not
/// as values, not in a log merged from it.
/// </summary>
public static partial class PrivateChannels
{
    /// <summary>
    /// A channel only the owner gets: the position, or a column that names the tune. Loggers write that into the header of a last column, which
    /// is a channel in the logs imported before 0.3.1 and wherever the header is not recognised; a column of words can hold it, too ("Map").
    /// Numbers under such a name ("Map Slot") say nothing about the tune and stay.
    /// </summary>
    public static bool IsPrivate(LogChannel channel)
        => IsPrivate(channel.Name) || (channel.Kind == ChannelKind.Text && TuneKeyRegex().IsMatch(Words(channel.Name)));

    /// <summary>The same by the name alone.</summary>
    public static bool IsPrivate(string name) => PositionRegex().IsMatch(name.Trim()) || TuneColumnRegex().IsMatch(name.Trim());

    /// <summary>
    /// A line <c>#Key: Value</c> of the file that names the car (VIN, FIN, Fahrgestellnummer, chassis) or what it is tuned with (Map, Tune
    /// file, Reflash, and the columns of COBB and SimosTools that hold the name of the tune). Also with the name of the log before it, as
    /// merging writes a key that is there twice ("MHD 2.5: Map"). The numbers of the maker's software (CALID) are the same in many cars and stay.
    /// </summary>
    public static bool IsPrivateKey(string key) => VehicleKeyRegex().IsMatch(Words(key)) || TuneKeyRegex().IsMatch(Words(key));

    /// <summary>The key without the name of the log merging put in front, and its words apart: "CurrentMap", "map_name", "ECUMap", "VinNumber".</summary>
    private static string Words(string key)
    {
        var prefix = key.LastIndexOf(": ", StringComparison.Ordinal);
        return WordBorderRegex().Replace(prefix < 0 ? key : key[(prefix + 2)..], " ");
    }

    // The whole name is the position (with a unit after it at most): "Latitude", "GPS Lat", "Longitude (°)", "lon" – not "Lat Accel" or "Long. Accel".
    [GeneratedRegex(@"^((gps[ _-]?)?(latitude|longitude|longtitude|breitengrad|längengrad)|gps[ _-]?(lat|lon|lng|long)|lat|lon|lng|geo[ _-]?(breite|länge))\s*([\(\[].*[\)\]])?$", RegexOptions.IgnoreCase)]
    private static partial Regex PositionRegex();

    [GeneratedRegex(@"\b(vin|fin|fahrgestell\w*|chassis)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VehicleKeyRegex();

    // Whole words: "Map" and "mapName", not "Mapping" or "Chroma", and not the sensor for the manifold pressure ("MAP Sensor").
    [GeneratedRegex(@"(?<![a-z])(maps?(?![ -]?sens)|(map|rom|calibration|cal|flash|bin)[ -]?(name|file|datei|version)|tun(e|ing)[a-z]*|kennfeld[a-z]*|reflash|ap info|simos ?tools)(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex TuneKeyRegex();

    // The header of the last column of MHD ("MHD 5.24 <ECU> <map>.mhd"), COBB ("AP Info:[…][Reflash: <map>]") and SimosTools ("SimosTools R1.74 <map>").
    [GeneratedRegex(@"^(MHD\s+v?\d\S*\s|AP Info\b|Simos ?Tools\b)", RegexOptions.IgnoreCase)]
    private static partial Regex TuneColumnRegex();

    [GeneratedRegex(@"_|(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")]
    private static partial Regex WordBorderRegex();
}
