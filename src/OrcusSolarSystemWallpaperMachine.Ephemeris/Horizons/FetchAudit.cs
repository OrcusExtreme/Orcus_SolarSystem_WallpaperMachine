namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

/// <summary>요청 1회의 감사 기록. 개인정보를 담지 않는다.</summary>
public sealed record FetchAuditEntry(
    DateTimeOffset StartedUtc,
    DateTimeOffset FinishedUtc,
    string? BodyId,
    string Endpoint,
    string RequestParams,
    int Attempt,
    string Outcome,
    int? HttpStatus = null,
    string? ErrorCode = null,
    string? ErrorDetail = null,
    string? ApiVersion = null,
    int? RowsParsed = null,
    long? BytesReceived = null,
    string? PayloadSha256 = null)
{
    /// <summary>실제로 네트워크 요청을 보낸 기록인지 여부. 일일 상한 계산에 쓴다.</summary>
    public bool WasSent => !Outcome.StartsWith("skipped_", StringComparison.Ordinal);
}

public interface IFetchAuditLog
{
    /// <returns>기록의 run_id.</returns>
    long Append(FetchAuditEntry entry);

    /// <summary>
    /// 구간 안에 보낸 요청 수. 끝을 함께 받는 이유: 시계를 뒤로 돌리면 미래 시각의 기록이 남는데,
    /// 이를 세면 일일 상한에 걸려 그 시각이 될 때까지 갱신이 막힌다.
    /// </summary>
    int CountSentBetween(DateTimeOffset fromUtc, DateTimeOffset toUtc);
}

/// <summary>프로세스 수명 동안만 유지되는 감사 로그(도구·테스트용).</summary>
public sealed class InMemoryFetchAuditLog : IFetchAuditLog
{
    private readonly List<FetchAuditEntry> _entries = [];

    public IReadOnlyList<FetchAuditEntry> Entries => _entries;

    public long Append(FetchAuditEntry entry)
    {
        lock (_entries)
        {
            _entries.Add(entry);
            return _entries.Count;
        }
    }

    public int CountSentBetween(DateTimeOffset fromUtc, DateTimeOffset toUtc)
    {
        lock (_entries)
            return _entries.Count(e => e.WasSent && e.StartedUtc >= fromUtc && e.StartedUtc <= toUtc);
    }
}
