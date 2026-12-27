using System.Text.Json;
using System.Text.Json.Nodes;

namespace OrcusSolarSystemWallpaperMachine.Data.Catalog;

/// <param name="Ko">출처를 확인하지 못한 이름은 null. 화면에서는 라틴명만 보여 준다.</param>
public sealed record ConstellationName(string La, string? Ko);

/// <summary>B1875.0 적경 [h]의 반열린 구간 [RaFrom, RaTo)과 적위 하한 [deg].</summary>
public sealed record ConstellationBoundary(double RaFromH, double RaToH, double DecFromDeg, string Abbreviation);

/// <summary>
/// IAU 별자리 88개의 이름과 경계(Roman 1987). 위에서부터 처음 맞는 구간이 답이므로 순서에 의미가 있다.
/// 위치로 별자리를 찾는 계산은 화면 쪽 <c>astro</c> 모듈이 맡는다(§5.7).
/// </summary>
public sealed record ConstellationCatalog(
    IReadOnlyDictionary<string, ConstellationName> Names, IReadOnlyList<ConstellationBoundary> Boundaries)
{
    public const string Epoch = "B1875.0";

    /// <exception cref="InvalidDataException">파일이 올바르지 않은 경우.</exception>
    public static ConstellationCatalog Load(string path)
    {
        try
        {
            JsonObject root = JsonNode.Parse(File.ReadAllBytes(path), null, CatalogJson.Document)!.AsObject();
            if (root["schemaVersion"]!.GetValue<int>() != CatalogLoader.SchemaVersion || root["epoch"]!.GetValue<string>() != Epoch)
                throw new InvalidDataException("별자리 파일의 버전이나 기준 시점이 다릅니다.");
            var catalog = new ConstellationCatalog(
                root["names"]!.AsObject().ToDictionary(n => n.Key, n => n.Value.Deserialize<ConstellationName>(CatalogJson.Options)!),
                [.. root["boundaries"]!.AsArray().Select(b => new ConstellationBoundary(
                    b![0]!.GetValue<double>(), b[1]!.GetValue<double>(), b[2]!.GetValue<double>(), b[3]!.GetValue<string>()))]);
            catalog.Validate();
            return catalog;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NullReferenceException or FormatException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("별자리 파일을 해석할 수 없습니다.", ex);
        }
    }

    private void Validate()
    {
        bool ok = Names.Values.All(n => !string.IsNullOrWhiteSpace(n.La)) &&
            Boundaries.All(b => b.RaFromH >= 0 && b.RaFromH < b.RaToH && b.RaToH <= 24 && b.DecFromDeg is >= -90 and <= 90) &&
            Names.Keys.ToHashSet().SetEquals(Boundaries.Select(b => b.Abbreviation)) &&
            // 마지막 구간이 남은 하늘을 모두 덮어야 어느 방향이든 답이 나온다.
            Boundaries[^1] is { RaFromH: 0, RaToH: 24, DecFromDeg: -90 };
        if (!ok)
            throw new InvalidDataException("별자리 이름과 경계가 서로 맞지 않습니다.");
    }
}
