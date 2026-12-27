CREATE TABLE schema_migrations (
  version      INTEGER PRIMARY KEY,
  name         TEXT    NOT NULL,
  checksum     TEXT    NOT NULL,          -- 스크립트 SHA-256(LF 기준)
  applied_utc  TEXT    NOT NULL
);

CREATE TABLE bodies (
  body_id              TEXT PRIMARY KEY,
  parent_id            TEXT REFERENCES bodies(body_id) ON DELETE CASCADE,
  kind                 TEXT NOT NULL CHECK (kind IN
                         ('star','planet','dwarf_planet','dwarf_candidate','moon','asteroid','comet','spacecraft')),
  subclass             TEXT,
  name_en              TEXT NOT NULL,
  name_ko              TEXT NOT NULL,
  designation          TEXT,
  mpc_number           INTEGER,
  naif_id              INTEGER,
  horizons_command     TEXT,
  horizons_alt_command TEXT,
  horizons_center      TEXT NOT NULL DEFAULT '500@10',
  ephem_class          TEXT NOT NULL CHECK (ephem_class IN
                         ('fixed','planet_inner','planet_outer','small_body','tno','moon','spacecraft')),
  sample_step_days     REAL NOT NULL CHECK (sample_step_days > 0),
  ttl_days             REAL NOT NULL CHECK (ttl_days > 0),
  -- 물리 제원(미상은 NULL)
  radius_km            REAL CHECK (radius_km IS NULL OR radius_km > 0),
  mass_kg              REAL,
  gm_km3_s2            REAL,
  surface_gravity_ms2  REAL,
  density_gcc          REAL,
  rotation_period_h    REAL,                                  -- 음수 = 역행
  orbital_period_d     REAL,
  axial_tilt_deg       REAL,
  pole_ra_deg          REAL,
  pole_dec_deg         REAL,
  albedo               REAL,
  temp_k_min           REAL, temp_k_mean REAL, temp_k_max REAL,
  -- 표시
  color_hex            TEXT NOT NULL CHECK (color_hex GLOB '#[0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f][0-9A-Fa-f]'),
  texture_key          TEXT,
  ring_key             TEXT,
  surface_is_artistic  INTEGER NOT NULL DEFAULT 0,
  preset_mask          INTEGER NOT NULL DEFAULT 15,           -- 비트: 1 inner, 2 planets8, 4 kuiper, 8 deep
  display_priority     INTEGER NOT NULL DEFAULT 100,
  visible_default      INTEGER NOT NULL DEFAULT 1,
  -- 발견·서술
  discovered_year      INTEGER,
  discovered_by        TEXT,
  meta_json            TEXT NOT NULL DEFAULT '{}' CHECK (json_valid(meta_json)),
  -- 출처
  origin               TEXT NOT NULL DEFAULT 'core' CHECK (origin IN ('core','user')),
  source_file          TEXT,
  content_hash         TEXT,
  catalog_version      INTEGER NOT NULL,
  updated_utc          TEXT NOT NULL
) WITHOUT ROWID;

CREATE INDEX ix_bodies_parent ON bodies(parent_id);
CREATE INDEX ix_bodies_kind   ON bodies(kind, display_priority);
CREATE UNIQUE INDEX ux_bodies_mpc  ON bodies(mpc_number) WHERE mpc_number IS NOT NULL;

