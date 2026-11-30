using System.Text;
using NsgLog.Web.Analysis;
using NsgLog.Web.Import;
using Xunit.Abstractions;

namespace NsgLog.Tests;

/// <summary>
/// The signal alignment on real logs of the owner (MHD on one phone, RaceBox on another; NSGLOG_SAMPLES names their folder, else these tests
/// pass without reading anything). Checked by hand: speed/rpm is most constant within a gear at −9.8 s (12:11) and −53.0 s (11:56/57); the
/// launch fits −9.7 s. The phones' clocks said −10.48 and −52.40.
/// </summary>
public sealed class AlignSampleTests(ITestOutputHelper output)
{
    private static string? Folder => Environment.GetEnvironmentVariable("NSGLOG_SAMPLES") is { Length: > 0 } dir && Directory.Exists(dir) ? dir : null;

    private static ParsedLog Read(string path) => LogFileReader.Read(File.ReadAllText(path, Encoding.UTF8), Path.GetFileName(path));

    [Theory]
    [InlineData("2026-06-06_12_11_26*.mhd.csv", "RaceBox*12-11.csv", -9.8)]
    [InlineData("2026-06-06_11_57_05*.mhd.csv", "RaceBox*11-56.vbo", -53.0)]
    public void MHD_and_RaceBox_are_aligned_by_their_signals(string mhdPattern, string raceBoxPattern, double checkedByHand)
    {
        if (Folder is not { } dir) return;
        var mhdFile = Directory.GetFiles(dir, mhdPattern).FirstOrDefault();
        var rbFile = Directory.GetFiles(dir, raceBoxPattern).FirstOrDefault();
        if (mhdFile is null || rbFile is null) return;
        var a = Read(mhdFile);
        var b = Read(rbFile);

        var sa = SignalAligner.PickSignal(a.Channels.Select(c => (c.Name, c.Unit, c.IsText)).ToList())!.Value;
        var sb = SignalAligner.PickSignal(b.Channels.Select(c => (c.Name, c.Unit, c.IsText)).ToList())!.Value;
        Assert.Equal("RPM", sa.Name);
        Assert.Equal("Speed", sb.Name);
        var clock = (b.RecordedAt!.Value - a.RecordedAt!.Value).TotalSeconds;

        var result = SignalAligner.Align(a.Time, a.Values[sa.Index], sa.Name, b.Time, b.Values[sb.Index], sb.Name, clock);
        output.WriteLine($"{Path.GetFileName(mhdFile)[..19]} + {Path.GetFileName(rbFile)}: clock {clock:0.00} s, signals {result?.Lag:0.00} s (score {result?.Score:0.00})");

        Assert.NotNull(result);
        Assert.True(result.Sure);
        Assert.InRange(Math.Abs(result.Lag - checkedByHand), 0, 0.6);
    }
}
