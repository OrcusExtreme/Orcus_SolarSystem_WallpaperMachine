using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

/// <param name="SolutionId">궤도해 식별자. 소천체는 "JPL#61", 행성은 "DE441"처럼 헤더의 출처 표기를 쓴다.</param>
public sealed record HorizonsTable<TRow>(
    IReadOnlyList<TRow> Rows,
    string TargetName,
    string? SolutionId,
    string ApiVersion,
    string PayloadSha256);

public readonly record struct VectorRow(double JdTdb, StateVector State);

public static class HorizonsVectorParser
{
    public static Result<HorizonsTable<VectorRow>> Parse(string json, HorizonsRequest request) =>
        HorizonsResponse.Parse<VectorRow>(json, request, minFields: 8, f =>
        {
            var state = new StateVector(f[2], f[3], f[4], f[5], f[6], f[7]);
            return state.Radius < 2000 && state.Speed < 1
                ? new VectorRow(f[0], state)
                : new HorizonsError(HorizonsErrorClass.Validation, "out_of_range", "상태 벡터가 허용 범위를 벗어났습니다.");
        });

    /// <summary>격자 요청의 결과를 세그먼트로 바꾼다. 시각은 파싱값이 아니라 격자 정의를 쓴다.</summary>
    public static SampleSegment ToSegment(this HorizonsTable<VectorRow> table, string bodyId, string center, SampleGrid grid)
    {
        if (table.Rows.Count != grid.Count)
            throw new ArgumentException("격자와 행 수가 다릅니다.", nameof(grid));
        var data = new double[grid.Count * 6];
        for (int i = 0; i < grid.Count; i++)
            table.Rows[i].State.CopyTo(data.AsSpan(i * 6));
        return new SampleSegment(bodyId, center, grid.JdStart, grid.StepDays, grid.Count, data,
            EphemerisSource.Horizons, AccuracyClass.Precise, table.SolutionId);
    }
}

public static class HorizonsElementsParser
{
    /// <summary>출력 열: JDTDB, 날짜, EC, QR, IN, OM, W, Tp, N, MA, TA, A, AD, PR.</summary>
    public static Result<HorizonsTable<OrbitalElements>> Parse(string json, HorizonsRequest request)
    {
        ElementCenter center = request.CenterCode switch
        {
            "10" => ElementCenter.Sun,
            "0" => ElementCenter.Ssb,
            _ => ElementCenter.Parent,
        };
        return HorizonsResponse.Parse<OrbitalElements>(json, request, minFields: 14, f =>
            f[2] >= 0 && f[11] != 0 && f[8] > 0
                ? new OrbitalElements(center, ElementModel.Osculating, f[0],
                    A: f[11], E: f[2], IDeg: f[4], NodeDeg: f[5], ArgpDeg: f[6], M0Deg: f[9], NDegPerDay: f[8],
                    Q: f[3], TpJdTdb: f[7])
                : new HorizonsError(HorizonsErrorClass.Validation, "out_of_range", "궤도요소가 허용 범위를 벗어났습니다."));
    }
}

/// <summary>VECTORS·ELEMENTS 공통: 봉투, 헤더, CSV 본문 검증.</summary>
internal static partial class HorizonsResponse
{
    public const int MaxBytes = 4 * 1024 * 1024;
    private const double JdTolerance = 1e-6;

    [GeneratedRegex(@"^Output units\s*:\s*AU-D\b", RegexOptions.Multiline)]
    private static partial Regex UnitsPattern();

