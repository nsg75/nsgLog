using System.Text.RegularExpressions;

namespace NsgLog.Web.Analysis;

/// <summary>The time shift found between two logs: <c>time of B + Lag = time of A</c>, how well the signals agree there and how clear it is.</summary>
public sealed record AlignResult(double Lag, double Score, double Margin, string SignalA, string SignalB)
{
    /// <summary>A good match: the signals agree well at the lag. (A drag session has several runs alike, so only near the clock is a match also the right one.)</summary>
    public bool Sure => Score >= 0.5;
}

/// <summary>
/// Finds the time shift between two logs of the same drive from their values instead of their clocks (two phones never agree on the
/// second). In a fixed gear the speed is proportional to the engine speed, so the relative change of the one, d ln(v)/dt, is the relative
/// change of the other, d ln(rpm)/dt, whatever the gear ratios are; a shift is a short spike in one of them only and is cut off. Both signals
/// are put on one grid (50 Hz), smoothed, and the shift with the best correlation wins: near the clock's guess when there is one, else
/// anywhere the logs overlap.
/// </summary>
public static partial class SignalAligner
{
    public const double Step = 0.02;
    // Tuned on two real pairs (MHD on one phone, RaceBox on another): smoothed over 0.5 s, idle and standstill left out.
    private const int Smooth = 25;            // moving average, samples (0.5 s)
    private const int Half = 12;              // derivative over ±0.24 s
    private const float Floor = 0.15f;        // values below this share of the largest are left out (standstill, idle)

    /// <summary>The channel to align a log by: its speed, else its engine speed. Answers its index and name, or null.</summary>
    public static (int Index, string Name)? PickSignal(IReadOnlyList<(string Name, string? Unit, bool IsText)> channels)
    {
        for (var i = 0; i < channels.Count; i++)
        {
            var (name, unit, text) = channels[i];
            if (!text && SpeedRegex().IsMatch(name) && !EngineRegex().IsMatch(name) && !RpmUnit(unit)) return (i, name);
        }

        for (var i = 0; i < channels.Count; i++)
        {
            var (name, unit, text) = channels[i];
            if (!text && (RpmRegex().IsMatch(name) || RpmUnit(unit))) return (i, name);
        }

        return null;
    }

    /// <param name="guess">The lag the clocks suggest (B + guess = A); searched within ±<paramref name="window"/> s of it. Null: anywhere the logs overlap.</param>
    public static AlignResult? Align(double[] timeA, float[] valuesA, string nameA, double[] timeB, float[] valuesB, string nameB, double? guess, double window = 5)
    {
        var a = RelativeRate(timeA, valuesA);
        var b = RelativeRate(timeB, valuesB);
        if (a is null || b is null) return null;

        // B's sample j is A's sample i when a.Start + i·Step = b.Start + j·Step + lag.
        double From(double lag) => (b.Value.Start + lag - a.Value.Start) / Step;
        var (lo, hi) = guess is { } g
            ? (g - window, g + window)
            : (a.Value.Start - (b.Value.Start + b.Value.Rate.Length * Step), a.Value.Start + a.Value.Rate.Length * Step - b.Value.Start);

        // Coarse (every 0.1 s, every fifth sample), then fine around the best (every 0.02 s, every sample).
        var coarse = new List<(double Lag, double Score)>();
        for (var lag = lo; lag <= hi; lag += Step * 5) coarse.Add((lag, Score(a.Value.Rate, b.Value.Rate, (int)Math.Round(From(lag)), 5)));
        var best = coarse.MaxBy(c => c.Score);
        if (double.IsNaN(best.Score) || best.Score <= 0) return null;

        var fine = best;
        for (var lag = best.Lag - Step * 6; lag <= best.Lag + Step * 6; lag += Step)
        {
            var s = Score(a.Value.Rate, b.Value.Rate, (int)Math.Round(From(lag)), 1);
            if (s > fine.Score) fine = (lag, s);
        }

        // How clear: the best score more than a second away.
        var second = coarse.Where(c => Math.Abs(c.Lag - best.Lag) > 0.5 && !double.IsNaN(c.Score)).Select(c => c.Score).DefaultIfEmpty(0).Max();
        return new AlignResult(Math.Round(fine.Lag, 3), Math.Round(fine.Score, 3), Math.Round(fine.Score - second, 3), nameA, nameB);
    }

