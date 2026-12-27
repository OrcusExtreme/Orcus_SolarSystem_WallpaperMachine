namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Time;

/// <summary>UTC ↔ JD ↔ TT ↔ TDB 변환. 내부 시간축은 JD_TDB다.</summary>
public sealed class TimeScales(LeapSecondTable leapSeconds)
{
    private const double UnixEpochJd = 2440587.5;
    private const double TtMinusTai = 32.184;

    public static double ToJulianDate(DateTimeOffset utc) =>
        (utc.UtcTicks - DateTimeOffset.UnixEpoch.Ticks) / (double)TimeSpan.TicksPerDay + UnixEpochJd;

    public static DateTimeOffset FromJulianDate(double jdUtc) =>
        DateTimeOffset.UnixEpoch.AddTicks((long)Math.Round((jdUtc - UnixEpochJd) * TimeSpan.TicksPerDay));

    public double TtMinusUtcSeconds(double jdUtc) => jdUtc < leapSeconds.FirstJdUtc
        ? DeltaT.Seconds(jdUtc)
        : leapSeconds.DeltaAt(jdUtc) + TtMinusTai;

    public static double TdbMinusTtSeconds(double jdTt)
    {
        double g = (357.53 + 0.98560028 * (jdTt - AstroConstants.J2000)) * AstroConstants.DegToRad;
        return 0.001657 * Math.Sin(g) + 0.000014 * Math.Sin(2 * g);
    }

    public double UtcToTt(double jdUtc) => jdUtc + TtMinusUtcSeconds(jdUtc) / AstroConstants.SecondsPerDay;

    public double UtcToTdb(double jdUtc)
    {
        double ttMinusUtc = TtMinusUtcSeconds(jdUtc);
        double jdTt = jdUtc + ttMinusUtc / AstroConstants.SecondsPerDay;
        return jdUtc + (ttMinusUtc + TdbMinusTtSeconds(jdTt)) / AstroConstants.SecondsPerDay;
    }

    public double UtcToTdb(DateTimeOffset utc) => UtcToTdb(ToJulianDate(utc));

    public double TdbToUtc(double jdTdb)
    {
        double jdUtc = jdTdb;
        for (int i = 0; i < 3; i++)
            jdUtc = jdTdb - (UtcToTdb(jdUtc) - jdUtc);
        return jdUtc;
    }
}
