using System.Text;
using NsgLog.Web.Import;

namespace NsgLog.Tests;

/// <summary>
/// Real logs of the owner (they carry a VIN and GPS positions, so they are not in the repository): read when NSGLOG_SAMPLES names
/// their folder, else these tests pass without reading anything.
/// </summary>
public sealed class SampleFileTests
{
    private static string? Folder => Environment.GetEnvironmentVariable("NSGLOG_SAMPLES") is { Length: > 0 } dir && Directory.Exists(dir) ? dir : null;

    private static ParsedLog Read(string path) => LogFileReader.Read(File.ReadAllText(path, Encoding.UTF8), Path.GetFileName(path));

    [Fact]
    public void Every_sample_is_read()
    {
        if (Folder is not { } dir) return;
        foreach (var file in Directory.GetFiles(dir).Where(f => f.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".vbo", StringComparison.OrdinalIgnoreCase)))
        {
            var log = Read(file);
            Assert.True(log.Channels.Count > 3, file);
            Assert.True(log.Time.Length > 50, file);
            Assert.False(log.TimeIsRowNumber, file);
        }
    }

    [Fact]
    public void RaceBox_is_read_with_its_units_and_its_moment()
    {
        if (Folder is not { } dir || Directory.GetFiles(dir, "RaceBox*.csv").FirstOrDefault() is not { } file) return;
        var log = Read(file);

        Assert.Equal("RaceBox", log.Source);
        Assert.DoesNotContain(log.Channels, c => c.Name == "Record");
        Assert.Equal("km/h", log.Channels.Single(c => c.Name == "Speed").Unit);
        Assert.Equal(0.04, log.SampleInterval, 3);
        Assert.NotNull(log.StartUtc);
        Assert.Contains(log.Metadata, kv => kv.Key == "Session Type" && kv.Value == "Drag");
    }

    [Fact]
    public void VBO_and_CSV_of_the_same_session_agree()
    {
        if (Folder is not { } dir) return;
        var vboFile = Directory.GetFiles(dir, "RaceBox*12-11.vbo").FirstOrDefault();
        var csvFile = Directory.GetFiles(dir, "RaceBox*12-11.csv").FirstOrDefault();
        if (vboFile is null || csvFile is null) return;
        var vbo = Read(vboFile);
        var csv = Read(csvFile);

        Assert.Equal(csv.Time.Length, vbo.Time.Length);
        Assert.Equal(csv.StartUtc, vbo.StartUtc);
        float[] Of(ParsedLog log, string name) => log.Values[log.Channels.ToList().FindIndex(c => c.Name == name)];
        for (var i = 0; i < csv.Time.Length; i += 97)
        {
            // The CSV rounds the speed to 0.01, the VBO to 0.001.
            Assert.InRange(Math.Abs(csv.Time[i] - vbo.Time[i]), 0, 0.001);
            Assert.InRange(Math.Abs(Of(csv, "Speed")[i] - Of(vbo, "Speed")[i]), 0, 0.006);
            Assert.InRange(Math.Abs(Of(csv, "Latitude")[i] - Of(vbo, "Latitude")[i]), 0, 0.00001);
            Assert.InRange(Math.Abs(Of(csv, "Longitude")[i] - Of(vbo, "Longitude")[i]), 0, 0.00001);
        }
    }
}
