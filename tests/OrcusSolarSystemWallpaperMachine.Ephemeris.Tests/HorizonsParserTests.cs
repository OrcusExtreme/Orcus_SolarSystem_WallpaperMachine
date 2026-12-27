using OrcusSolarSystemWallpaperMachine.CatalogBuilder;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Tests;

/// <summary>T-EPH-005와 요청 빌더.</summary>
public class HorizonsParserTests
{
    private static readonly HorizonsFixture Orcus = Repo.Fixture("grid_orcus");

    [Fact]
    public void Every_captured_response_parses()
    {
        string[] files = [.. Directory.EnumerateFiles(Repo.PathOf("tests", "fixtures", "horizons"), "*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f)).Where(n => !n.StartsWith("error_", StringComparison.Ordinal))];

        Assert.Equal(19, files.Count(f => f.StartsWith("grid_", StringComparison.Ordinal)));
        Assert.Equal(19, files.Count(f => f.StartsWith("golden_", StringComparison.Ordinal)));
        Assert.Equal(9, files.Count(f => f.StartsWith("ladder_", StringComparison.Ordinal)));
        foreach (string file in files)
        {
            if (file.StartsWith("ladder_", StringComparison.Ordinal))
                Assert.All(Repo.Elements(file).Rows, el => Assert.Equal(el.A * (1 - el.E), el.Q!.Value, 6));
            else
                Assert.All(Repo.Vectors(file).Rows, r => Assert.True(r.State.IsFinite));
        }
    }

    [Fact]
    public void Solution_id_comes_from_the_header_source()
    {
        Assert.StartsWith("JPL#", Repo.Vectors("grid_orcus").SolutionId, StringComparison.Ordinal);
        Assert.Contains("Orcus", Repo.Vectors("grid_orcus").TargetName, StringComparison.Ordinal);
        Assert.NotNull(Repo.Vectors("grid_jupiter").SolutionId);
    }

    [Theory]
    [InlineData("error_no_match")]
    [InlineData("error_ambiguous")]
    [InlineData("error_out_of_span")]
    [InlineData("error_bad_center")]
    public void Captured_errors_are_permanent(string name)
    {
        HorizonsFixture fixture = Repo.Fixture(name);

        Error? error = fixture.HttpStatus == 200
            ? HorizonsVectorParser.Parse(fixture.Body, fixture.ToRequest()).Error
            : HorizonsErrorClassifier.FromHttpStatus(fixture.HttpStatus, fixture.Body);

        var horizons = Assert.IsType<HorizonsError>(error);
        Assert.Equal(HorizonsErrorClass.Permanent, horizons.Class);
        Assert.InRange(horizons.Message.Length, 1, 500);
    }

    [Theory]
    [InlineData("AU-D", "KM-S", "units_mismatch")]
    [InlineData("Ecliptic of J2000.0", "ICRF", "frame_mismatch")]
    [InlineData("Sun (10)", "Earth (399)", "center_mismatch")]
    [InlineData("JDTDB", "JDUT", "time_scale_mismatch")]
    [InlineData("\"version\":\"1.", "\"version\":\"2.", "unsupported_api_version")]
    public void Tampered_headers_are_rejected(string from, string to, string code)
    {
        string body = Orcus.Body.Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(Orcus.Body, body);

        AssertInvalid(code, body);
    }

    [Theory]
    [InlineData(2, "NaN", "malformed_row")]
    [InlineData(2, "abc", "malformed_row")]
    [InlineData(5, "Infinity", "malformed_row")]
    [InlineData(2, "2.5E+03", "out_of_range")]
    [InlineData(5, "1.5E+00", "out_of_range")]
    [InlineData(0, "2461400.600000000", "grid_mismatch")]
    public void Tampered_rows_are_rejected(int field, string value, string code) =>
        AssertInvalid(code, EditFirstRow(f => f[field] = value));

    [Fact]
    public void Row_count_must_match_the_grid()
    {
        SampleGrid grid = Orcus.Grid!.Value;
        HorizonsRequest Request(int count) => HorizonsRequestBuilder.Vectors(Orcus.Command, Orcus.Center, grid with { Count = count });

        AssertInvalid("grid_mismatch", Orcus.Body, Request(grid.Count + 1));
        AssertInvalid("grid_mismatch", Orcus.Body, Request(grid.Count - 1));
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"signature\":{\"version\":\"1.2\"}}")]
    [InlineData("{\"signature\":{\"version\":\"1.2\"},\"result\":5}")]
    [InlineData("<html><script>alert(1)</script></html>")]
    public void Malformed_envelopes_are_rejected(string body) => AssertInvalid("bad_envelope", body);

    [Fact]
    public void Oversized_response_is_rejected() => AssertInvalid("response_too_large", new string(' ', 4 * 1024 * 1024 + 1));

    /// <summary>T-SEC-005: 응답에 섞인 제어문자와 긴 문자열이 식별자로 새어 나가지 않는다.</summary>
    [Fact]
    public void Solution_id_is_sanitized()
    {
        string source = Repo.Vectors("grid_orcus").SolutionId!;
        string body = Orcus.Body.Replace("{source: " + source + "}", "{source: <script>\\u0007" + new string('x', 200) + "}", StringComparison.Ordinal);

        string id = HorizonsVectorParser.Parse(body, Orcus.ToRequest()).Value.SolutionId!;

        Assert.Equal(64, id.Length);
        Assert.DoesNotContain(id, char.IsControl);
    }

    [Theory]
    [InlineData("No matches found.", HorizonsErrorClass.Permanent)]
    [InlineData("System temporarily unavailable, try again later", HorizonsErrorClass.Transient)]
    [InlineData("something new", HorizonsErrorClass.Validation)]
    public void Text_errors_are_classified(string text, HorizonsErrorClass expected) =>
        Assert.Equal(expected, HorizonsErrorClassifier.FromText(text).Class);

    [Theory]
    [InlineData(400, HorizonsErrorClass.Permanent)]
    [InlineData(302, HorizonsErrorClass.Validation)]
    [InlineData(407, HorizonsErrorClass.Global)]
    [InlineData(429, HorizonsErrorClass.Transient)]
    [InlineData(503, HorizonsErrorClass.Transient)]
    public void Http_errors_are_classified(int status, HorizonsErrorClass expected) =>
        Assert.Equal(expected, HorizonsErrorClassifier.FromHttpStatus(status, "").Class);

    [Fact]
    public void Request_url_matches_the_plan_example()
    {
        string url = HorizonsRequestBuilder.Vectors("90482;", "500@10", new SampleGrid(120, 82, 31)).Uri.AbsoluteUri;

        Assert.StartsWith("https://ssd.jpl.nasa.gov/api/horizons.api?format=json&COMMAND=%2790482%3B%27&OBJ_DATA=%27NO%27", url, StringComparison.Ordinal);
        foreach (string part in new[]
                 {
                     "EPHEM_TYPE=%27VECTORS%27", "CENTER=%27500%4010%27", "REF_PLANE=%27ECLIPTIC%27", "OUT_UNITS=%27AU-D%27", "VEC_TABLE=%272%27",
                     "VEC_CORR=%27NONE%27", "START_TIME=%27JD%202461385.0%27", "STOP_TIME=%27JD%202464985.0%27", "STEP_SIZE=%27120%20d%27",
                 })
            Assert.Contains(part, url, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0.125, "3%20h")]
    [InlineData(0.0375, "54%20m")]
    [InlineData(365, "365%20d")]
    public void Step_size_uses_the_largest_exact_unit(double step, string expected) =>
        Assert.Contains($"STEP_SIZE=%27{expected}%27", HorizonsRequestBuilder.Vectors("301", "500@399", new SampleGrid(step, 0, 2)).Uri.AbsoluteUri, StringComparison.Ordinal);

    [Theory]
    [InlineData("90482;&CENTER='500@0'")]
    [InlineData("90482'")]
    [InlineData("")]
    [InlineData("1;\n")]
    [InlineData("123456789012345678901234567890123")]
    public void Unsafe_commands_never_reach_the_url(string command) =>
        Assert.Throws<ArgumentException>(() => HorizonsRequestBuilder.VectorsAt(command, "500@10", [2451545.0]));

    [Fact]
    public void Oversized_or_invalid_requests_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HorizonsRequestBuilder.Vectors("10", "500@0", new SampleGrid(1, 0, 2001)));
        Assert.Throws<ArgumentOutOfRangeException>(() => HorizonsRequestBuilder.VectorsAt("10", "500@0", []));
        Assert.Throws<ArgumentException>(() => HorizonsRequestBuilder.VectorsAt("10", "coord@399", [2451545.0]));
        Assert.Throws<ArgumentException>(() => HorizonsRequestBuilder.Vectors("10", "500@0", new SampleGrid(0.00012345, 0, 2)));
    }

    private static void AssertInvalid(string code, string body, HorizonsRequest? request = null)
    {
        var error = Assert.IsType<HorizonsError>(HorizonsVectorParser.Parse(body, request ?? Orcus.ToRequest()).Error);
        Assert.Equal(HorizonsErrorClass.Validation, error.Class);
        Assert.Equal(code, error.Code);
    }

    private static string EditFirstRow(Action<string[]> edit)
    {
        const string marker = "$$SOE\\n"; // JSON 문자열 안의 이스케이프된 줄바꿈
        int start = Orcus.Body.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        int end = Orcus.Body.IndexOf("\\n", start, StringComparison.Ordinal);
        string[] fields = Orcus.Body[start..end].Split(',');
        edit(fields);
        return Orcus.Body[..start] + string.Join(',', fields) + Orcus.Body[end..];
    }
}
