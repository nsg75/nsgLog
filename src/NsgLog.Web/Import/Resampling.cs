namespace NsgLog.Web.Import;

/// <summary>Values of a channel at other times: for merged logs, sparse columns and logs whose values come one per row (Car Scanner).</summary>
public static class Resampling
{
    /// <summary>
    /// The values of one channel (at its own <paramref name="x"/>, rising) at every x of <paramref name="grid"/> (rising): linear between two
    /// rows that are at most <paramref name="gap"/> apart, the last value for text, no value outside its rows or inside a gap.
    /// </summary>
    public static float[] Resample(double[] x, float[] values, double[] grid, double gap, bool isText)
    {
        var result = new float[grid.Length];
        var i = 0;
        for (var k = 0; k < grid.Length; k++)
        {
            var g = grid[k];
            while (i + 1 < x.Length && x[i + 1] <= g) i++;
            if (x.Length == 0 || g < x[0] || g > x[^1]) { result[k] = float.NaN; continue; }
            if (x[i] == g) { result[k] = values[i]; continue; }
            if (i + 1 >= x.Length || x[i + 1] - x[i] > gap) { result[k] = float.NaN; continue; }
            var a = values[i];
            var b = values[i + 1];
            if (isText) { result[k] = a; continue; }
            if (float.IsNaN(a) || float.IsNaN(b)) { result[k] = float.NaN; continue; }
            var f = (g - x[i]) / (x[i + 1] - x[i]);
            result[k] = (float)(a + (b - a) * f);
        }

        return result;
    }

    /// <summary>The usual distance between neighbours of rising values (median); 0 for fewer than two.</summary>
    public static double MedianStep(IReadOnlyList<double> x)
    {
        if (x.Count < 2) return 0;
        var steps = new double[x.Count - 1];
        for (var i = 1; i < x.Count; i++) steps[i - 1] = x[i] - x[i - 1];
        Array.Sort(steps);
        return steps[steps.Length / 2];
    }

    /// <summary>
    /// A channel that has a value only in some rows (a logger that writes a slow channel less often leaves the other cells empty) gets
    /// values in between by interpolation, so its line is not broken into points; a real pause of the channel (more than five of its
    /// usual steps) stays a gap.
    /// </summary>
    public static float[] Densify(double[] time, float[] values, bool isText)
    {
        var known = Enumerable.Range(0, values.Length).Where(i => !float.IsNaN(values[i])).ToArray();
        if (known.Length < 2 || known.Length > values.Length * 0.8) return values;
        var x = known.Select(i => time[i]).ToArray();
        var v = known.Select(i => values[i]).ToArray();
        var gap = Math.Max(MedianStep(x) * 5, 1e-9);
        return Resample(x, v, time, gap, isText);
    }
}
