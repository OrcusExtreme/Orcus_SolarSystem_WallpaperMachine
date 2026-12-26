namespace SystemBG.Data.Repositories;

/// <summary>천체 하나를 찾아간 탐사 임무의 사건.</summary>
/// <param name="Status">출처로 확인하지 못했으면 null.</param>
/// <param name="EventDate">UTC 날짜. 일자를 확정하지 못했으면 <c>YYYY-MM</c> 또는 <c>YYYY</c>.</param>
public sealed record MissionVisit(
    string MissionId, string NameEn, string NameKo, string? Agency, string? LaunchDate, string? Status, string EventType, string EventDate);

public sealed class MissionRepository(SystemDatabase db)
{
    /// <summary>오래된 사건부터 돌려준다.</summary>
    public IReadOnlyList<MissionVisit> ForBody(string bodyId) => db.Use(c => c.Query(
        """
        SELECT m.mission_id, m.name_en, m.name_ko, m.agency, m.launch_date, m.status, e.event_type, e.event_date
        FROM body_missions e JOIN missions m ON m.mission_id = e.mission_id
        WHERE e.body_id = $body ORDER BY e.event_date, m.mission_id
        """,
        r => new MissionVisit(
            r.GetString(0), r.GetString(1), r.GetString(2), r.StringOrNull(3), r.StringOrNull(4), r.StringOrNull(5), r.GetString(6), r.GetString(7)),
        ("$body", bodyId)));
}
