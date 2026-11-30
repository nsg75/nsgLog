using System.Text.RegularExpressions;

namespace NsgLog.Web.Infrastructure;

/// <summary>
/// Channels that say where someone was: the GPS position (latitude, longitude). A visitor of a public log or comparison does not get
/// them, neither in the list of channels nor as values; a signed-in person sees everything.
/// </summary>
public static partial class PrivateChannels
{
    public static bool IsPrivate(string name) => PositionRegex().IsMatch(name.Trim());

    // The whole name is the position (with a unit after it at most): "Latitude", "GPS Lat", "Longitude (°)", "lon" – not "Lat Accel" or "Long. Accel".
    [GeneratedRegex(@"^((gps[ _-]?)?(latitude|longitude|longtitude|breitengrad|längengrad)|gps[ _-]?(lat|lon|lng|long)|lat|lon|lng|geo[ _-]?(breite|länge))\s*([\(\[].*[\)\]])?$", RegexOptions.IgnoreCase)]
    private static partial Regex PositionRegex();
}
