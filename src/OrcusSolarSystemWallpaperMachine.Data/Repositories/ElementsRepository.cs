using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

namespace OrcusSolarSystemWallpaperMachine.Data.Repositories;

/// <summary>seed의 에포크 사다리와 app의 예비·사용자 요소를 합쳐 조회한다.</summary>
public sealed class ElementsRepository(SystemDatabase db) : IElementsSource
{
    public IReadOnlyList<OrbitalElements> GetElements(string bodyId) => db.Use(c => c.Query(
        """
        SELECT center, epoch_jd_tdb, a_au, e, i_deg, node_deg, argp_deg, m0_deg, n_deg_per_day, q_au, tp_jd_tdb
        FROM v_orbital_elements WHERE body_id = $body AND model = 'osculating' ORDER BY epoch_jd_tdb
        """,
        r => new OrbitalElements(
            r.GetString(0) switch
            {
                "sun" => ElementCenter.Sun,
                "ssb" => ElementCenter.Ssb,
                _ => ElementCenter.Parent,
            },
            ElementModel.Osculating,
            r.GetDouble(1), r.GetDouble(2), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6), r.GetDouble(7),
            r.GetDouble(8), r.DoubleOrNull(9), r.DoubleOrNull(10)),
        ("$body", bodyId)));

    internal static void Insert(SqliteConnection connection, string bodyId, in OrbitalElements el, string source, string? solutionId) =>
        connection.Execute(
            """
            INSERT INTO orbital_elements(body_id, center, epoch_jd_tdb, model, a_au, e, i_deg, node_deg, argp_deg,
                                         m0_deg, n_deg_per_day, q_au, tp_jd_tdb, source, solution_id)
            VALUES ($body, $center, $epoch, 'osculating', $a, $e, $i, $node, $argp, $m0, $n, $q, $tp, $source, $solution)
            """,
            ("$body", bodyId),
            ("$center", el.Center switch { ElementCenter.Sun => "sun", ElementCenter.Ssb => "ssb", _ => "parent" }),
            ("$epoch", el.EpochJdTdb), ("$a", el.A), ("$e", el.E), ("$i", el.IDeg), ("$node", el.NodeDeg), ("$argp", el.ArgpDeg),
            ("$m0", el.M0Deg), ("$n", el.NDegPerDay), ("$q", el.Q), ("$tp", el.TpJdTdb),
            ("$source", source), ("$solution", solutionId));
}
