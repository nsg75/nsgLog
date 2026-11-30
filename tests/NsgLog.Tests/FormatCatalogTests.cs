using NsgLog.Web.Import;

namespace NsgLog.Tests;

/// <summary>
/// The loggers of the format research (heads as their files have them, made-up values): each is read by the generic reader, with the
/// channels, units and time a person would expect.
/// </summary>
public sealed class FormatCatalogTests
{
    private static ParsedLog Read(string text, string file = "log.csv") => LogFileReader.Read(text, file);
    private static string[] Names(ParsedLog log) => log.Channels.Select(c => c.Name).ToArray();
    private static string? Unit(ParsedLog log, string name) => log.Channels.Single(c => c.Name == name).Unit;
    private static float[] Values(ParsedLog log, string name) => log.Values[Array.IndexOf(Names(log), name)];

    [Fact]
    public void Bootmod3_units_in_brackets_without_space()
    {
        var log = Read("Time,Accel. Pedal[%],Boost (Pre-Throttle)[psig],Engine speed[1/min],Gear[-],(BM3) Map Slot[],Knock Detected[0-n]\n"
            + "391.580,10,1.2,1500,2,1,0\n391.640,50,3.4,1800,2,1,0\n391.700,99,9.8,2400,2,1,0\n");

        Assert.Equal(["Accel. Pedal", "Boost (Pre-Throttle)", "Engine speed", "Gear", "(BM3) Map Slot", "Knock Detected"], Names(log));
        Assert.Equal("psig", Unit(log, "Boost (Pre-Throttle)"));
        Assert.Null(Unit(log, "Gear"));
        Assert.Null(Unit(log, "Knock Detected"));
        Assert.Equal("bootmod3", log.Source);
        Assert.Equal(0.06, log.Time[1], 3);
    }

    [Fact]
    public void JB4_settings_above_the_table_and_tenths_of_a_second()
    {
        var log = Read("Firmware,Interface,Engine,TMAP_V,AvgIgn\n4/15//5,JB4 Android A217,F Series - ALL,1.2,0,,,\n"
            + "BoostSafety,PID Gain,AutoShiftRed\n5,3,0,,\n"
            + "timestamp,rpm,ecu_psi,target,boost,pedal,iat,gear,\n57.25,3000,10.1,12,11.5,99,86,3,\n59.25,3500,12.2,14,13.9,99,86,3,\n61.25,4000,14.0,15,15.1,100,87,3,\n");

        Assert.Equal("JB4", log.Source);
        Assert.Equal(0.2, log.Time[1], 3);
        Assert.Equal("psi", Unit(log, "boost"));
        Assert.Contains(log.Metadata, kv => kv.Key == "Interface" && kv.Value == "JB4 Android A217");
        Assert.Contains(log.Metadata, kv => kv.Key == "PID Gain" && kv.Value == "3");
    }

    [Fact]
    public void COBB_Accessport_info_column_and_on_off_text()
    {
        var log = Read("Time (sec),AFR (AFR),Accel Pedal Position (%),Driver Requested Torque  (ft-lb),Ign Switch,AP Info:[AP3-VLK-002 v1.7.3.1-16762][USDM Volkswagen]\n"
            + "0.000,14.7,10,50,on,0\n0.020,14.6,40,120,on,0\n0.070,12.1,95,280,off,0\n");

        Assert.Equal("COBB Accessport", log.Source);
        Assert.Equal(["AFR", "Accel Pedal Position", "Driver Requested Torque", "Ign Switch"], Names(log));
        Assert.Equal("ft-lb", Unit(log, "Driver Requested Torque"));
        Assert.True(log.Channels.Single(c => c.Name == "Ign Switch").IsText);
        Assert.Contains(log.Metadata, kv => kv.Key == "AP Info");
    }

