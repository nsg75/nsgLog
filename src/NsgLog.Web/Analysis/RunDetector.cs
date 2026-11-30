using System.Text.RegularExpressions;

namespace NsgLog.Web.Analysis;

/// <summary>A range of a log in seconds.</summary>
public sealed record TimeRange(double Start, double End)
{
    public double Length => End - Start;
}

/// <summary>
/// Finds the runs of a log: where the pedal (or throttle) is at or above a threshold. Short dips while shifting are bridged,
/// very short bursts are left out. The channel is guessed by its name; the caller may name it.
/// </summary>
public static partial class RunDetector
{
    public const double DefaultThreshold = 95;
    public const double DefaultBridge = 1.5;
    public const double DefaultMinimum = 1.0;

    /// <summary>The index of the channel that is most likely the pedal, else the throttle; null when no name fits.</summary>
    public static int? GuessPedalChannel(IReadOnlyList<string> names)
    {
        for (var i = 0; i < names.Count; i++) if (PedalRegex().IsMatch(names[i])) return i;
        for (var i = 0; i < names.Count; i++) if (ThrottleRegex().IsMatch(names[i])) return i;
        return null;
    }

    public static IReadOnlyList<TimeRange> Detect(double[] time, float[] pedal, double threshold = DefaultThreshold,
        double bridge = DefaultBridge, double minimum = DefaultMinimum)
    {
        var raw = new List<TimeRange>();
        double? start = null;
        var last = 0.0;
        for (var i = 0; i < time.Length; i++)
        {
            var on = !float.IsNaN(pedal[i]) && pedal[i] >= threshold;
            if (on && start is null) start = time[i];
            if (!on && start is not null) { raw.Add(new TimeRange(start.Value, last)); start = null; }
            if (on) last = time[i];
        }

        if (start is not null) raw.Add(new TimeRange(start.Value, last));

        var merged = new List<TimeRange>();
        foreach (var r in raw)
        {
            if (merged.Count > 0 && r.Start - merged[^1].End <= bridge) merged[^1] = merged[^1] with { End = r.End };
            else merged.Add(r);
        }

        return merged.Where(r => r.Length >= minimum).ToList();
    }

    [GeneratedRegex(@"(accel.*ped|ped(al)?\b|fahrpedal|gaspedal|app\b)", RegexOptions.IgnoreCase)]
    private static partial Regex PedalRegex();

    [GeneratedRegex(@"(throttle|drossel|tps\b)", RegexOptions.IgnoreCase)]
    private static partial Regex ThrottleRegex();
}