-- kind='moon' 천체의 모행성 중심 궤도(1:1).
-- 계획서 §9.2.1과 다른 점: 궤도가 미확정인 위성(schematic)은 a_km·period_d가 NULL일 수 있고,
-- 위성마다 다른 라플라스면을 표현하도록 기준면의 극(ref_pole_*)을 둔다.
CREATE TABLE moons (
  body_id        TEXT PRIMARY KEY REFERENCES bodies(body_id) ON DELETE CASCADE,
  parent_id      TEXT NOT NULL REFERENCES bodies(body_id) ON DELETE CASCADE,
  a_km           REAL CHECK (a_km > 0),
  e              REAL NOT NULL DEFAULT 0 CHECK (e >= 0 AND e < 1),
  period_d       REAL CHECK (period_d <> 0),
  inc_deg        REAL NOT NULL DEFAULT 0,
  node_deg       REAL NOT NULL DEFAULT 0,
  argp_deg       REAL NOT NULL DEFAULT 0,
  m0_deg         REAL NOT NULL DEFAULT 0,
  epoch_jd_tdb   REAL NOT NULL DEFAULT 2451545.0,
  ref_plane      TEXT NOT NULL DEFAULT 'parent_equator'
                   CHECK (ref_plane IN ('ecliptic','parent_equator','laplace')),
  ref_pole_ra_deg  REAL,
  ref_pole_dec_deg REAL,
  ephem_mode     TEXT NOT NULL DEFAULT 'kepler'
                   CHECK (ephem_mode IN ('horizons','kepler','schematic')),
  show_on_main          INTEGER NOT NULL DEFAULT 0,
  show_when_selected    INTEGER NOT NULL DEFAULT 1,
  sort_order     INTEGER NOT NULL DEFAULT 0,
  CHECK (ephem_mode = 'schematic' OR (a_km IS NOT NULL AND period_d IS NOT NULL))
) WITHOUT ROWID;

CREATE INDEX ix_moons_parent ON moons(parent_id, sort_order);

-- 사용자·플러그인 요소와 코어 천체의 단일 에포크 예비 요소. 코어 사다리는 seed.orbital_elements.
CREATE TABLE orbital_elements (
  body_id        TEXT NOT NULL REFERENCES bodies(body_id) ON DELETE CASCADE,
  center         TEXT NOT NULL CHECK (center IN ('sun','ssb','parent')),
  epoch_jd_tdb   REAL NOT NULL,
  frame          TEXT NOT NULL DEFAULT 'ECLIPJ2000' CHECK (frame = 'ECLIPJ2000'),
  model          TEXT NOT NULL CHECK (model IN ('osculating','mean_rates')),
  a_au           REAL NOT NULL CHECK (a_au <> 0),
  e              REAL NOT NULL CHECK (e >= 0),
  i_deg          REAL NOT NULL,
  node_deg       REAL NOT NULL,
  argp_deg       REAL NOT NULL,
  m0_deg         REAL NOT NULL,
  n_deg_per_day  REAL NOT NULL,
  q_au           REAL,
  tp_jd_tdb      REAL,
  -- model='mean_rates' 전용: 율리우스 세기당 변화율 및 장주기 보정항
  a_dot REAL, e_dot REAL, i_dot REAL, l_dot REAL, peri_dot REAL, node_dot REAL,
  term_b REAL, term_c REAL, term_s REAL, term_f REAL,
  valid_from_jd  REAL,
  valid_to_jd    REAL,
  source         TEXT NOT NULL,
  solution_id    TEXT,
  PRIMARY KEY (body_id, center, epoch_jd_tdb)
) WITHOUT ROWID;

CREATE TABLE missions (
  mission_id   TEXT PRIMARY KEY,
  name_en      TEXT NOT NULL,
  name_ko      TEXT NOT NULL,
  agency       TEXT,
  launch_date  TEXT,
  status       TEXT CHECK (status IN ('planned','active','completed','lost','extended')),
  link_id      TEXT,
  meta_json    TEXT NOT NULL DEFAULT '{}' CHECK (json_valid(meta_json))
) WITHOUT ROWID;

CREATE TABLE body_missions (
  body_id      TEXT NOT NULL REFERENCES bodies(body_id)   ON DELETE CASCADE,
  mission_id   TEXT NOT NULL REFERENCES missions(mission_id) ON DELETE CASCADE,
  event_type   TEXT NOT NULL CHECK (event_type IN
                 ('flyby','orbiter','lander','rover','sample_return','impact','observation','planned')),
  event_date   TEXT NOT NULL,
  note_ko      TEXT,
  note_en      TEXT,
  PRIMARY KEY (body_id, mission_id, event_type, event_date)
) WITHOUT ROWID;

CREATE TABLE settings (
  key            TEXT PRIMARY KEY,
  value_json     TEXT NOT NULL CHECK (json_valid(value_json)),
  schema_version INTEGER NOT NULL DEFAULT 1,
  updated_utc    TEXT NOT NULL
) WITHOUT ROWID;