    [Fact]
    public void VCDS_three_header_rows_and_a_time_per_value()
    {
        var log = Read("Sunday,11,October,2009,18:29:08,\n8K0 907 551 A,ADVMB,3.0T SIMOS84  H06 0001,\n,,G023,F0,G024,F0,\n\n"
            + "Marker,TIME,Group 23 - Field 0,TIME,Group 24 - Field 0,\n,STAMP,Vehicle speed,STAMP,Engine speed,\n,, km/h,, /min,\n"
            + ",0.39,16,0.52,680,\n,0.79,18,0.92,720,\n,1.19,21,1.32,810,\n");

        Assert.Equal("VCDS", log.Source);
        Assert.Equal(["Vehicle speed", "Engine speed"], Names(log));
        Assert.Equal("km/h", Unit(log, "Vehicle speed"));
        Assert.Equal(0.4, log.Time[1], 3);
    }

    [Fact]
    public void Torque_placeholders_and_text_times()
    {
        var rows = string.Concat(Enumerable.Range(0, 60).Select(i =>
            $"Sat Jan 05 14:{i / 60 + 34:00}:{i % 60:00} MST 2013,05-Jan-2013 14:32:{13 + i / 10:00}.{i % 10}00,8.5,49.3,{(i < 3 ? "-" : (i * 0.5).ToString(System.Globalization.CultureInfo.InvariantCulture))},{1000 + i * 10}\n"));
        var log = Read("GPS Time, Device Time, Longitude, Latitude,GPS Speed (Meters/second),Engine RPM(rpm)\n" + rows);

        Assert.Equal("Torque", log.Source);
        Assert.DoesNotContain("GPS Time", Names(log));
        Assert.False(log.Channels.Single(c => c.Name == "GPS Speed").IsText);
        Assert.Equal("rpm", Unit(log, "Engine RPM"));
        Assert.Equal(0.1, log.SampleInterval, 3);
    }

    [Fact]
    public void OBDLink_start_time_with_an_equals_sign()
    {
        var log = Read("﻿# StartTime = 08/11/2026 01:11:43.6990 PM\nTime (sec), Engine RPM (RPM), O2 voltage (Bank 1  Sensor 1) (V)\n0.000,800,0.45\n0.250,820,0.47\n0.500,900,0.6\n");

        Assert.Equal("OBDLink", log.Source);
        Assert.Contains(log.Metadata, kv => kv.Key == "StartTime" && kv.Value.StartsWith("08/11/2026"));
        Assert.Equal("V", Unit(log, "O2 voltage (Bank 1 Sensor 1)"));
    }

    [Fact]
    public void Car_Scanner_one_value_per_row()
    {
        var log = Read("\"SECONDS\";\"PID\";\"VALUE\";\"UNITS\";\"LATITUDE\";\"LONGTITUDE\";\n"
            + "\"100.0\";\"Engine RPM\";\"800\";\"rpm\";\"1.0\";\"2.0\";\n\"100.1\";\"Vehicle speed\";\"0\";\"km/h\";\"1.0\";\"2.0\";\n"
            + "\"100.2\";\"Engine RPM\";\"900\";\"rpm\";\"1.0\";\"2.0\";\n\"100.3\";\"Vehicle speed\";\"2\";\"km/h\";\"1.0\";\"2.0\";\n"
            + "\"100.4\";\"Engine RPM\";\"1000\";\"rpm\";\"1.0\";\"2.0\";\n");

        Assert.Equal("Car Scanner", log.Source);
        Assert.Equal(["Engine RPM", "Vehicle speed", "LATITUDE", "LONGTITUDE"], Names(log));
        Assert.Equal("rpm", Unit(log, "Engine RPM"));
        Assert.Equal(850f, Values(log, "Engine RPM")[1], 1); // at 100.1 between 800 (100.0) and 900 (100.2)
    }

    [Fact]
    public void RaceChrono_banner_units_and_sources_rows_and_unix_time()
    {
        var log = Read("This file is created using RaceChrono Pro v10.1.3 ( http://racechrono.com/ ).\nFormat,3\nSession title,Test\nCreated,04/08/2026,13:14\n\n"
            + "timestamp,fragment_id,lap_number,elapsed_time,speed,speed,rpm\nunix time,,,s,m/s,m/s,rpm\n,,,,100: gps,calc,300: canbus\n"
            + "1785849363.000,0,1,0.0,10.0,10.1,3000\n1785849363.040,0,1,0.04,10.4,10.5,3100\n1785849363.080,0,1,0.08,10.9,11.0,3200\n");

        Assert.Equal("RaceChrono", log.Source);
        Assert.Contains("speed (2)", Names(log));
        Assert.Equal("m/s", Unit(log, "speed"));
        Assert.Equal(0.04, log.Time[1], 3);
        Assert.Equal(DateTime.UnixEpoch.AddSeconds(1785849363), log.StartUtc);
    }

