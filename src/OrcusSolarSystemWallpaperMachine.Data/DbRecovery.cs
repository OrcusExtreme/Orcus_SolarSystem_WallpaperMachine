using System.Globalization;
using Microsoft.Data.Sqlite;
using OrcusSolarSystemWallpaperMachine.Data.Migrations;

namespace OrcusSolarSystemWallpaperMachine.Data;

/// <summary>손상된 DB 파일 격리와 복구(§9.2.4).</summary>
internal static class DbRecovery
{
    /// <summary>손상된 파일을 <c>*.corrupt-시각</c>으로 옮긴다. 백업이 온전하면 복원한다.</summary>
    /// <returns>손상을 발견해 격리했으면 true.</returns>
    public static bool QuarantineIfCorrupt(string path, bool restoreBackup, TimeProvider time)
    {
        if (!File.Exists(path) || IsHealthy(path))
            return false;

        string stamp = time.GetUtcNow().ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture);
        File.Move(path, $"{path}.corrupt-{stamp}");
        DeleteWithSidecars(path);
        if (restoreBackup)
        {
            string? backup = Directory.EnumerateFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".bak-*")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault(IsHealthy);
            if (backup is not null)
                File.Copy(backup, path);
        }

        return true;
    }

    public static bool IsHealthy(string path)
    {
        try
        {
            using SqliteConnection connection = MigrationRunner.OpenFile(path);
            return connection.Scalar<string>("PRAGMA quick_check(1)") == "ok";
        }
        catch (SqliteException)
        {
            return false;
        }
    }

    public static void DeleteWithSidecars(string path)
    {
        foreach (string suffix in (string[])["", "-wal", "-shm"])
            File.Delete(path + suffix);
    }
}
