namespace OrcusSolarSystemWallpaperMachine.Data.Repositories;

/// <summary>천체 하나를 찾아간 탐사 임무의 사건.</summary>
/// <param name="Status">출처로 확인하지 못했으면 null.</param>
/// <param name="EventDate">UTC 날짜. 일자를 확정하지 못했으면 <c>YYYY-MM</c> 또는 <c>YYYY</c>.</param>
/// <param name="LinkId">임무 소개 쪽을 여는 이름. 없으면 null.</param>
public sealed record MissionVisit(
    string MissionId, string NameEn, string NameKo, string? Agency, string? LaunchDate, string? Status, string EventType, string EventDate, string? LinkId);

public static class MissionLinks
{
    /// <summary>임무 링크의 이름은 이 뒤에 임무 ID를 붙인다.</summary>
    public const string Prefix = "mission.";
}

public sealed class MissionRepository(SystemDatabase db)
{
    /// <summary>오래된 사건부터 돌려준다.</summary>
    public IReadOnlyList<MissionVisit> ForBody(string bodyId) => db.Use(c => c.Query(
        """
        SELECT m.mission_id, m.name_en, m.name_ko, m.agency, m.launch_date, m.status, e.event_type, e.event_date, m.link_id
        FROM body_missions e JOIN missions m ON m.mission_id = e.mission_id
        WHERE e.body_id = $body ORDER BY e.event_date, m.mission_id
        """,
        r => new MissionVisit(
            r.GetString(0), r.GetString(1), r.GetString(2), r.StringOrNull(3), r.StringOrNull(4), r.StringOrNull(5), r.GetString(6), r.GetString(7),
            r.StringOrNull(8)),
        ("$body", bodyId)));

    /// <summary>링크 이름에 해당하는 주소. 검사는 <see cref="Catalog.LinkAllowlist"/>가 한다.</summary>
    public string? LinkOf(string linkId) => db.Use(c => c.Scalar<string>(
        "SELECT json_extract(meta_json, '$.link') FROM missions WHERE link_id = $id", ("$id", linkId)));
}
