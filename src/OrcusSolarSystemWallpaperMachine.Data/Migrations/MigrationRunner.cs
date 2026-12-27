using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace OrcusSolarSystemWallpaperMachine.Data.Migrations;

public sealed record MigrationScript(int Version, string Name, string Sql)
{
    /// <summary>줄바꿈을 LF로 맞춘 뒤의 SHA-256. 체크아웃 환경에 따라 값이 바뀌지 않는다.</summary>
    public string Checksum { get; } = Convert.ToHexStringLower(
        SHA256.HashData(Encoding.UTF8.GetBytes(Sql.ReplaceLineEndings("\n"))));
}

/// <summary>전진 전용 마이그레이션. 기존 DB는 실행 전에 백업하고 실패하면 되돌린다.</summary>
public static class MigrationRunner
{
    public static IReadOnlyList<MigrationScript> AppScripts { get; } = Load("app");
    public static IReadOnlyList<MigrationScript> CacheScripts { get; } = Load("cache");

    /// <returns>적용한 스크립트 수.</returns>
    public static int Migrate(string dbPath, IReadOnlyList<MigrationScript> scripts, TimeProvider? time = null)
    {
        int latest = scripts.Max(s => s.Version);
        string? backup = null;
        int applied = 0;
        try
        {
            using SqliteConnection connection = OpenFile(dbPath);
            int current = connection.Scalar<int>("PRAGMA user_version");
            if (current > latest)
                throw new InvalidOperationException($"DB 스키마({current})가 이 앱이 아는 버전({latest})보다 새롭습니다.");
            if (current == latest)
                return 0;

            // 첫 테이블을 만들기 전에만 정할 수 있다. 보존 정책이 지운 공간을 파일에서 돌려줄 때 필요하다.
            if (current == 0)
                connection.Execute("PRAGMA auto_vacuum = INCREMENTAL");
            if (current > 0)
            {
                backup = $"{dbPath}.bak-{current}";
                File.Delete(backup);
                using SqliteConnection target = OpenFile(backup);
                connection.BackupDatabase(target);
            }

            string now = (time ?? TimeProvider.System).GetUtcNow().ToDbUtc();
            foreach (MigrationScript script in scripts.Where(s => s.Version > current).OrderBy(s => s.Version))
            {
                using SqliteTransaction transaction = connection.BeginTransaction();
                connection.Execute(script.Sql);
                if (connection.Scalar<int>("SELECT count(*) FROM sqlite_schema WHERE name = 'schema_migrations'") > 0)
                {
                    connection.Execute(
                        "INSERT INTO schema_migrations(version, name, checksum, applied_utc) VALUES ($v, $n, $c, $t)",
                        ("$v", script.Version), ("$n", script.Name), ("$c", script.Checksum), ("$t", now));
                }

                connection.Execute(string.Create(CultureInfo.InvariantCulture, $"PRAGMA user_version = {script.Version}"));
                transaction.Commit();
                applied++;
            }

            return applied;
        }
        catch when (backup is not null)
        {
            // 앞선 스크립트가 이미 커밋되었을 수 있으므로 백업 전체를 되돌린다.
            DbRecovery.DeleteWithSidecars(dbPath);
            File.Copy(backup, dbPath);
            throw;
        }
    }

    internal static string ReadScript(string logicalName)
    {
        using Stream stream = typeof(MigrationRunner).Assembly.GetManifestResourceStream(logicalName)
            ?? throw new InvalidOperationException($"임베드된 스크립트가 없습니다: {logicalName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    internal static SqliteConnection OpenFile(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static MigrationScript[] Load(string set)
    {
        string prefix = $"migrations/{set}/";
        return
        [
            .. Assembly.GetExecutingAssembly().GetManifestResourceNames()
                .Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
                .Select(n =>
                {
                    string name = Path.GetFileNameWithoutExtension(n[prefix.Length..]);
                    return new MigrationScript(int.Parse(name[..4], CultureInfo.InvariantCulture), name[5..], ReadScript(n));
                })
                .OrderBy(s => s.Version),
        ];
    }
}
