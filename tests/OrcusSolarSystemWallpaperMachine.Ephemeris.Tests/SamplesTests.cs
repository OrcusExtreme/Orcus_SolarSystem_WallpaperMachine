using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Tests;

/// <summary>T-EPH-006과 격자·직렬화.</summary>
public class SamplesTests
{
    private const double MaxPositionAu = 5e-6, MaxVelocityAuPerDay = 1e-7;
    private const double MoonPositionAu = 5 / AstroConstants.AuKm, MoonVelocityAuPerDay = 0.05e-3 * 86400 / AstroConstants.AuKm;

    /// <summary>실측 격자를 보간한 값과 같은 시각의 Horizons 직접값을 비교한다(천체당 24개 시각).</summary>
    [Theory]
    [InlineData("sun")]
    [InlineData("mercury")]
    [InlineData("venus")]
    [InlineData("earth")]
    [InlineData("mars")]
    [InlineData("jupiter")]
    [InlineData("saturn")]
    [InlineData("uranus")]
    [InlineData("neptune")]
    [InlineData("ceres")]
    [InlineData("pluto")]
    [InlineData("haumea")]
    [InlineData("makemake")]
    [InlineData("eris")]
    [InlineData("orcus")]
    [InlineData("quaoar")]
    [InlineData("gonggong")]
    [InlineData("sedna")]
    [InlineData("moon")]
    public void Hermite_interpolation_matches_horizons_between_grid_points(string bodyId)
    {
        SampleSegment segment = Repo.GridSegment(bodyId, "sun");
        double jdEnd = segment.JdStart + (segment.Count - 1) * segment.StepDays;
        double worstPosition = 0, worstVelocity = 0;
        int compared = 0;
        foreach (VectorRow golden in Repo.Vectors("golden_" + bodyId).Rows.Where(r => r.JdTdb >= segment.JdStart && r.JdTdb <= jdEnd))
        {
            Assert.True(HermiteInterpolator.TryInterpolate(segment, golden.JdTdb, out StateVector s));
            StateVector error = s - golden.State;
            worstPosition = Math.Max(worstPosition, error.Radius);
            worstVelocity = Math.Max(worstVelocity, error.Speed);
            compared++;
        }

        Assert.InRange(compared, 24, 35);
        (double maxP, double maxV) = bodyId == "moon" ? (MoonPositionAu, MoonVelocityAuPerDay) : (MaxPositionAu, MaxVelocityAuPerDay);
        Assert.True(worstPosition <= maxP && worstVelocity <= maxV,
            $"{bodyId}: 위치 {worstPosition:E2} / {maxP:E2} AU, 속도 {worstVelocity:E2} / {maxV:E2} AU/day");
    }

    [Fact]
    public void Shared_cases_match()
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Repo.PathOf("tests", "fixtures", "shared", "hermite_cases.json")));
        double tolerance = doc.RootElement.GetProperty("tolerance").GetDouble();
        static StateVector Read(JsonElement e) => StateVector.FromSpan([.. e.EnumerateArray().Select(v => v.GetDouble())]);
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            StateVector actual = HermiteInterpolator.Interpolate(
                Read(c.GetProperty("a")), Read(c.GetProperty("b")), c.GetProperty("h").GetDouble(), c.GetProperty("s").GetDouble());
            StateVector error = actual - Read(c.GetProperty("expected"));
            Assert.InRange(error.Radius, 0, tolerance * 10);
            Assert.InRange(error.Speed, 0, tolerance * 100);
        }
    }

    [Fact]
    public void Interpolation_does_not_extrapolate()
    {
        SampleSegment segment = Repo.GridSegment("orcus", "sun");
        double end = segment.JdStart + (segment.Count - 1) * segment.StepDays;

        Assert.True(HermiteInterpolator.TryInterpolate(segment, segment.JdStart, out _));
        Assert.True(HermiteInterpolator.TryInterpolate(segment, end, out StateVector last));
        Assert.Equal(segment.Data.Span[^6], last.X, 12);
        Assert.False(HermiteInterpolator.TryInterpolate(segment, segment.JdStart - 0.01, out _));
        Assert.False(HermiteInterpolator.TryInterpolate(segment, end + 0.01, out _));
        Assert.False(HermiteInterpolator.TryInterpolate(segment, double.NaN, out _));
    }

    [Theory]
    [InlineData(0.125)]
    [InlineData(5)]
    [InlineData(120)]
    [InlineData(365)]
    public void Grid_is_aligned_to_j2000_and_covers_the_range(double step)
    {
        SampleGrid grid = SampleGrid.Covering(2461400.5, 2461800.7, step, margin: 1);

        Assert.InRange(2461400.5 - grid.JdStart, step - 1e-6, 2 * step + 1e-6);
        Assert.InRange(grid.JdEnd - 2461800.7, step - 1e-6, 2 * step + 1e-6);
        double k = (grid.JdStart - AstroConstants.J2000) / step;
        Assert.Equal(Math.Round(k), k, 9);
    }

    [Fact]
    public void Grid_point_queries_do_not_shift_by_one_step()
    {
        SampleGrid source = new(120, 80, 5);

        Assert.Equal(source, SampleGrid.Covering(source.JdStart + 1e-9, source.JdEnd - 1e-9, 120));
        Assert.Equal(2, SampleGrid.Covering(source.JdStart, source.JdStart, 120).Count);
        Assert.Throws<ArgumentException>(() => SampleGrid.Covering(2, 1, 120));
    }

    [Fact]
    public void Segment_encoding_is_little_endian_and_round_trips()
    {
        double[] values = [1.0, -0.0, double.Epsilon, Math.PI, -4.227e1, 1e300];

        Assert.Equal([0, 0, 0, 0, 0, 0, 0xF0, 0x3F], SegmentEncoder.ToBytes(values)[..8]);
        Assert.Equal(values, SegmentEncoder.FromBase64(SegmentEncoder.ToBase64(values)));
        Assert.Throws<ArgumentException>(() => SegmentEncoder.FromBytes(new byte[7]));
    }
}
