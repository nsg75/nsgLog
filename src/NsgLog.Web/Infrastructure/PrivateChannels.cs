using System.Text.RegularExpressions;

namespace NsgLog.Web.Infrastructure;

/// <summary>
/// What only the owner of a log sees (Access.SeesPrivateData): the channels that say where someone was (GPS position: latitude,
/// longitude) and the lines of the file that name the car (VIN). Nobody else gets them: not in the list of channels, not as values,
/// not in a log merged from it.
/// </summary>
public static partial class PrivateChannels
{
    public static bool IsPrivate(string name) => PositionRegex().IsMatch(name.Trim());

    /// <summary>A line <c>#Key: Value</c> of the file that names the car: VIN, FIN, Fahrgestellnummer, chassis.</summary>
    public static bool IsPrivateKey(string key) => VehicleKeyRegex().IsMatch(key);

    // The whole name is the position (with a unit after it at most): "Latitude", "GPS Lat", "Longitude (°)", "lon" – not "Lat Accel" or "Long. Accel".
    [GeneratedRegex(@"^((gps[ _-]?)?(latitude|longitude|longtitude|breitengrad|längengrad)|gps[ _-]?(lat|lon|lng|long)|lat|lon|lng|geo[ _-]?(breite|länge))\s*([\(\[].*[\)\]])?$", RegexOptions.IgnoreCase)]
    private static partial Regex PositionRegex();

    [GeneratedRegex(@"\b(vin|fin|fahrgestell\w*|chassis)\b", RegexOptions.IgnoreCase)]
    private static partial Regex VehicleKeyRegex();
}
