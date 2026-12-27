using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Data.Migrations;

namespace OrcusSolarSystemWallpaperMachine.Data;

/// <summary>
/// main = app.db, cache = cache.db, seed = seed.db(읽기 전용, 선택)를 묶은 단일 연결.
/// 모든 접근은 <see cref="Use{T}"/>의 잠금으로 직렬화한다.
/// </summary>
public sealed class SystemDatabase : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly Lock _gate = new();

    private SystemDatabase(SqliteConnection connection, bool hasSeed, bool appRecovered, bool cacheRecovered)
    {
        _connection = connection;
        HasSeed = hasSeed;
        AppRecovered = appRecovered;
        CacheRecovered = cacheRecovered;
    }

    /// <summary>유효한 seed.db가 연결되어 있는지 여부. false면 정밀 구간 밖은 케플러로 동작한다.</summary>
    public bool HasSeed { get; }

    /// <summary>기동 시 app.db 손상을 복구했는지 여부(설정이 초기화되었을 수 있음).</summary>
    public bool AppRecovered { get; }

    public bool CacheRecovered { get; }

    public static SystemDatabase Open(string appDb, string cacheDb, string? seedDb = null, TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(appDb))!);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(cacheDb))!);

        bool appRecovered = DbRecovery.QuarantineIfCorrupt(appDb, restoreBackup: true, time);
        bool cacheRecovered = DbRecovery.QuarantineIfCorrupt(cacheDb, restoreBackup: false, time);
        MigrationRunner.Migrate(appDb, MigrationRunner.AppScripts, time);
        MigrationRunner.Migrate(cacheDb, MigrationRunner.CacheScripts, time);
        bool hasSeed = seedDb is not null && File.Exists(seedDb) && SeedSchema.IsUsable(seedDb);

        // ATTACH에서 URI 옵션(mode, immutable)을 쓰려면 주 연결도 URI로 열어야 한다.
        var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = ToUri(appDb), Pooling = false }.ToString());
        try
        {
            connection.Open();
            connection.Execute("ATTACH $path AS cache", ("$path", ToUri(cacheDb)));
            if (hasSeed)
                connection.Execute("ATTACH $path AS seed", ("$path", ToUri(seedDb!) + "?mode=ro&immutable=1"));
            connection.Execute("""
                PRAGMA main.journal_mode = WAL;
                PRAGMA cache.journal_mode = WAL;
                PRAGMA main.synchronous = NORMAL;
                PRAGMA cache.synchronous = NORMAL;
                PRAGMA foreign_keys = ON;
                PRAGMA busy_timeout = 2000;
                PRAGMA temp_store = MEMORY;
                """);
            connection.Execute("CREATE TEMP VIEW v_orbital_elements AS " +
                (hasSeed ? "SELECT * FROM seed.orbital_elements UNION ALL " : "") + "SELECT * FROM main.orbital_elements");
            return new SystemDatabase(connection, hasSeed, appRecovered, cacheRecovered);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public T Use<T>(Func<SqliteConnection, T> action)
    {
        lock (_gate)
            return action(_connection);
    }

    public void InTransaction(Action<SqliteConnection> action)
    {
        lock (_gate)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();
            action(_connection);
            transaction.Commit();
        }
    }

    public void Dispose() => _connection.Dispose();

    private static string ToUri(string path) => new Uri(Path.GetFullPath(path)).AbsoluteUri;
}
