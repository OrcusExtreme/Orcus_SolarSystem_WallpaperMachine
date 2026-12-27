using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Ephemeris;

namespace OrcusSolarSystemWallpaperMachine.Data.Repositories;

/// <summary>app.db의 천체 목록. 생성 시점의 스냅샷이므로 카탈로그를 다시 임포트하면 <see cref="Reload"/>를 호출한다.</summary>
public sealed class BodyRepository : IBodyDirectory
{
    private readonly SystemDatabase _db;
    private Dictionary<string, BodyDescriptor> _byId = [];

    public BodyRepository(SystemDatabase db)
    {
        _db = db;
        Reload();
    }

    public IReadOnlyList<BodyDescriptor> Bodies { get; private set; } = [];

    public BodyDescriptor? Find(string bodyId) => _byId.GetValueOrDefault(bodyId);

    /// <summary>프리셋(<c>view.preset</c>)에서 처음부터 보이는 천체의 id. 위성은 모행성을 선택해야 보이므로 넣지 않는다.</summary>
    public IReadOnlySet<string> VisibleIn(string preset) => _db.Use(c => c.Query(
        "SELECT body_id FROM bodies WHERE preset_mask & $bit <> 0 AND visible_default = 1 AND kind <> 'moon'",
        r => r.GetString(0),
        ("$bit", CatalogImporter.PresetMask([preset])))).ToHashSet();

    public void Reload()
    {
        Bodies = _db.Use(c => c.Query(
            """
            SELECT b.body_id, b.parent_id, b.kind, b.ephem_class, b.horizons_command, b.horizons_alt_command,
                   b.horizons_center, b.sample_step_days, b.ttl_days,
                   m.ephem_mode, m.a_km, m.e, m.period_d, m.inc_deg, m.node_deg, m.argp_deg, m.m0_deg, m.epoch_jd_tdb,
                   m.ref_plane, coalesce(m.ref_pole_ra_deg, p.pole_ra_deg), coalesce(m.ref_pole_dec_deg, p.pole_dec_deg),
                   b.origin
            FROM bodies b
            LEFT JOIN moons m ON m.body_id = b.body_id
            LEFT JOIN bodies p ON p.body_id = m.parent_id
            ORDER BY b.display_priority, b.body_id
            """,
            r =>
            {
                string? parent = r.StringOrNull(1);
                string kind = r.GetString(2);
                string center = r.GetString(6);
                MoonOrbit? moon = r.IsDBNull(9) ? null : new MoonOrbit(
                    r.GetString(9) switch
                    {
                        "horizons" => MoonMode.Horizons,
                        "kepler" => MoonMode.Kepler,
                        _ => MoonMode.Schematic,
                    },
                    r.DoubleOrNull(10) ?? 0, r.GetDouble(11), r.DoubleOrNull(12) ?? 0,
                    r.GetDouble(13), r.GetDouble(14), r.GetDouble(15), r.GetDouble(16), r.GetDouble(17),
                    r.GetString(18) switch
                    {
                        "ecliptic" => MoonReferencePlane.Ecliptic,
                        "laplace" => MoonReferencePlane.Laplace,
                        _ => MoonReferencePlane.ParentEquator,
                    },
                    r.DoubleOrNull(19), r.DoubleOrNull(20));
                return new BodyDescriptor(
                    r.GetString(0), parent, kind, r.GetString(3), r.StringOrNull(4), r.StringOrNull(5), center,
                    kind == "moon" ? parent ?? "sun" : center == "500@0" ? "ssb" : "sun",
                    r.GetDouble(7), r.GetDouble(8), moon, r.GetString(21) == "user");
            }));
        _byId = Bodies.ToDictionary(b => b.Id);
    }
}
