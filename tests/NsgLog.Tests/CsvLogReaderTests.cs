using NsgLog.Web.Import;

namespace NsgLog.Tests;

public sealed class CsvLogReaderTests
{
    // The shape of an MHD log (made up values, no real VIN): BOM, "#Key: Value" lines, "Name (Unit)", a constant last column that names logger and map.
    private const string Mhd = "﻿#Encoding: UTF-8\n#Ecu CALID: 0000TEST\n#VIN: TESTVIN0000000000\n"
        + "Time,Accel Ped. Pos. (%),Boost (Bar),IAT (*C),Gear (-),Timing Cyl. 1,MHD 5.24 00001234 my_map_v4.mhd\n"
        + "835.068,12.2,0.009,58,2,10.3,0\n"
        + "835.168,96.0,0.5,58,2,10.5,0\n"
        + "835.268,99.5,1.1,59,2,9.8,0\n"
        + "839.900,20.0,0.2,59,3,12.0,0\n";

    [Fact]
    public void Reads_the_columns_from_the_header_without_knowing_them()
    {
        var log = CsvLogReader.Read(Mhd, "2026-06-18_08_33_08_00001234_my_map_v4.mhd.csv");

        // The last column only names logger and map (its value is always 0): it goes to the metadata, not into the channels.
        Assert.Equal(["Accel Ped. Pos.", "Boost", "IAT", "Gear", "Timing Cyl. 1"], log.Channels.Select(c => c.Name));
        Assert.Equal(["%", "Bar", "°C", null, null], log.Channels.Select(c => c.Unit));
        Assert.Equal(4, log.Time.Length);
        Assert.Equal(0, log.Time[0]);
        Assert.Equal(835.068, log.TimeOffset, 3);
        Assert.Equal(0.1, log.Time[1], 3);
        Assert.Equal(1.1f, log.Values[1][2]);
    }

    [Fact]
    public void Keeps_the_metadata_and_recognises_mhd()
    {
        var log = CsvLogReader.Read(Mhd, "2026-06-18_08_33_08_00001234_my_map_v4.mhd.csv");

        Assert.Contains(log.Metadata, kv => kv.Key == "VIN" && kv.Value == "TESTVIN0000000000");
        Assert.DoesNotContain(log.Metadata, kv => kv.Key == "Encoding");
        Assert.Equal("MHD 5.24", log.Source);
        Assert.Equal("my_map_v4", log.MapName);
        Assert.Equal(new DateTime(2026, 6, 18, 8, 33, 8), log.RecordedAt);
    }

    [Fact]
    public void Reads_semicolons_with_decimal_commas_and_text_columns()
    {
        const string csv = "Zeit;Drehzahl (U/min);Status\n0,0;1000,5;aus\n0,5;2000,25;an\n1,0;3000;an\n";
        var log = CsvLogReader.Read(csv, "test.csv");

        Assert.Equal(2, log.Channels.Count);
        Assert.Equal(2000.25f, log.Values[0][1]);
        Assert.True(log.Channels[1].IsText);
        Assert.Equal(["aus", "an"], log.Channels[1].Labels!);
        Assert.Equal([0f, 1f, 1f], log.Values[1]);
        Assert.Equal(0.5, log.SampleInterval, 3);
    }

    [Fact]
    public void Numbers_the_rows_when_there_is_no_time_column()
    {
        const string csv = "a,b\n5,1\n3,2\n4,3\n";
        var log = CsvLogReader.Read(csv, "x.csv");

        Assert.True(log.TimeIsRowNumber);
        Assert.Equal(2, log.Channels.Count);
        Assert.Equal([0d, 1d, 2d], log.Time);
    }

    [Fact]
    public void Empty_cells_are_no_value()
    {
        const string csv = "Time,A,B\n0,1,\n0.1,,2\n";
        var log = CsvLogReader.Read(csv, "x.csv");

        Assert.True(float.IsNaN(log.Values[0][1]));
        Assert.True(float.IsNaN(log.Values[1][0]));
    }

    [Fact]
    public void A_file_without_rows_is_refused()
    {
        Assert.Throws<LogFormatException>(() => CsvLogReader.Read("Time,A\n", "x.csv"));
        Assert.Throws<LogFormatException>(() => CsvLogReader.Read("just text", "x.csv"));
    }

    [Theory]
    [InlineData("Boost (Bar)", "Boost", "Bar")]
    [InlineData("Exhaust gas calculated temp. (*C)", "Exhaust gas calculated temp.", "°C")]
    [InlineData("Throttle Position (*)", "Throttle Position", "°")]
    [InlineData("Gear (-)", "Gear", null)]
    [InlineData("Boost setpoint factor", "Boost setpoint factor", null)]
    public void Splits_name_and_unit(string header, string name, string? unit)
    {
        Assert.Equal((name, unit), CsvLogReader.SplitUnit(header));
    }
}
