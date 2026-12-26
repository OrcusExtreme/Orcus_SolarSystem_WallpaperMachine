CREATE TABLE ephemeris_samples (
  body_id   TEXT NOT NULL,
  center    TEXT NOT NULL,                 -- 'sun' | 'ssb' | 'earth' | 모행성 body_id
  jd_tdb    REAL NOT NULL,                 -- J2000 정렬 격자
  x REAL NOT NULL, y REAL NOT NULL, z REAL NOT NULL,          -- AU, ECLIPJ2000
  vx REAL NOT NULL, vy REAL NOT NULL, vz REAL NOT NULL,       -- AU/day
  run_id    INTEGER NOT NULL,              -- fetch_audit_log.run_id
  PRIMARY KEY (body_id, center, jd_tdb)
) WITHOUT ROWID;

CREATE TABLE ephemeris_coverage (
  body_id         TEXT NOT NULL,
  center          TEXT NOT NULL,
  jd_start        REAL NOT NULL,
  jd_end          REAL NOT NULL,
  step_days       REAL NOT NULL,
  source          TEXT NOT NULL CHECK (source IN ('horizons')),
  solution_id     TEXT,
  payload_sha256  TEXT NOT NULL,
  etag            TEXT,
  fetched_utc     TEXT NOT NULL,
  expires_utc     TEXT NOT NULL,
  last_access_utc TEXT,
  fetch_state     TEXT NOT NULL DEFAULT 'ok' CHECK (fetch_state IN ('ok','blocked')),
  blocked_until_utc TEXT,
  run_id          INTEGER NOT NULL,
  PRIMARY KEY (body_id, center)
) WITHOUT ROWID;

CREATE INDEX ix_coverage_expires ON ephemeris_coverage(expires_utc);

CREATE TABLE fetch_audit_log (
  run_id         INTEGER PRIMARY KEY AUTOINCREMENT,
  started_utc    TEXT NOT NULL,
  finished_utc   TEXT,
  body_id        TEXT,
  endpoint       TEXT NOT NULL,            -- 'horizons.vectors'
  request_params TEXT NOT NULL,            -- 정규화된 파라미터(JSON). 개인정보 없음
  attempt        INTEGER NOT NULL DEFAULT 1,
  http_status    INTEGER,
  outcome        TEXT NOT NULL CHECK (outcome IN
                   ('ok','not_modified','transient_error','permanent_error','validation_error',
                    'skipped_offline','skipped_metered','skipped_breaker','skipped_policy','cancelled')),
  error_code     TEXT,
  error_detail   TEXT,
  api_version    TEXT,
  rows_parsed    INTEGER,
  bytes_received INTEGER,
  duration_ms    INTEGER,
  payload_sha256 TEXT
);

CREATE INDEX ix_audit_body_time ON fetch_audit_log(body_id, started_utc DESC);
CREATE INDEX ix_audit_outcome   ON fetch_audit_log(outcome, started_utc DESC);
