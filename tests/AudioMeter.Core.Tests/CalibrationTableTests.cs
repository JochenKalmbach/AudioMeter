using AudioMeter.Core.Calibration;

namespace AudioMeter.Core.Tests;

public class CalibrationTableTests
{
    private static List<CalibrationPoint> Points() =>
        Enumerable.Range(0, 14).Select(i => new CalibrationPoint(40 + i * 5, -80 + i * 6.0)).ToList();

    private static CalibrationTable Table()
    {
        Assert.True(CalibrationTable.TryCreate(Points(), out var t, out _));
        return t!;
    }

    [Fact]
    public void ExactPoints_ReturnTargetDba()
    {
        var t = Table();
        foreach (var p in Points())
        {
            Assert.Equal(p.Dba, t.ToDba(p.LevelDbfs), 6);
        }
    }

    [Fact]
    public void Midpoint_IsInterpolated()
    {
        Assert.Equal(42.5, Table().ToDba(-77), 6);
    }

    [Fact]
    public void OutOfRange_IsClamped()
    {
        var t = Table();
        Assert.Equal(40, t.ToDba(-100));
        Assert.Equal(105, t.ToDba(0));
    }

    [Fact]
    public void NonIncreasingLevels_AreRejected()
    {
        var pts = Points();
        pts[5] = pts[5] with { LevelDbfs = pts[4].LevelDbfs };
        Assert.False(CalibrationTable.TryCreate(pts, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void WrongPointCount_IsRejected()
    {
        Assert.False(CalibrationTable.TryCreate(Points().Take(13), out _, out _));
    }

    [Fact]
    public void Default_IsUncalibratedAndSpansScale()
    {
        var d = CalibrationTable.Default;
        Assert.False(d.IsCalibrated);
        Assert.Equal(40, d.ToDba(-90), 6);
        Assert.Equal(105, d.ToDba(0), 6);
        Assert.True(Table().IsCalibrated);
    }

    [Fact]
    public void SinglePoint_UsesOneToOneDecibelOffsetAndClampsToScale()
    {
        var point = new SinglePointCalibration(70, -30, Constants.CalibrationSignalVersion);
        Assert.True(CalibrationTable.TryCreateSinglePoint(point, out var table));
        Assert.True(table!.IsCalibrated);
        Assert.Equal(70, table.ToDba(-30), 6);
        Assert.Equal(80, table.ToDba(-20), 6);
        Assert.Equal(40, table.ToDba(-100), 6);
        Assert.Equal(105, table.ToDba(20), 6);
    }

    [Theory]
    [InlineData(39, -30, 1)]
    [InlineData(106, -30, 1)]
    [InlineData(70, -100, 1)]
    [InlineData(70, -30, 0)]
    public void InvalidSinglePoint_IsRejected(double reference, double level, int version)
    {
        Assert.False(CalibrationTable.TryCreateSinglePoint(new SinglePointCalibration(reference, level, version), out _));
    }

    [Fact]
    public void SinglePointSession_AveragesAllReadingsInPowerDomain()
    {
        var session = new SinglePointCalibrationSession();
        for (int i = 0; i < 3; i++)
        {
            Assert.True(session.TryAdd(-20));
            Assert.True(session.TryAdd(-10));
        }

        Assert.True(session.IsComplete);
        Assert.Equal(10 * Math.Log10((0.01 + 0.1) / 2), session.MeanDbfs, 6);
        Assert.Throws<InvalidOperationException>(() => session.TryAdd(-10));
    }

    [Fact]
    public void SinglePointSession_RejectsInvalidOrSilentReadingsWithoutCompleting()
    {
        var session = new SinglePointCalibrationSession();
        Assert.False(session.TryAdd(Constants.SilenceFloorDbfs));
        Assert.False(session.TryAdd(double.NaN));
        Assert.False(session.TryAdd(double.PositiveInfinity));
        Assert.False(session.IsComplete);
        Assert.Throws<InvalidOperationException>(() => session.MeanDbfs);
    }
}
