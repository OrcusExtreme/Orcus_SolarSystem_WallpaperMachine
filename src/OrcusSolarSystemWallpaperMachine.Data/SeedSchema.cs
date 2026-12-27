using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Data.Migrations;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;

namespace OrcusSolarSystemWallpaperMachine.Data;

/// <summary>seed.db 스키마 생성·검사와 쓰기(빌드 도구·테스트용).</summary>
public static class SeedSchema
{
    public static string CreateSql { get; } = BuildSql();

    /// <summary>새 seed 파일을 만든다. 런타임에 immutable로 열 수 있도록 WAL을 쓰지 않는다.</summary>
    public static void Create(
        string path,
        IReadOnlyDictionary<string, string> meta,
        IEnumerable<(SampleSegment Segment, SampleGrid Grid)> segments,
        IEnumerable<(string BodyId, OrbitalElements Elements, string? SolutionId)> elements)
    {
        DbRecovery.DeleteWithSidecars(path);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using SqliteConnection connection = MigrationRunner.OpenFile(path);
        using SqliteTransaction transaction = connection.BeginTransaction();
        connection.Execute(CreateSql);
        foreach ((string key, string value) in meta)
            connection.Execute("INSERT INTO seed_meta VALUES ($k, $v)", ("$k", key), ("$v", value));
        foreach ((SampleSegment segment, SampleGrid grid) in segments)
        {
            byte[] blob = SegmentEncoder.ToBytes(segment.Data.Span);
            connection.Execute(
                "INSERT INTO seed_segments VALUES ($body, $center, $start, $step, $n, $data, $sha, $solution)",
                ("$body", segment.BodyId), ("$center", segment.Center), ("$start", grid.JdStart), ("$step", grid.StepDays),
                ("$n", grid.Count), ("$data", blob), ("$sha", Hash(blob)), ("$solution", segment.SolutionId));
        }

        foreach ((string bodyId, OrbitalElements el, string? solution) in elements)
            ElementsRepository.Insert(connection, bodyId, el, "horizons_elements", solution);
        transaction.Commit();
    }

    /// <summary>필수 표와 메타데이터가 있고 파일이 온전한지 확인한다.</summary>
    public static bool IsUsable(string path)
    {
        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            connection.Open();
            return connection.Scalar<string>("PRAGMA quick_check(1)") == "ok" &&
                   connection.Scalar<int>("SELECT count(*) FROM seed_meta") > 0 &&
                   connection.Scalar<int>("SELECT count(*) FROM sqlite_schema WHERE name IN ('seed_segments', 'orbital_elements')") == 2;
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    internal static string Hash(byte[] blob) => Convert.ToHexStringLower(SHA256.HashData(blob));

    private static string BuildSql()
    {
        string app = MigrationRunner.AppScripts[0].Sql.ReplaceLineEndings("\n");
        int start = app.IndexOf("CREATE TABLE orbital_elements", StringComparison.Ordinal);
        int end = app.IndexOf("WITHOUT ROWID;", start, StringComparison.Ordinal) + "WITHOUT ROWID;".Length;
        string elements = app[start..end].Replace(" REFERENCES bodies(body_id) ON DELETE CASCADE", "", StringComparison.Ordinal);
        return MigrationRunner.ReadScript("migrations/seed/0001_init.sql") + "\n" + elements;
    }
}
