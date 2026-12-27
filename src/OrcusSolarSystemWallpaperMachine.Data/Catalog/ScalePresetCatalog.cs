using System.Text.Json;
using System.Text.Json.Nodes;

namespace OrcusSolarSystemWallpaperMachine.Data.Catalog;

/// <param name="Law">piecewise(매듭표) 또는 power(거듭제곱).</param>
/// <param name="Knots">[태양 거리 AU, 화면 반경 비율]. power면 null.</param>
public sealed record ScalePreset(
    string Id, string NameKo, string NameEn, string Law, double RMaxAu, double? Gamma = null, IReadOnlyList<IReadOnlyList<double>>? Knots = null);

/// <summary>거리 스케일 프리셋(§6.1.3). 곡선 계산은 화면 쪽 <c>scale.js</c>가 하고, 여기서는 표가 규칙에 맞는지만 확인한다.</summary>
public sealed record ScalePresetCatalog(double R0Au, IReadOnlyList<ScalePreset> Presets)
{
    /// <exception cref="InvalidDataException">표가 규칙을 어기거나 해석할 수 없는 경우.</exception>
    public static ScalePresetCatalog Load(string path)
    {
        try
        {
            JsonObject root = JsonNode.Parse(File.ReadAllBytes(path), null, CatalogJson.Document)!.AsObject();
            if (root["schemaVersion"]!.GetValue<int>() != CatalogLoader.SchemaVersion)
                throw new InvalidDataException("스케일 프리셋 파일의 버전이 다릅니다.");
            var catalog = new ScalePresetCatalog(
                root["r0Au"]!.GetValue<double>(), root["presets"].Deserialize<List<ScalePreset>>(CatalogJson.Options)!);
            if (!(catalog.R0Au > 0) || !catalog.Presets.Select(p => p.Id).SequenceEqual(CatalogValidator.Presets))
                throw new InvalidDataException("스케일 프리셋의 목록이나 기준 거리가 올바르지 않습니다.");
            if (catalog.Presets.FirstOrDefault(p => !IsValid(p)) is { } bad)
                throw new InvalidDataException($"스케일 프리셋이 단조 증가 규칙을 어깁니다: {bad.Id}");
            return catalog;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NullReferenceException or FormatException)
        {
            throw new InvalidDataException("스케일 프리셋 파일을 해석할 수 없습니다.", ex);
        }
    }

    /// <summary>0에서 시작해 1에서 끝나고, 거리와 비율이 함께 늘어나야 궤도의 안팎 순서가 뒤집히지 않는다(제약 C1).</summary>
    private static bool IsValid(ScalePreset p)
    {
        if (!(p.RMaxAu > 0))
            return false;
        if (p.Law == "power")
            return p.Gamma is > 0 and <= 1;
        return p.Law == "piecewise" && p.Knots is { Count: >= 2 } k && k.All(x => x.Count == 2)
            && k[0][0] == 0 && k[0][1] == 0 && k[^1][0] == p.RMaxAu && k[^1][1] == 1
            && k.Zip(k.Skip(1)).All(x => x.Second[0] > x.First[0] && x.Second[1] > x.First[1]);
    }
}