    [Fact]
    public void AiM_quoted_metadata_with_a_time_row()
    {
        var log = Read("\"Format\",\"AiM CSV File\"\n\"Session\",\"Test\"\n\"Date\",\"Sunday, June 4, 2023\"\n\"Time\",\"2:15 PM\"\n\"Sample Rate\",\"20\"\n\n"
            + "\"Time\",\"GPS Speed\",\"RPM\"\n\"s\",\"km/h\",\"rpm\"\n\n\"0.000\",\"10.0\",\"3000\"\n\"0.050\",\"\",\"3050\"\n\"0.100\",\"11.0\",\"3100\"\n\"0.150\",\"11.5\",\"3150\"\n");

        Assert.Equal("AiM", log.Source);
        Assert.Equal(["GPS Speed", "RPM"], Names(log));
        Assert.Equal("km/h", Unit(log, "GPS Speed"));
        Assert.Equal(0.05, log.SampleInterval, 3);
    }

    [Fact]
    public void MoTeC_two_pairs_per_metadata_row()
    {
        var log = Read("\"Format\",\"MoTeC CSV File\",,,\"Workbook\",\"Default\"\n\"Sample Rate\",\"10\",\"Hz\",,\"End Time\",\"529.6\",\"s\"\n\n\n"
            + "\"Time\",\"Distance\",\"Engine RPM\"\n\"s\",\"m\",\"rpm\"\n\n\n\"0.0\",\"0\",\"3000\"\n\"0.1\",\"3\",\"3100\"\n\"0.2\",\"6\",\"3200\"\n");

        Assert.Equal("MoTeC", log.Source);
        Assert.Contains(log.Metadata, kv => kv.Key == "Sample Rate" && kv.Value == "10 Hz");
        Assert.Contains(log.Metadata, kv => kv.Key == "Workbook" && kv.Value == "Default");
        Assert.Equal("m", Unit(log, "Distance"));
    }

    [Fact]
    public void ECUMaster_sparse_columns_are_filled_between_their_values()
    {
        var log = Read("TIME;engine/rpm;sensors/oilTemp\n0.000;1000;80\n0.020;1010;\n0.040;1020;\n0.060;1030;\n0.080;1040;82\n0.100;1050;\n");

        var oil = Values(log, "sensors/oilTemp");
        Assert.Equal(80.5f, oil[1], 1);
        Assert.Equal(82f, oil[4]);
        Assert.True(float.IsNaN(oil[5]));  // after its last value: nothing invented
    }

    [Fact]
    public void EvoScan_counter_and_its_seconds_column()
    {
        var log = Read("LogID,LogEntryDate,LogEntryTime,LogEntrySeconds,LogNotes,TPS,RPM\n"
            + "3,2007-11-21,16:30:15.17187,0.20312,,14.1,1093.75\n4,2007-11-21,16:30:15.37187,0.40312,,15.0,1100\n5,2007-11-21,16:30:15.57187,0.60312,,16.2,1150\n");

        Assert.Equal("EvoScan", log.Source);
        Assert.DoesNotContain("LogID", Names(log));
        Assert.DoesNotContain("LogNotes", Names(log));
        Assert.Equal(0.2, log.Time[1], 3);
    }

    [Fact]
    public void Tactrix_sample_counter_and_underscore_units()
    {
        var log = Read("sample,time,Engine_Speed_(rpm),Boost_(psi)\n53,6.625,3000,10\n54,6.675,3050,10.5\n55,6.725,3100,11\n");

        Assert.Equal(["Engine_Speed", "Boost"], Names(log));
        Assert.Equal("rpm", Unit(log, "Engine_Speed"));
        Assert.Equal(0.05, log.Time[1], 3);
    }

