using System.Globalization;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

/// <summary>검증된 파라미터로만 만든 요청. 파서는 이 객체를 응답 검증 기준으로 쓴다.</summary>
public sealed record HorizonsRequest(
    string Endpoint,
    IReadOnlyList<KeyValuePair<string, string>> Parameters,
    string CenterCode,
    IReadOnlyList<double> Epochs)
{
    public Uri Uri { get; } = new(
        HorizonsRequestBuilder.ApiUrl + "?format=json&" +
        string.Join('&', Parameters.Select(p => $"{p.Key}={Uri.EscapeDataString($"'{p.Value}'")}")));
}

/// <summary>화이트리스트 파라미터 URL 생성. 사용자 문자열은 정규식 검증을 통과해야 <c>COMMAND</c>에 들어간다.</summary>
public static partial class HorizonsRequestBuilder
{
    public const string ApiUrl = "https://ssd.jpl.nasa.gov/api/horizons.api";
    public const int MaxRows = 2000;

    [GeneratedRegex(@"\A[0-9A-Za-z =;\-]{1,32}\z")]
    private static partial Regex CommandPattern();

    [GeneratedRegex(@"\A500@(\d{1,3})\z")]
    private static partial Regex CenterPattern();

    public static bool IsValidCommand(string command) => CommandPattern().IsMatch(command);

    public static bool IsValidCenter(string center) => CenterPattern().IsMatch(center);

    /// <summary>균일 격자 상태 벡터.</summary>
    public static HorizonsRequest Vectors(string command, string center, SampleGrid grid)
    {
        if (grid.Count is < 2 or > MaxRows)
            throw new ArgumentOutOfRangeException(nameof(grid), grid.Count, $"요청당 행 수는 2~{MaxRows}이어야 합니다.");
        return Build("horizons.vectors", command, center, VectorOptions,
            [.. Enumerable.Range(0, grid.Count).Select(grid.JdAt)],
            new("START_TIME", $"JD {Jd(grid.JdStart)}"),
            new("STOP_TIME", $"JD {Jd(grid.JdEnd)}"),
            new("STEP_SIZE", StepSize(grid.StepDays)));
    }

    /// <summary>임의 시각 목록의 상태 벡터(골든 픽스처용).</summary>
    public static HorizonsRequest VectorsAt(string command, string center, IReadOnlyList<double> jdTdb) =>
        Build("horizons.vectors", command, center, VectorOptions, jdTdb, EpochList(jdTdb));

    /// <summary>임의 시각 목록의 접촉 궤도요소(에포크 사다리용).</summary>
    public static HorizonsRequest ElementsAt(string command, string center, IReadOnlyList<double> jdTdb) =>
        Build("horizons.elements", command, center, ElementOptions, jdTdb, EpochList(jdTdb));

    private static readonly KeyValuePair<string, string>[] VectorOptions =
    [
        new("EPHEM_TYPE", "VECTORS"), new("REF_PLANE", "ECLIPTIC"), new("REF_SYSTEM", "ICRF"), new("OUT_UNITS", "AU-D"),
        new("VEC_TABLE", "2"), new("VEC_CORR", "NONE"), new("VEC_LABELS", "NO"), new("CSV_FORMAT", "YES"),
    ];

    private static readonly KeyValuePair<string, string>[] ElementOptions =
    [
        new("EPHEM_TYPE", "ELEMENTS"), new("REF_PLANE", "ECLIPTIC"), new("REF_SYSTEM", "ICRF"), new("OUT_UNITS", "AU-D"),
        new("CSV_FORMAT", "YES"),
    ];

    private static HorizonsRequest Build(
        string endpoint,
        string command,
        string center,
        KeyValuePair<string, string>[] options,
        IReadOnlyList<double> epochs,
        params KeyValuePair<string, string>[] time)
    {
        if (!IsValidCommand(command))
            throw new ArgumentException($"허용되지 않는 COMMAND입니다: '{command}'", nameof(command));
        Match m = CenterPattern().Match(center);
        if (!m.Success)
            throw new ArgumentException($"허용되지 않는 CENTER입니다: '{center}'", nameof(center));

        return new HorizonsRequest(
            endpoint,
            [
                new("COMMAND", command), new("OBJ_DATA", "NO"), new("MAKE_EPHEM", "YES"), new("CENTER", center),
                .. options, .. time,
            ],
            m.Groups[1].Value,
            epochs);
    }

    private static KeyValuePair<string, string>[] EpochList(IReadOnlyList<double> jdTdb)
    {
        if (jdTdb.Count is 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(jdTdb), jdTdb.Count, "시각 목록은 1~100개여야 합니다.");
        return [new("TLIST", string.Join(' ', jdTdb.Select(Jd))), new("TLIST_TYPE", "JD"), new("TIME_TYPE", "TDB")];
    }

    private static string Jd(double jd) => jd.ToString("0.0########", CultureInfo.InvariantCulture);

    private static string StepSize(double days)
    {
        foreach ((double unit, string suffix) in new[] { (1.0, "d"), (24.0, "h"), (1440.0, "m") })
        {
            double n = days * unit;
            double rounded = Math.Round(n);
            if (rounded >= 1 && Math.Abs(n - rounded) < 1e-9 * rounded)
                return $"{rounded.ToString("0", CultureInfo.InvariantCulture)} {suffix}";
        }

        throw new ArgumentException($"분 단위로 나누어떨어지지 않는 격자 간격입니다: {days}일", nameof(days));
    }
}
