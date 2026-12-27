using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Tests;

/// <summary>T-EPH-001.</summary>
public class TimeScalesTests
{
    private const double MillisecondInDays = 1e-3 / 86400;

    private static readonly LeapSecondTable Leap = LeapSecondTable.Parse(File.ReadAllText(Repo.PathOf("catalog", "leap_seconds.json")));
    private static readonly TimeScales Scales = new(Leap);

    private static DateTimeOffset Utc(int y, int m, int d, int h = 0, int min = 0, int s = 0) => new(y, m, d, h, min, s, TimeSpan.Zero);

    [Fact]
    public void Plan_reference_epoch_matches()
    {
        double jdUtc = TimeScales.ToJulianDate(Utc(2026, 12, 26));

        Assert.Equal(2461400.5, jdUtc);
        Assert.Equal(69.184, Scales.TtMinusUtcSeconds(jdUtc), 9);
        Assert.Equal(2461400.500800741, Scales.UtcToTt(jdUtc), 8);
    }

    [Fact]
    public void Local_offset_does_not_change_the_instant() =>
        Assert.Equal(TimeScales.ToJulianDate(Utc(2026, 12, 26)), TimeScales.ToJulianDate(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.FromHours(9))));

    [Theory]
    [InlineData(1972, 1, 1, 10)]
    [InlineData(2016, 12, 31, 36)]
    [InlineData(2017, 1, 1, 37)]
    [InlineData(2099, 1, 1, 37)]
    public void Leap_second_table_is_applied(int y, int m, int d, int expected) =>
        Assert.Equal(expected, Leap.DeltaAt(TimeScales.ToJulianDate(Utc(y, m, d))));

    [Fact]
    public void Leap_second_takes_effect_exactly_at_the_boundary()
    {
        double before = TimeScales.ToJulianDate(Utc(2016, 12, 31, 23, 59, 59)), after = TimeScales.ToJulianDate(Utc(2017, 1, 1));

        Assert.Equal(36, Leap.DeltaAt(before));
        Assert.Equal(37, Leap.DeltaAt(after));
        // UTC로는 1초지만 윤초(23:59:60) 때문에 TT는 2초가 흐른다.
        Assert.Equal(2.0, (Scales.UtcToTt(after) - Scales.UtcToTt(before)) * 86400, 3);
    }

    [Theory]
    [InlineData(1900, 1, 1, -2.8, 0.2)]
    [InlineData(1920, 1, 1, 21.2, 0.3)]
    [InlineData(1950, 1, 1, 29.1, 0.3)]
    [InlineData(1971, 12, 31, 42.2, 0.3)]
    public void Delta_t_before_1972_uses_the_polynomial(int y, int m, int d, double expected, double tolerance) =>
        Assert.InRange(Scales.TtMinusUtcSeconds(TimeScales.ToJulianDate(Utc(y, m, d))), expected - tolerance, expected + tolerance);

    [Fact]
    public void Tdb_correction_stays_below_two_milliseconds()
    {
        for (double jd = AstroConstants.J2000; jd < AstroConstants.J2000 + 400; jd++)
            Assert.InRange(Math.Abs(TimeScales.TdbMinusTtSeconds(jd)), 0, 0.0017);
    }

    [Theory]
    [InlineData(1900, 3, 1)]
    [InlineData(1965, 7, 15)]
    [InlineData(2000, 1, 1)]
    [InlineData(2026, 12, 26)]
    [InlineData(2100, 12, 31)]
    public void Utc_round_trips_within_a_millisecond(int y, int m, int d)
    {
        double jdUtc = TimeScales.ToJulianDate(Utc(y, m, d, 13, 37, 42));

        double back = Scales.TdbToUtc(Scales.UtcToTdb(jdUtc));

        Assert.InRange(Math.Abs(back - jdUtc), 0, MillisecondInDays);
        Assert.InRange((TimeScales.FromJulianDate(back) - Utc(y, m, d, 13, 37, 42)).Duration(), TimeSpan.Zero, TimeSpan.FromMilliseconds(1));
    }
}
