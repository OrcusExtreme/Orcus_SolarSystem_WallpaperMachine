using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Data.Migrations;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

/// <summary>T-DATA-001, T-DATA-004.</summary>
public sealed class DatabaseTests : IDisposable
{
    private readonly TempData _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Empty_database_is_migrated_once()
    {
        Assert.Equal(1, MigrationRunner.Migrate(_temp.AppDb, MigrationRunner.AppScripts));
        Assert.Equal(0, MigrationRunner.Migrate(_temp.AppDb, MigrationRunner.AppScripts));
        Assert.Equal(1, MigrationRunner.Migrate(_temp.CacheDb, MigrationRunner.CacheScripts));

        using SqliteConnection app = TempData.Raw(_temp.AppDb);
        Assert.Equal(1, TempData.Long(app, "PRAGMA user_version"));
        Assert.Equal(1, TempData.Long(app, "SELECT count(*) FROM schema_migrations WHERE length(checksum) = 64"));
        Assert.Equal(7, TempData.Long(app,
            "SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name IN ('bodies','moons','orbital_elements','missions','body_missions','settings','schema_migrations')"));
        using SqliteConnection cache = TempData.Raw(_temp.CacheDb);
        Assert.Equal(3, TempData.Long(cache,
            "SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name IN ('ephemeris_samples','ephemeris_coverage','fetch_audit_log')"));
    }

    [Fact]
    public void Portable_mode_keeps_data_next_to_the_executable()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Assert.StartsWith(Path.Combine(local, "OrcusSolarSystemWallpaperMachine"), Core.AppPaths.Resolve(_temp.Dir).AppDb, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(_temp.Dir, Core.AppPaths.Resolve(_temp.Dir, forcePortable: true).CacheDb, StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(_temp.Dir, "portable.flag"), "");

        Assert.StartsWith(_temp.Dir, Core.AppPaths.Resolve(_temp.Dir).UserCatalogDir, StringComparison.Ordinal);
    }

    /// <summary>설치본은 프로그램 폴더에 아무것도 쓰지 않는다. 표시 파일이 없으면 옆에 data 폴더가 있어도 포터블이 아니다.</summary>
    [Fact]
    public void Installed_mode_writes_nothing_next_to_the_executable()
    {
        Directory.CreateDirectory(Path.Combine(_temp.Dir, "data"));

        Core.AppPaths paths = Core.AppPaths.Resolve(_temp.Dir);

        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrcusSolarSystemWallpaperMachine");
        Assert.Equal(root, paths.Root);
        Assert.All(
            [paths.DataDir, paths.AppDb, paths.CacheDb, paths.RunDir, paths.LogDir, paths.UserCatalogDir],
            path => Assert.StartsWith(root + Path.DirectorySeparatorChar, path, StringComparison.Ordinal));
    }

    [Fact]
    public void Checksum_ignores_line_endings() =>
        Assert.Equal(new MigrationScript(1, "a", "x\ny").Checksum, new MigrationScript(1, "a", "x\r\ny").Checksum);

    [Fact]
    public void Failed_migration_restores_the_backup()
    {
        MigrationRunner.Migrate(_temp.AppDb, MigrationRunner.AppScripts);
        using (SqliteConnection db = TempData.Raw(_temp.AppDb))
            TempData.Run(db, "INSERT INTO settings(key, value_json, updated_utc) VALUES ('view.preset', '\"deep\"', '2026-12-26')");

        // 2번은 성공해 커밋되고 3번이 실패한다. 2번의 변경까지 되돌아가야 한다.
        MigrationScript[] scripts =
        [
            .. MigrationRunner.AppScripts,
            new(2, "drop", "DELETE FROM settings"),
            new(3, "broken", "CREATE TABLE extra(x); INSERT INTO missing VALUES (1);"),
        ];
        Assert.Throws<SqliteException>(() => MigrationRunner.Migrate(_temp.AppDb, scripts));

        using SqliteConnection restored = TempData.Raw(_temp.AppDb);
        Assert.Equal(1, TempData.Long(restored, "PRAGMA user_version"));
        Assert.Equal(1, TempData.Long(restored, "SELECT count(*) FROM settings"));
        Assert.Equal(0, TempData.Long(restored, "SELECT count(*) FROM sqlite_schema WHERE name = 'extra'"));
    }

    [Fact]
    public void Newer_schema_is_refused_and_left_untouched()
    {
        MigrationRunner.Migrate(_temp.AppDb, MigrationRunner.AppScripts);
        using (SqliteConnection db = TempData.Raw(_temp.AppDb))
            TempData.Run(db, "PRAGMA user_version = 99");

        Assert.Throws<InvalidOperationException>(() => MigrationRunner.Migrate(_temp.AppDb, MigrationRunner.AppScripts));

        using SqliteConnection after = TempData.Raw(_temp.AppDb);
        Assert.Equal(99, TempData.Long(after, "PRAGMA user_version"));
    }

    [Fact]
    public void Healthy_databases_open_with_attached_schemas()
    {
        using SystemDatabase db = _temp.Open();

        Assert.False(db.HasSeed);
        Assert.False(db.AppRecovered);
        Assert.False(db.CacheRecovered);
        Assert.Equal(0, db.Use(c => TempData.Long(c, "SELECT count(*) FROM cache.ephemeris_samples")));
        Assert.Equal(0, db.Use(c => TempData.Long(c, "SELECT count(*) FROM v_orbital_elements")));
        Assert.Equal(1, db.Use(c => TempData.Long(c, "PRAGMA foreign_keys")));
    }

    [Fact]
    public void Corrupt_cache_is_replaced_without_touching_settings()
    {
        using (SystemDatabase db = _temp.Open())
            db.Use(c => { TempData.Run(c, "INSERT INTO settings(key, value_json, updated_utc) VALUES ('k', '1', '2026')"); return 0; });
        File.WriteAllBytes(_temp.CacheDb, [.. Enumerable.Repeat((byte)0x5A, 8192)]);

        using SystemDatabase reopened = _temp.Open();

        Assert.True(reopened.CacheRecovered);
        Assert.False(reopened.AppRecovered);
        Assert.Equal(1, reopened.Use(c => TempData.Long(c, "SELECT count(*) FROM settings")));
        Assert.Single(Directory.EnumerateFiles(_temp.Dir, "cache.db.corrupt-*"));
    }

    [Fact]
    public void Corrupt_app_database_falls_back_to_the_latest_backup()
    {
        using (_temp.Open())
        {
        }

        using (SqliteConnection db = TempData.Raw(_temp.AppDb))
        {
            TempData.Run(db, "INSERT INTO settings(key, value_json, updated_utc) VALUES ('k', '1', '2026')");
            using SqliteConnection backup = TempData.Raw(_temp.AppDb + ".bak-1");
            db.BackupDatabase(backup);
        }

        File.WriteAllText(_temp.AppDb, new string('x', 5000));

        using SystemDatabase reopened = _temp.Open();
        Assert.True(reopened.AppRecovered);
        Assert.Equal(1, reopened.Use(c => TempData.Long(c, "SELECT count(*) FROM settings")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_seed_is_ignored(bool emptyDatabase)
    {
        if (emptyDatabase)
        {
            using SqliteConnection db = TempData.Raw(_temp.SeedDb);
            TempData.Run(db, "CREATE TABLE unrelated(x)");
        }
        else
        {
            File.WriteAllText(_temp.SeedDb, new string('x', 5000));
        }

        using SystemDatabase opened = _temp.Open();

        Assert.False(opened.HasSeed);
    }
}
