using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using SystemBG.Core;
using SystemBG.Data.Repositories;
using SystemBG.Ephemeris.Kepler;

namespace SystemBG.Data.Catalog;

public enum CatalogImportStatus
{
    Imported,
    Unchanged,
    Rejected,
}

public sealed record CatalogImportResult(string File, CatalogImportStatus Status, IReadOnlyList<string> Errors);

/// <summary>JSON 카탈로그를 app.db로 옮긴다. 파일 해시가 같으면 건너뛰고, 잘못된 사용자 파일은 그 파일만 거부한다.</summary>
public sealed class CatalogImporter(SystemDatabase db, TimeProvider? time = null)
{
    private const int MaxUserBodies = 500;
    private const string CoreKey = "catalog.core.sha256";
    private const string UserKeyPrefix = "catalog.user.sha256:";

    // meta_json에는 별도 열로 옮기지 않는 속성만 남긴다.
    private static readonly string[] MappedProperties =
        ["id", "parent", "kind", "subclass", "name", "designation", "ids", "ephemeris", "physical", "moonOrbit"];

    /// <exception cref="InvalidDataException">앱과 함께 배포되는 코어 카탈로그가 잘못된 경우.</exception>
    public IReadOnlyList<CatalogImportResult> Import(string coreFile, string? userDir = null)
    {
        var results = new List<CatalogImportResult>();
        CatalogImportResult core = ImportFile(coreFile, CoreKey, sourceFile: null, userBodies: 0, out _);
        if (core.Status == CatalogImportStatus.Rejected)
            throw new InvalidDataException("코어 카탈로그가 올바르지 않습니다:\n" + string.Join('\n', core.Errors));
        results.Add(core);

        string[] files = userDir is not null && Directory.Exists(userDir)
            ? [.. Directory.EnumerateFiles(userDir, "*.json").Order(StringComparer.OrdinalIgnoreCase)]
            : [];
        RemoveMissingFiles([.. files.Select(f => Path.GetFileName(f)!)]);
        int userBodies = 0;
        foreach (string file in files)
        {
            string name = Path.GetFileName(file);
            results.Add(ImportFile(file, UserKeyPrefix + name, name, userBodies, out int count));
            userBodies += count;
        }

        return results;
    }

    private CatalogImportResult ImportFile(string path, string hashKey, string? sourceFile, int userBodies, out int bodyCount)
    {
        bodyCount = 0;
        string name = Path.GetFileName(path);
        Result<CatalogFile> loaded = CatalogLoader.Load(path);
        if (!loaded.IsOk)
            return Reject([loaded.Error.Message]);

        CatalogFile file = loaded.Value;
        if (sourceFile is not null && userBodies + file.Entries.Count > MaxUserBodies)
            return Reject([$"사용자 천체는 모두 합쳐 {MaxUserBodies}개까지 추가할 수 있습니다."]);
        if (db.Use(c => c.Scalar<string>("SELECT value_json FROM settings WHERE key = $k", ("$k", hashKey))) == $"\"{file.Sha256}\"")
        {
            bodyCount = file.Entries.Count;
            return new CatalogImportResult(name, CatalogImportStatus.Unchanged, []);
        }

        (HashSet<string> core, HashSet<string> others) = db.Use(c => (
            c.Query("SELECT body_id FROM bodies WHERE origin = 'core'", r => r.GetString(0)).ToHashSet(),
            c.Query("SELECT body_id FROM bodies WHERE origin = 'user' AND source_file IS NOT $f", r => r.GetString(0), ("$f", sourceFile)).ToHashSet()));
        HashSet<string> reserved = sourceFile is null ? [] : [.. core, .. others];
        IReadOnlyList<string> errors = CatalogValidator.Validate(file, reserved, sourceFile is null ? new HashSet<string>() : core);
        if (errors.Count > 0)
            return Reject(errors);

        try
        {
            db.InTransaction(c => Write(c, file, hashKey, sourceFile));
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) // SQLITE_CONSTRAINT: 중복 소행성 번호 등
        {
            return Reject([$"기존 데이터와 충돌합니다: {ex.Message}"]);
        }

        bodyCount = file.Entries.Count;
        return new CatalogImportResult(name, CatalogImportStatus.Imported, []);

        CatalogImportResult Reject(IReadOnlyList<string> reasons) => new(name, CatalogImportStatus.Rejected, reasons);
    }

