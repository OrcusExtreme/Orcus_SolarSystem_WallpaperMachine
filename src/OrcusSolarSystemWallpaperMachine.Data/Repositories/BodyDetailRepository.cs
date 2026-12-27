using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;

namespace OrcusSolarSystemWallpaperMachine.Data.Repositories;

/// <summary>물리 제원. 출처를 확보하지 못한 값은 null이다. 자전축은 J2000 적도 좌표(ICRF)다.</summary>
public sealed record BodyPhysical(
    double? RadiusKm, double? MassKg, double? GmKm3S2, double? SurfaceGravityMs2, double? DensityGcc, double? RotationPeriodH, double? Albedo,
    double? PoleRaDeg, double? PoleDecDeg);

public sealed record BodyDiscovery(int Year, string? By);

/// <param name="Mode">horizons, kepler, schematic. schematic이면 위치 자료가 없고 <paramref name="AKm"/>와 <paramref name="PeriodD"/>도 비어 있을 수 있다.</param>
public sealed record MoonDetail(string Mode, double? AKm, double? PeriodD);

/// <summary>한 언어로 쓴 설명.</summary>
public sealed record BodyText(string ClassLabel, string? Summary, IReadOnlyList<string> Badges);

/// <summary>화면에 보여 줄 천체 정보.</summary>
/// <param name="En">영어 설명. 나머지 글은 한국어다.</param>
/// <param name="ShowOnMain">위성을 고르지 않아도 본 화면에 표시한다.</param>
public sealed record BodyDetail(
    string Id, string? ParentId, string Kind, string NameKo, string NameEn, string? Designation, string ClassLabel, string? Summary,
    IReadOnlyList<string> Badges, string Color, IReadOnlyList<string> Presets, bool ShowOnMain, bool SurfaceIsArtistic,
    BodyPhysical Physical, BodyDiscovery? Discovery, MoonDetail? Moon, BodyText En);

public sealed class BodyDetailRepository(SystemDatabase db)
{
    /// <summary>표시 순서대로 돌려준다. 기본으로 숨긴 천체는 넣지 않는다.</summary>
    public IReadOnlyList<BodyDetail> All() => db.Use(c => c.Query(
        """
        SELECT b.body_id, b.parent_id, b.kind, b.name_ko, b.name_en, b.designation, b.color_hex, b.preset_mask, b.surface_is_artistic,
               b.radius_km, b.mass_kg, b.gm_km3_s2, b.surface_gravity_ms2, b.density_gcc, b.rotation_period_h, b.albedo,
               b.discovered_year, b.discovered_by, b.meta_json, m.ephem_mode, m.a_km, m.period_d, coalesce(m.show_on_main, 0),
               b.pole_ra_deg, b.pole_dec_deg
        FROM bodies b LEFT JOIN moons m ON m.body_id = b.body_id
        WHERE b.visible_default = 1 ORDER BY b.display_priority, b.body_id
        """,
        r =>
        {
            string kind = r.GetString(2);
            JsonNode? texts = JsonNode.Parse(r.GetString(18))?["i18n"];
            BodyText ko = Text(texts?["ko"], KindLabel(kind));
            int mask = r.GetInt32(7);
            return new BodyDetail(
                r.GetString(0), r.StringOrNull(1), kind, r.GetString(3), r.GetString(4), r.StringOrNull(5),
                ko.ClassLabel, ko.Summary, ko.Badges,
                r.GetString(6), [.. CatalogValidator.Presets.Where((_, i) => (mask & (1 << i)) != 0)], r.GetInt32(22) != 0, r.GetInt32(8) != 0,
                new BodyPhysical(
                    r.DoubleOrNull(9), r.DoubleOrNull(10), r.DoubleOrNull(11), r.DoubleOrNull(12), r.DoubleOrNull(13), r.DoubleOrNull(14), r.DoubleOrNull(15),
                    r.DoubleOrNull(23), r.DoubleOrNull(24)),
                r.IsDBNull(16) ? null : new BodyDiscovery(r.GetInt32(16), r.StringOrNull(17)),
                r.StringOrNull(19) is { } mode ? new MoonDetail(mode, r.DoubleOrNull(20), r.DoubleOrNull(21)) : null,
                Text(texts?["en"], KindLabelEn(kind)));
        }));

    private static BodyText Text(JsonNode? text, string kindLabel) => new(
        text?["classLabel"]?.GetValue<string>() ?? kindLabel, text?["summary"]?.GetValue<string>(),
        text?["badges"] is JsonArray badges ? [.. badges.Select(b => b!.GetValue<string>())] : []);

    private static string KindLabelEn(string kind) => kind switch
    {
        "star" => "Star",
        "planet" => "Planet",
        "dwarf_planet" => "Dwarf planet",
        "dwarf_candidate" => "Dwarf planet candidate",
        "moon" => "Moon",
        "asteroid" => "Asteroid",
        "comet" => "Comet",
        "spacecraft" => "Spacecraft",
        _ => kind,
    };

    private static string KindLabel(string kind) => kind switch
    {
        "star" => "항성",
        "planet" => "행성",
        "dwarf_planet" => "왜소행성",
        "dwarf_candidate" => "왜소행성 후보",
        "moon" => "위성",
        "asteroid" => "소행성",
        "comet" => "혜성",
        "spacecraft" => "탐사선",
        _ => kind,
    };
}
