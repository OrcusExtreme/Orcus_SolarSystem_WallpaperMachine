using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

namespace OrcusSolarSystemWallpaperMachine.Data.Catalog;

/// <summary>
/// 카탈로그 값 검증(§5.6.2). 구조는 <c>contracts/catalog.schema.json</c>과 같은 규칙을 쓰며
/// 두 규칙이 어긋나지 않는지는 테스트가 확인한다.
/// </summary>
public static partial class CatalogValidator
{
    private static readonly HashSet<string> BodyProperties =
    [
        "id", "parent", "kind", "subclass", "tags", "name", "designation", "provisionalDesignation", "ids", "ephemeris", "physical",
        "orbitSummary", "display", "discovery", "moons", "minorMoons", "moonOrbit", "missions", "observations", "i18n", "links",
    ];

    private static readonly HashSet<string> Kinds =
        ["star", "planet", "dwarf_planet", "dwarf_candidate", "moon", "asteroid", "comet", "spacecraft"];

    private static readonly HashSet<string> Classes =
        ["fixed", "planet_inner", "planet_outer", "small_body", "tno", "moon", "spacecraft"];

    public static readonly IReadOnlyList<string> Presets = ["inner", "planets8", "kuiper", "deep"];

    [GeneratedRegex(@"\A[a-z0-9_]{2,40}\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\A#[0-9A-Fa-f]{6}\z")]
    private static partial Regex ColorPattern();

    /// <summary>파일 하나의 모든 항목을 검증한다.</summary>
    /// <param name="reservedIds">덮어쓸 수 없는 id(사용자 파일을 검사할 때의 코어 id 등).</param>
    /// <param name="knownParents">이 파일 밖에서 부모로 지정할 수 있는 id.</param>
    public static IReadOnlyList<string> Validate(
        CatalogFile file, IReadOnlySet<string> reservedIds, IReadOnlySet<string> knownParents)
    {
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (CatalogEntry entry in file.Entries)
        {
            string id = entry.Body.Id ?? "(id 없음)";
            void Require(bool ok, string message)
            {
                if (!ok)
                    errors.Add($"{id}: {message}");
            }

            Require(entry.Body.Id is not null && IdPattern().IsMatch(id), "id는 소문자·숫자·밑줄 2~40자여야 합니다.");
            Require(ids.Add(id), "같은 파일에 id가 중복되었습니다.");
            Require(!reservedIds.Contains(id), "이미 등록된 천체의 id는 덮어쓸 수 없습니다.");
            ValidateBody(entry, Require);
        }

        foreach (CatalogEntry entry in file.Entries)
        {
            if (entry.Body.Parent is { } parent && !ids.Contains(parent) && !knownParents.Contains(parent))
                errors.Add($"{entry.Body.Id}: 부모 천체 '{parent}'를 찾을 수 없습니다.");
        }

        return errors;
    }

    private static void ValidateBody(CatalogEntry entry, Action<bool, string> require)
    {
        CatalogBody body = entry.Body;
        foreach (string property in entry.Raw.Select(p => p.Key).Where(k => !BodyProperties.Contains(k)))
            require(false, $"알 수 없는 속성 '{property}'");
        ValidateStrings(entry.Raw, require);

        require(body.Kind is not null && Kinds.Contains(body.Kind), "kind가 올바르지 않습니다.");
        require(body.Kind == "star" || body.Parent is not null, "parent가 필요합니다.");
        require(body.Parent != body.Id, "자기 자신을 부모로 지정할 수 없습니다.");
        require(!string.IsNullOrWhiteSpace(body.Name?.En) && !string.IsNullOrWhiteSpace(body.Name?.Ko), "name.en과 name.ko가 필요합니다.");
        require((body.Name?.En?.Length ?? 0) <= 80 && (body.Name?.Ko?.Length ?? 0) <= 80, "이름은 80자 이하여야 합니다.");
        require(body.Display?.Color is { } color && ColorPattern().IsMatch(color), "display.color는 #RRGGBB여야 합니다.");
        require(body.Display?.Presets is null || body.Display.Presets.All(Presets.Contains), "display.presets에 알 수 없는 값이 있습니다.");
        foreach (CatalogLink link in body.Links ?? [])
            require(IsSafeLink(link.Url), "링크는 사용자 정보가 없는 https 주소여야 합니다.");

        ValidateEphemeris(body, require);
        ValidatePhysical(body.Physical, require);
    }

    private static void ValidateEphemeris(CatalogBody body, Action<bool, string> require)
    {
        if (body.Ephemeris is not { } eph)
        {
            require(false, "ephemeris가 필요합니다.");
            return;
        }

        require(eph.Class is not null && Classes.Contains(eph.Class), "ephemeris.class가 올바르지 않습니다.");
        require(InRange(eph.SampleStepDays, 1e-4, 3650), "sampleStepDays는 0.0001~3650이어야 합니다.");
        require(InRange(eph.TtlDays, 1e-2, 3650), "ttlDays는 0.01~3650이어야 합니다.");
        if (eph.Horizons is { } horizons)
        {
            require(horizons.Command is { } c && HorizonsRequestBuilder.IsValidCommand(c), "horizons.command에 허용되지 않는 문자가 있습니다.");
            require(horizons.AltCommand is not { } alt || HorizonsRequestBuilder.IsValidCommand(alt), "horizons.altCommand에 허용되지 않는 문자가 있습니다.");
            require(horizons.Center is not { } center || HorizonsRequestBuilder.IsValidCenter(center), "horizons.center는 500@N 형식이어야 합니다.");
        }

        if (eph.FallbackElements is { } el)
            ValidateElements(el, require);

        if (body.Kind == "moon")
            ValidateMoonOrbit(body.MoonOrbit, require);
        else
            require(eph.Horizons is not null || eph.FallbackElements is not null, "horizons 지정자나 궤도요소 중 하나가 필요합니다.");
    }

