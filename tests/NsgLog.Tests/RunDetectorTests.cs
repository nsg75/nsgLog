using NsgLog.Web.Analysis;

namespace NsgLog.Tests;

public sealed class RunDetectorTests
{
    private static (double[] Time, float[] Pedal) Series(params (double From, double To, float Value)[] parts)
    {
        var time = new List<double>();
        var pedal = new List<float>();
        for (var t = 0.0; t <= 60; t = Math.Round(t + 0.1, 1))
        {
            time.Add(t);
            pedal.Add(parts.FirstOrDefault(p => t >= p.From && t <= p.To).Value);
        }

        return (time.ToArray(), pedal.ToArray());
    }

    [Fact]
    public void Finds_a_full_throttle_run_and_bridges_a_shift()
    {
        // Full throttle 29.9–40.4 s, a lift of one second while shifting, again until 42.4 s (like the second sample log).
        var (time, pedal) = Series((29.9, 40.4, 99.6f), (41.5, 42.4, 99.6f));
        var runs = RunDetector.Detect(time, pedal);

        var run = Assert.Single(runs);
        Assert.Equal(29.9, run.Start, 1);
        Assert.Equal(42.4, run.End, 1);
    }

    [Fact]
    public void Leaves_out_short_bursts_and_separates_runs()
    {
        var (time, pedal) = Series((5, 5.4, 100f), (10, 20, 100f), (30, 45, 98f));
        var runs = RunDetector.Detect(time, pedal);

        Assert.Equal(2, runs.Count);
        Assert.Equal(10, runs[0].Start, 1);
        Assert.Equal(30, runs[1].Start, 1);
    }

    [Theory]
    [InlineData(new[] { "RPM (rpm)", "Accel Ped. Pos.", "Throttle Position" }, 1)]
    [InlineData(new[] { "RPM", "Throttle Position" }, 1)]
    [InlineData(new[] { "Drehzahl", "Fahrpedal" }, 1)]
    [InlineData(new[] { "RPM", "Boost" }, null)]
    public void Guesses_the_pedal_channel(string[] names, int? expected)
    {
        Assert.Equal(expected, RunDetector.GuessPedalChannel(names));
    }
}