    private void Write(SqliteConnection c, CatalogFile file, string hashKey, string? sourceFile)
    {
        // 파일 안의 순서와 관계없이 부모·위성을 넣을 수 있도록 외래 키 검사를 커밋 시점으로 미룬다.
        c.Execute("PRAGMA defer_foreign_keys = ON");
        string now = (time ?? TimeProvider.System).GetUtcNow().ToDbUtc();
        string ids = JsonSerializer.Serialize(file.Entries.Select(e => e.Body.Id));

        // 코어 행을 지웠다 다시 넣으면 사용자 천체가 연쇄 삭제되므로 upsert한 뒤 사라진 행만 지운다.
        foreach (CatalogEntry entry in file.Entries)
            Upsert(c, entry, file, sourceFile, now);
        c.Execute(
            "DELETE FROM bodies WHERE origin = $origin AND source_file IS $file AND body_id NOT IN (SELECT value FROM json_each($ids))",
            ("$origin", sourceFile is null ? "core" : "user"), ("$file", sourceFile), ("$ids", ids));
        c.Execute(
            """
            INSERT INTO settings(key, value_json, updated_utc) VALUES ($k, $v, $now)
            ON CONFLICT(key) DO UPDATE SET value_json = $v, updated_utc = $now
            """,
            ("$k", hashKey), ("$v", $"\"{file.Sha256}\""), ("$now", now));
    }

