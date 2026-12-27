namespace OrcusSolarSystemWallpaperMachine.Ephemeris;

/// <summary>상태 벡터. ECLIPJ2000, 위치 AU, 속도 AU/day.</summary>
public readonly record struct StateVector(double X, double Y, double Z, double Vx, double Vy, double Vz)
{
    public double Radius => Math.Sqrt(X * X + Y * Y + Z * Z);
    public double Speed => Math.Sqrt(Vx * Vx + Vy * Vy + Vz * Vz);

    public bool IsFinite =>
        double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z) &&
        double.IsFinite(Vx) && double.IsFinite(Vy) && double.IsFinite(Vz);

    public static StateVector operator +(StateVector a, StateVector b) =>
        new(a.X + b.X, a.Y + b.Y, a.Z + b.Z, a.Vx + b.Vx, a.Vy + b.Vy, a.Vz + b.Vz);

    public static StateVector operator -(StateVector a, StateVector b) => a + b * -1.0;

    public static StateVector operator *(StateVector a, double k) =>
        new(a.X * k, a.Y * k, a.Z * k, a.Vx * k, a.Vy * k, a.Vz * k);

    public static StateVector FromSpan(ReadOnlySpan<double> v) => new(v[0], v[1], v[2], v[3], v[4], v[5]);

    public void CopyTo(Span<double> v)
    {
        v[0] = X;
        v[1] = Y;
        v[2] = Z;
        v[3] = Vx;
        v[4] = Vy;
        v[5] = Vz;
    }
}
