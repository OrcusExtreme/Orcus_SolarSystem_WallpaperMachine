using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

namespace OrcusSolarSystemWallpaperMachine.Data.Repositories;

public sealed class FetchAuditRepository(SystemDatabase db) : IFetchAuditLog
{
    public long Append(FetchAuditEntry e) => db.Use(c => c.Scalar<long>(
        """
        INSERT INTO cache.fetch_audit_log(started_utc, finished_utc, body_id, endpoint, request_params, attempt, http_status,
            outcome, error_code, error_detail, api_version, rows_parsed, bytes_received, duration_ms, payload_sha256)
        VALUES ($started, $finished, $body, $endpoint, $params, $attempt, $status, $outcome, $code, $detail, $version, $rows,
            $bytes, $duration, $sha)
        RETURNING run_id
        """,
        ("$started", e.StartedUtc.ToDbUtc()), ("$finished", e.FinishedUtc.ToDbUtc()), ("$body", e.BodyId),
        ("$endpoint", e.Endpoint), ("$params", e.RequestParams), ("$attempt", e.Attempt), ("$status", e.HttpStatus),
        ("$outcome", e.Outcome), ("$code", e.ErrorCode), ("$detail", e.ErrorDetail), ("$version", e.ApiVersion),
        ("$rows", e.RowsParsed), ("$bytes", e.BytesReceived),
        ("$duration", (long)(e.FinishedUtc - e.StartedUtc).TotalMilliseconds), ("$sha", e.PayloadSha256)));

    public int CountSentBetween(DateTimeOffset fromUtc, DateTimeOffset toUtc) => db.Use(c => c.Scalar<int>(
        "SELECT count(*) FROM cache.fetch_audit_log WHERE started_utc BETWEEN $from AND $to AND outcome NOT LIKE 'skipped\\_%' ESCAPE '\\'",
        ("$from", fromUtc.ToDbUtc()), ("$to", toUtc.ToDbUtc())));
}
