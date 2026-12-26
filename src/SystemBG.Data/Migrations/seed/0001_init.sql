-- orbital_elements는 app/0001_init.sql의 정의에서 외래 키만 제거해 SeedSchema가 덧붙인다.
CREATE TABLE seed_meta (
  key   TEXT PRIMARY KEY,
  value TEXT NOT NULL
) WITHOUT ROWID;

CREATE TABLE seed_segments (
  body_id    TEXT NOT NULL,
  center     TEXT NOT NULL,
  jd_start   REAL NOT NULL,
  step_days  REAL NOT NULL,
  n          INTEGER NOT NULL,
  data       BLOB NOT NULL,                -- n × 6 × float64 LE (x,y,z,vx,vy,vz)
  sha256     TEXT NOT NULL,
  solution_id TEXT,
  PRIMARY KEY (body_id, center, jd_start)
) WITHOUT ROWID;