    /// <summary>
    /// d ln(x)/dt on a 50 Hz grid from the first to the last row (NaN where the log has a gap or x is below 12 % of its largest value),
    /// smoothed, its outliers cut at the 2nd and 98th percentile (a shift), then made to mean 0 and spread 1.
    /// </summary>
    internal static (double Start, float[] Rate)? RelativeRate(double[] time, float[] values)
    {
        var known = Enumerable.Range(0, Math.Min(time.Length, values.Length)).Where(i => !float.IsNaN(values[i])).ToArray();
        if (known.Length < 20) return null;
        var t = known.Select(i => time[i]).ToArray();
        var v = known.Select(i => values[i]).ToArray();
        var gap = Math.Max(Import.Resampling.MedianStep(t) * 5, 0.5);
        var n = (int)((t[^1] - t[0]) / Step) + 1;
        var grid = Enumerable.Range(0, n).Select(i => t[0] + i * Step).ToArray();
        var x = Import.Resampling.Resample(t, v, grid, gap, false);

        // Moving average.
        var smooth = new float[n];
        for (var i = 0; i < n; i++)
        {
            double sum = 0;
            var count = 0;
            for (var k = Math.Max(0, i - Smooth / 2); k < Math.Min(n, i + Smooth / 2); k++)
            {
                if (float.IsNaN(x[k])) { count = -1; break; }
                sum += x[k];
                count++;
            }

            smooth[i] = count > 0 ? (float)(sum / count) : float.NaN;
        }

        var floor = v.Max() * Floor;
        var rate = new float[n];
        for (var i = 0; i < n; i++)
        {
            if (i < Half || i + Half >= n) { rate[i] = float.NaN; continue; }
            float p = smooth[i - Half], q = smooth[i + Half];
            rate[i] = float.IsNaN(p) || float.IsNaN(q) || p <= floor || q <= floor ? float.NaN : (float)((Math.Log(q) - Math.Log(p)) / (2 * Half * Step));
        }

        var valid = rate.Where(r => !float.IsNaN(r)).Order().ToArray();
        if (valid.Length < 100) return null;
        float low = valid[(int)(valid.Length * 0.02)], high = valid[(int)(valid.Length * 0.98)];
        var mean = valid.Where(r => r >= low && r <= high).Average();
        var spread = Math.Sqrt(valid.Where(r => r >= low && r <= high).Average(r => (r - mean) * (r - mean)));
        if (spread <= 0) return null;
        for (var i = 0; i < n; i++)
        {
            if (!float.IsNaN(rate[i])) rate[i] = (float)((Math.Clamp(rate[i], low, high) - mean) / spread);
        }

        return (grid[0], rate);
    }

    /// <summary>The correlation of A and B where B's sample j meets A's sample j + <paramref name="shift"/>; NaN with less than 5 s in common.</summary>
    private static double Score(float[] a, float[] b, int shift, int every)
    {
        double sa = 0, sb = 0, saa = 0, sbb = 0, sab = 0;
        var n = 0;
        var from = Math.Max(0, -shift);
        var to = Math.Min(b.Length, a.Length - shift);
        for (var j = from; j < to; j += every)
        {
            float x = a[j + shift], y = b[j];
            if (float.IsNaN(x) || float.IsNaN(y)) continue;
            sa += x; sb += y; saa += x * x; sbb += y * y; sab += x * y;
            n++;
        }

        if (n * every * Step < 5) return double.NaN;
        var cov = sab / n - sa / n * (sb / n);
        var va = saa / n - sa / n * (sa / n);
        var vb = sbb / n - sb / n * (sb / n);
        return va <= 0 || vb <= 0 ? double.NaN : cov / Math.Sqrt(va * vb);
    }

    private static bool RpmUnit(string? unit) => unit is not null && (unit.Equals("rpm", StringComparison.OrdinalIgnoreCase) || unit == "1/min" || unit.Equals("U/min", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex(@"(^|\b|_)(gps[ _]?)?(speed|velocity|geschwindigkeit|vss|vehicle[ _]?speed)(\b|_|$)", RegexOptions.IgnoreCase)]
    private static partial Regex SpeedRegex();

    [GeneratedRegex(@"engine|motor|nmot", RegexOptions.IgnoreCase)]
    private static partial Regex EngineRegex();

    [GeneratedRegex(@"(^|\b|_)(rpm|drehzahl|engine[ _]?speed|motordrehzahl|nmot)(\b|_|$)", RegexOptions.IgnoreCase)]
    private static partial Regex RpmRegex();
}
