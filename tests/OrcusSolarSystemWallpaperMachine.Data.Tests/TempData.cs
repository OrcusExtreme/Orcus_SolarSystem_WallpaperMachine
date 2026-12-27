using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Data.Tests;

/// <summary>테스트마다 새로 만드는 데이터 폴더.</summary>
public sealed class TempData : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("orcussolarsystemwallpapermachine-test-").FullName;

    public string AppDb => Path.Combine(Dir, "app.db");
    public string CacheDb => Path.Combine(Dir, "cache.db");
    public string SeedDb => Path.Combine(Dir, "seed.db");
    public string UserCatalogs => Directory.CreateDirectory(Path.Combine(Dir, "catalog.d")).FullName;

    public static string CoreCatalog => Repo.PathOf("catalog", "core.catalog.json");

    public SystemDatabase Open(TimeProvider? time = null) => SystemDatabase.Open(AppDb, CacheDb, SeedDb, time);

    public static SqliteConnection Raw(string path)
    {
        var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        connection.Open();
        return connection;
    }

    public static long Long(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public static void Run(SqliteConnection connection, string sql)
    {
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose() => Directory.Delete(Dir, recursive: true);
}