    [GeneratedRegex(@"^Reference frame\s*:\s*Ecliptic of J2000", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex FramePattern();

    [GeneratedRegex(@"^Center body name\s*:.*\((\d+)\)", RegexOptions.Multiline)]
    private static partial Regex CenterPattern();

    [GeneratedRegex(@"^Target body name\s*:\s*(.+?)\s*(?:\{source:\s*([^}]+)\}|$)", RegexOptions.Multiline)]
    private static partial Regex TargetPattern();

    [GeneratedRegex(@"Soln\.date:\s*(\S+)")]
    private static partial Regex SolutionDatePattern();

    public static Result<HorizonsTable<TRow>> Parse<TRow>(
        string json,
        HorizonsRequest request,
        int minFields,
        Func<double[], Result<TRow>> toRow)
    {
        if (json.Length > MaxBytes)
            return Invalid("response_too_large", "응답이 4MB를 넘습니다.");
        if (ReadEnvelope(json) is var envelope && !envelope.IsOk)
            return envelope.Error;
        (string version, string text) = envelope.Value;

        int soe = text.IndexOf("$$SOE", StringComparison.Ordinal);
        int eoe = text.IndexOf("$$EOE", StringComparison.Ordinal);
        if (soe < 0 || eoe < soe)
            return HorizonsErrorClassifier.FromText(text);

        string header = text[..soe].Replace("\r", "", StringComparison.Ordinal);
        if (!UnitsPattern().IsMatch(header))
            return Invalid("units_mismatch", "출력 단위가 AU-D가 아닙니다.");
        if (!FramePattern().IsMatch(header))
            return Invalid("frame_mismatch", "기준면이 J2000 황도가 아닙니다.");
        if (!header.Contains("JDTDB", StringComparison.Ordinal))
            return Invalid("time_scale_mismatch", "시간축이 TDB가 아닙니다.");
        if (CenterPattern().Match(header) is var center && center.Groups[1].Value != request.CenterCode)
            return Invalid("center_mismatch", $"중심이 요청({request.CenterCode})과 다릅니다.");

        var rows = new List<TRow>(request.Epochs.Count);
        foreach (ReadOnlySpan<char> raw in text.AsSpan(soe + 5, eoe - soe - 5).EnumerateLines())
        {
            ReadOnlySpan<char> line = raw.Trim();
            if (line.IsEmpty)
                continue;
            if (rows.Count == request.Epochs.Count)
                return Invalid("grid_mismatch", "요청보다 많은 행을 받았습니다.");
            if (!TryReadFields(line.ToString(), minFields, out double[] fields))
                return Invalid("malformed_row", $"{rows.Count + 1}번째 행을 읽을 수 없습니다.");
            if (Math.Abs(fields[0] - request.Epochs[rows.Count]) > JdTolerance)
                return Invalid("grid_mismatch", $"{rows.Count + 1}번째 행의 시각이 요청과 다릅니다.");
            Result<TRow> row = toRow(fields);
            if (!row.IsOk)
                return row.Error;
            rows.Add(row.Value);
        }

        if (rows.Count != request.Epochs.Count)
            return Invalid("grid_mismatch", $"행 수가 {request.Epochs.Count}이 아니라 {rows.Count}입니다.");

        Match target = TargetPattern().Match(header);
        // 현재 API는 Soln.date 대신 "{source: JPL#61}"로 궤도해를 알려 준다. 둘 다 받아들인다.
        string solution = SolutionDatePattern().Match(header) is { Success: true } date ? date.Groups[1].Value : target.Groups[2].Value;
        string payload = text[soe..eoe];
        return new HorizonsTable<TRow>(
            rows,
            Clean(target.Groups[1].Value),
            Clean(solution) is { Length: > 0 } id ? id : null,
            version,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(payload))));
    }

    private static Result<(string Version, string Text)> ReadEnvelope(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Invalid("bad_envelope", "JSON 객체가 아닙니다.");
            if (root.TryGetProperty("error", out JsonElement error))
                return HorizonsErrorClassifier.FromText(error.ToString(), HorizonsErrorClass.Permanent);
            if (!root.TryGetProperty("signature", out JsonElement signature) ||
                !signature.TryGetProperty("version", out JsonElement version) ||
                version.GetString() is not { } v || v.Split('.')[0] != "1")
                return Invalid("unsupported_api_version", "지원하는 API 메이저 버전(1)이 아닙니다.");
            if (!root.TryGetProperty("result", out JsonElement result) || result.GetString() is not { } text)
                return Invalid("bad_envelope", "result가 없습니다.");
            return (Clean(v), text);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return Invalid("bad_envelope", "JSON을 해석할 수 없습니다.");
        }
    }

    /// <summary>두 번째 열(달력 날짜)은 건너뛰고 NaN으로 채운다.</summary>
    private static bool TryReadFields(string line, int minFields, out double[] fields)
    {
        string[] parts = line.Split(',');
        fields = new double[minFields];
        if (parts.Length < minFields)
            return false;
        for (int i = 0; i < minFields; i++)
        {
            if (i == 1)
                fields[i] = double.NaN;
            else if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out fields[i]) ||
                     !double.IsFinite(fields[i]))
                return false;
        }

        return true;
    }

    private static string Clean(string s)
    {
        string clean = string.Concat(s.Where(c => !char.IsControl(c))).Trim();
        return clean.Length <= 64 ? clean : clean[..64];
    }

    private static HorizonsError Invalid(string code, string message) =>
        new(HorizonsErrorClass.Validation, code, message);
}
