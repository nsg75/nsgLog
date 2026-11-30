using NsgLog.Web.Services;

namespace NsgLog.Tests;

public sealed class MergeTests
{
    [Fact]
    public void Numbers_are_interpolated_between_close_rows_only()
    {
        double[] x = [0, 1, 2, 10, 11];
        float[] v = [0, 10, 20, 100, 110];
        double[] grid = [-1, 0, 0.5, 1.5, 2, 6, 10.5, 12];
        var r = LogService.Resample(x, v, grid, gap: 2, isText: false);

        Assert.True(float.IsNaN(r[0]));      // before its first row
        Assert.Equal(0f, r[1]);
        Assert.Equal(5f, r[2]);
        Assert.Equal(15f, r[3]);
        Assert.Equal(20f, r[4]);
        Assert.True(float.IsNaN(r[5]));      // inside the gap 2 → 10
        Assert.Equal(105f, r[6]);
        Assert.True(float.IsNaN(r[7]));      // after its last row
    }

    [Fact]
    public void Text_keeps_the_last_value()
    {
        double[] x = [0, 1, 2];
        float[] v = [0, 1, 0];
        var r = LogService.Resample(x, v, [0.4, 1.6], gap: 2, isText: true);

        Assert.Equal([0f, 1f], r);
    }
}