    [Fact]
    public void RomRaider_milliseconds_with_semicolons_and_decimal_commas()
    {
        var log = Read("Time (msec);Timing Advance (degrees);Engine Speed (rpm)\n0;14,00;860\n50;14,50;870\n100;15,25;880\n", "romraiderlog_20260101_120000.csv");

        Assert.Equal("RomRaider", log.Source);
        Assert.Equal(0.05, log.Time[1], 3);
        Assert.Equal(14.5f, Values(log, "Timing Advance")[1]);
        Assert.Equal(new DateTime(2026, 1, 1, 12, 0, 0), log.RecordedAt);
    }

    [Fact]
    public void ME7Logger_free_text_and_three_header_rows()
    {
        var log = Read("Logfile created by ME7-Logger v1.20 (c) 2011\n\nLog started at:  22.02.2014 17:47:01.046\n\n"
            + "TimeStamp, nmot, rl\nsec.ms, 1/min, %\n\"TIME\", \"RPM\", \"Load\"\n  0.050,   800,  20.1\n  0.100,   820,  21.0\n  0.150,   850,  22.4\n");

        Assert.Equal("ME7Logger", log.Source);
        Assert.Equal(["nmot", "rl"], Names(log));
        Assert.Equal("1/min", Unit(log, "nmot"));
        Assert.Equal(0.05, log.Time[1], 3);
    }

    [Fact]
    public void MegaSquirt_tabs_units_and_mark_lines()
    {
        var log = Read("\"MS3 Format 0.1\"\n\"Capture Date: Mon Jan 01 12:00:00 2026\"\nTime\tRPM\tMAP\nsec\tRPM\tkPa\n0.000\t800\t30\n0.050\t820\t31\nMARK 001\n0.100\t850\t33\n0.150\t900\t35\n", "log.msl");

        Assert.Equal("MegaSquirt", log.Source);
        Assert.Equal(4, log.Time.Length);
        Assert.Equal("kPa", Unit(log, "MAP"));
    }

    [Fact]
    public void Hondata_style_preamble_frame_counter_and_an_outlier_first_row()
    {
        var log = Read("Tune Datalog export of DL\nTune file: test.bin\nTotal Frames: 4\nDuration :00:04:59.547\n"
            + "Frame,Duration,RPM,VSS(kmh),Gear,ELD\n1,281.816,800,0,1,OFF\n2,0.020,800,0,1,OFF\n3,0.040,820,1,1,ON\n4,0.060,850,2,1,ON\n");

        Assert.Equal(3, log.Time.Length);
        Assert.Equal(0.02, log.Time[1], 3);
        Assert.Equal("kmh", Unit(log, "VSS"));
        Assert.DoesNotContain("Frame", Names(log));
    }

    [Fact]
    public void SimosTools_info_column()
    {
        var log = Read("Time,Accel Long (g),AFR (AFR),SimosTools [R1.74:2025_10_24:5G0906259L (abc)]\n12.0,0.1,14.7,0\n12.1,0.3,13.2,0\n12.2,0.5,12.1,0\n");

        Assert.Equal("SimosTools", log.Source);
        Assert.Equal(["Accel Long", "AFR"], Names(log));
    }

    [Fact]
    public void HP_Tuners_sections_and_offset_time()
    {
        var log = Read("HP Tuners CSV Export\nVersion,1\n\n[Channel Information]\n1,2,3\nOffset,Engine RPM,Throttle Position\ns,rpm,%\n[Channel Data]\n0.00,800,10\n0.10,900,20\n0.20,1000,30\n");

        Assert.Equal(["Engine RPM", "Throttle Position"], Names(log));
        Assert.Equal("rpm", Unit(log, "Engine RPM"));
        Assert.Equal(0.1, log.Time[1], 3);
    }

    [Fact]
    public void Haltech_is_refused_with_a_reason()
    {
        var ex = Assert.Throws<LogFormatException>(() => Read("%DataLog%\nDataLogVersion : 1.1\nSoftware : Haltech NSP\n14:15:46.000,0,3696\n"));
        Assert.Contains("Haltech", ex.Message);
    }
}