    private static void Upsert(SqliteConnection c, CatalogEntry entry, CatalogFile file, string? sourceFile, string now)
    {
        CatalogBody b = entry.Body;
        CatalogEphemeris eph = b.Ephemeris!;
        CatalogPhysical? p = b.Physical;
        CatalogDisplay display = b.Display!;
        var meta = (JsonObject)entry.Raw.DeepClone();
        foreach (string property in MappedProperties)
            meta.Remove(property);

        (string Column, object? Value)[] row =
        [
            ("body_id", b.Id), ("parent_id", b.Parent), ("kind", b.Kind), ("subclass", b.Subclass), ("name_en", b.Name!.En),
            ("name_ko", b.Name.Ko), ("designation", b.Designation), ("mpc_number", b.Ids?.Mpc), ("naif_id", b.Ids?.Naif),
            ("horizons_command", eph.Horizons?.Command), ("horizons_alt_command", eph.Horizons?.AltCommand),
            ("horizons_center", eph.Horizons?.Center ?? "500@10"), ("ephem_class", eph.Class), ("sample_step_days", eph.SampleStepDays),
            ("ttl_days", eph.TtlDays), ("radius_km", p?.RadiusKm), ("mass_kg", p?.MassKg), ("gm_km3_s2", p?.GmKm3S2),
            ("surface_gravity_ms2", p?.SurfaceGravityMs2), ("density_gcc", p?.DensityGcc), ("rotation_period_h", p?.RotationPeriodH),
            ("orbital_period_d", p?.OrbitalPeriodD), ("axial_tilt_deg", p?.AxialTiltDeg), ("pole_ra_deg", p?.Pole?.RaDeg),
            ("pole_dec_deg", p?.Pole?.DecDeg), ("albedo", p?.Albedo), ("temp_k_min", p?.TempK?.Min), ("temp_k_mean", p?.TempK?.Mean),
            ("temp_k_max", p?.TempK?.Max), ("color_hex", display.Color), ("texture_key", display.TextureKey), ("ring_key", display.RingKey),
            ("surface_is_artistic", display.SurfaceIsArtistic == true ? 1 : 0), ("preset_mask", PresetMask(display.Presets)),
            ("display_priority", display.Priority ?? 100), ("discovered_year", b.Discovery?.Year), ("discovered_by", b.Discovery?.By),
            ("meta_json", meta.ToJsonString()), ("origin", sourceFile is null ? "core" : "user"), ("source_file", sourceFile),
            ("content_hash", file.Sha256), ("catalog_version", file.CatalogVersion), ("updated_utc", now),
        ];
        UpsertRow(c, "bodies", row);

        c.Execute("DELETE FROM moons WHERE body_id = $id", ("$id", b.Id));
        if (b.MoonOrbit is { } m)
        {
            UpsertRow(c, "moons",
            [
                ("body_id", b.Id), ("parent_id", b.Parent), ("a_km", m.AKm), ("e", m.E ?? 0), ("period_d", m.PeriodD),
                ("inc_deg", m.IncDeg ?? 0), ("node_deg", m.NodeDeg ?? 0), ("argp_deg", m.ArgpDeg ?? 0), ("m0_deg", m.M0Deg ?? 0),
                ("epoch_jd_tdb", m.EpochJdTdb ?? 2451545.0), ("ref_plane", m.RefPlane ?? "parent_equator"),
                ("ref_pole_ra_deg", m.RefPole?.RaDeg), ("ref_pole_dec_deg", m.RefPole?.DecDeg), ("ephem_mode", m.Mode),
                ("show_on_main", display.ShowOnMain == true ? 1 : 0), ("show_when_selected", display.ShowWhenSelected == false ? 0 : 1),
                ("sort_order", display.Priority ?? 0),
            ]);
        }

        c.Execute("DELETE FROM orbital_elements WHERE body_id = $id", ("$id", b.Id));
        if (eph.FallbackElements is { } el)
        {
            ElementsRepository.Insert(
                c, b.Id!,
                new OrbitalElements(
                    el.Center == "ssb" ? ElementCenter.Ssb : ElementCenter.Sun, ElementModel.Osculating, el.EpochJdTdb!.Value,
                    el.AAu!.Value, el.E!.Value, el.IDeg!.Value, el.NodeDeg!.Value, el.ArgpDeg!.Value, el.M0Deg!.Value,
                    el.NDegPerDay!.Value, el.QAu, el.TpJdTdb),
                el.Source ?? "user", el.SolutionId);
        }
    }

    /// <summary>첫 열을 기본 키로 삼아 삽입하거나 갱신한다. 열 이름은 이 클래스의 상수에서만 온다.</summary>
    private static void UpsertRow(SqliteConnection c, string table, (string Column, object? Value)[] row)
    {
        string columns = string.Join(", ", row.Select(r => r.Column));
        string values = string.Join(", ", row.Select(r => "$" + r.Column));
        string updates = string.Join(", ", row.Skip(1).Select(r => $"{r.Column} = excluded.{r.Column}"));
        c.Execute(
            $"INSERT INTO {table}({columns}) VALUES ({values}) ON CONFLICT({row[0].Column}) DO UPDATE SET {updates}",
            [.. row.Select(r => ("$" + r.Column, r.Value))]);
    }

    private void RemoveMissingFiles(string[] present) => db.InTransaction(c =>
    {
        string files = JsonSerializer.Serialize(present);
        c.Execute(
            "DELETE FROM bodies WHERE origin = 'user' AND source_file IS NOT NULL AND source_file NOT IN (SELECT value FROM json_each($files))",
            ("$files", files));
        c.Execute(
            "DELETE FROM settings WHERE substr(key, 1, length($p)) = $p AND substr(key, length($p) + 1) NOT IN (SELECT value FROM json_each($files))",
            ("$p", UserKeyPrefix), ("$files", files));
    });

    private static int PresetMask(IReadOnlyList<string>? presets)
    {
        if (presets is null)
            return 15;
        int mask = 0;
        for (int i = 0; i < CatalogValidator.Presets.Count; i++)
        {
            if (presets.Contains(CatalogValidator.Presets[i]))
                mask |= 1 << i;
        }

        return mask;
    }
}
