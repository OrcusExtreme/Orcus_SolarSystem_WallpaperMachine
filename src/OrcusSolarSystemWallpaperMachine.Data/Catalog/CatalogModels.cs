using System.Text.Json;
using System.Text.Json.Nodes;

namespace OrcusSolarSystemWallpaperMachine.Data.Catalog;

public sealed record LocalizedText(string? En, string? Ko);

public sealed record CatalogIds(int? Naif, int? Mpc);

public sealed record CatalogHorizons(string? Command, string? AltCommand, string? Center);

/// <summary>단일 에포크 예비 요소. 시드의 에포크 사다리를 쓸 수 없을 때 사용한다.</summary>
public sealed record CatalogElements(
    string? Center, string? Frame, string? Model, double? EpochJdTdb, double? AAu, double? E, double? IDeg, double? NodeDeg,
    double? ArgpDeg, double? M0Deg, double? NDegPerDay, double? QAu, double? TpJdTdb, string? Source, string? SolutionId);

public sealed record CatalogEphemeris(
    string? Class, CatalogHorizons? Horizons, double? SampleStepDays, double? TtlDays, string? ElementsRef, CatalogElements? FallbackElements);

public sealed record CatalogMoonOrbit(
    string? Mode, double? AKm, double? E, double? PeriodD, double? IncDeg, double? NodeDeg, double? ArgpDeg, double? M0Deg,
    double? EpochJdTdb, string? RefPlane, CatalogPole? RefPole, string? Source);

public sealed record CatalogPole(double? RaDeg, double? DecDeg);

public sealed record CatalogTemperature(double? Min, double? Mean, double? Max);

public sealed record CatalogPhysical(
    double? RadiusKm, double? MassKg, double? GmKm3S2, double? SurfaceGravityMs2, double? DensityGcc, double? RotationPeriodH,
    double? OrbitalPeriodD, double? AxialTiltDeg, CatalogPole? Pole, double? Albedo, CatalogTemperature? TempK);

public sealed record CatalogDisplay(
    string? Color, string? TextureKey, string? RingKey, bool? SurfaceIsArtistic, IReadOnlyList<string>? Presets, int? Priority,
    bool? ShowOnMain, bool? ShowWhenSelected);

public sealed record CatalogDiscovery(int? Year, string? By);

public sealed record CatalogLink(string? Id, string? Url);

/// <summary>카탈로그 JSON의 천체 1개. 누락 여부는 <see cref="CatalogValidator"/>가 판단하므로 전부 null을 허용한다.</summary>
public sealed record CatalogBody(
    string? Id, string? Parent, string? Kind, string? Subclass, LocalizedText? Name, string? Designation, CatalogIds? Ids,
    CatalogEphemeris? Ephemeris, CatalogMoonOrbit? MoonOrbit, CatalogPhysical? Physical, CatalogDisplay? Display,
    CatalogDiscovery? Discovery, IReadOnlyList<CatalogLink>? Links);

/// <param name="Raw">원본 JSON. DB 열로 옮기지 않는 서술·링크를 meta_json에 보존하는 데 쓴다.</param>
public sealed record CatalogEntry(CatalogBody Body, JsonObject Raw);

public sealed record CatalogFile(int CatalogVersion, string Sha256, IReadOnlyList<CatalogEntry> Entries);

internal static class CatalogJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 16,
    };

    public static readonly JsonDocumentOptions Document = new() { MaxDepth = 16, AllowDuplicateProperties = false };
}