    private static void ValidateElements(CatalogElements el, Action<bool, string> require)
    {
        require(el.Center is "sun" or "ssb", "요소의 center는 sun 또는 ssb여야 합니다.");
        require(el.Frame is null or "ECLIPJ2000", "요소의 frame은 ECLIPJ2000이어야 합니다.");
        require(el.Model is null or "osculating", "요소의 model은 osculating이어야 합니다.");
        require(InRange(el.E, 0, 10) && el.E < 10, "이심률은 0 이상 10 미만이어야 합니다.");
        // 쌍곡선(e > 1)만 장반경이 음수다.
        require(el.AAu is { } a && double.IsFinite(a) && a != 0 && (a < 0) == (el.E > 1), "장반경의 부호가 이심률과 맞지 않습니다.");
        require(InRange(el.EpochJdTdb, 1e6, 4e6), "epochJdTdb가 범위를 벗어났습니다.");
        require(InRange(el.IDeg, 0, 180) && InRange(el.NodeDeg, -360, 360) && InRange(el.ArgpDeg, -360, 360), "각 요소가 범위를 벗어났습니다.");
        require(el.M0Deg is { } m0 && double.IsFinite(m0), "m0Deg가 필요합니다.");
        require(el.NDegPerDay is { } n && double.IsFinite(n) && n > 0, "nDegPerDay는 양수여야 합니다.");
        require(el.QAu is null || InRange(el.QAu, 1e-6, 1e4), "qAu가 범위를 벗어났습니다.");
        require(el.TpJdTdb is null || double.IsFinite(el.TpJdTdb.Value), "tpJdTdb가 유한하지 않습니다.");
    }

    private static void ValidateMoonOrbit(CatalogMoonOrbit? orbit, Action<bool, string> require)
    {
        if (orbit is null)
        {
            require(false, "위성에는 moonOrbit이 필요합니다.");
            return;
        }

        require(orbit.Mode is "horizons" or "kepler" or "schematic", "moonOrbit.mode가 올바르지 않습니다.");
        require(orbit.RefPlane is null or "ecliptic" or "parent_equator" or "laplace", "moonOrbit.refPlane이 올바르지 않습니다.");
        bool known = orbit.Mode != "schematic";
        require(orbit.AKm is null ? !known : InRange(orbit.AKm, 1, 1e9), "moonOrbit.aKm이 올바르지 않습니다.");
        require(orbit.PeriodD is null ? !known : InRange(orbit.PeriodD, -1e5, 1e5) && orbit.PeriodD != 0, "moonOrbit.periodD가 올바르지 않습니다.");
        require(orbit.E is null || (InRange(orbit.E, 0, 1) && orbit.E < 1), "moonOrbit.e는 0 이상 1 미만이어야 합니다.");
        require(orbit.RefPlane != "laplace" || orbit.RefPole is { RaDeg: not null, DecDeg: not null }, "라플라스면에는 refPole이 필요합니다.");
        foreach (double? angle in new[] { orbit.IncDeg, orbit.NodeDeg, orbit.ArgpDeg, orbit.M0Deg })
            require(angle is null || InRange(angle, -360, 360), "moonOrbit의 각도가 범위를 벗어났습니다.");
    }

    private static void ValidatePhysical(CatalogPhysical? p, Action<bool, string> require)
    {
        if (p is null)
            return;
        foreach ((string name, double? value) in new[]
                 {
                     ("radiusKm", p.RadiusKm), ("massKg", p.MassKg), ("gmKm3S2", p.GmKm3S2), ("surfaceGravityMs2", p.SurfaceGravityMs2),
                     ("densityGcc", p.DensityGcc), ("orbitalPeriodD", p.OrbitalPeriodD),
                 })
            require(value is null || (double.IsFinite(value.Value) && value > 0), $"physical.{name}은 양수여야 합니다.");
        require(p.RotationPeriodH is null || (double.IsFinite(p.RotationPeriodH.Value) && p.RotationPeriodH != 0), "physical.rotationPeriodH가 올바르지 않습니다.");
        require(p.Albedo is null || InRange(p.Albedo, 0, 2), "physical.albedo는 0~2여야 합니다.");
        require(p.Pole is null || (InRange(p.Pole.RaDeg, 0, 360) && InRange(p.Pole.DecDeg, -90, 90)), "physical.pole이 범위를 벗어났습니다.");
    }

    private static void ValidateStrings(JsonNode? node, Action<bool, string> require, string key = "")
    {
        switch (node)
        {
            case JsonObject obj:
                foreach ((string name, JsonNode? child) in obj)
                    ValidateStrings(child, require, name);
                break;
            case JsonArray array:
                foreach (JsonNode? child in array)
                    ValidateStrings(child, require, key);
                break;
            case JsonValue value when value.GetValueKind() == JsonValueKind.String:
                string text = value.GetValue<string>();
                int limit = key == "summary" ? 200 : 2000;
                require(text.Length <= limit, $"'{key}'는 {limit}자 이하여야 합니다.");
                require(!text.Any(char.IsControl), $"'{key}'에 제어문자가 있습니다.");
                break;
        }
    }

    private static bool IsSafeLink(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0;

    private static bool InRange(double? value, double min, double max) => value is { } v && v >= min && v <= max;
}
