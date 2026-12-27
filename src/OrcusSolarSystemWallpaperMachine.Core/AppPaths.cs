namespace OrcusSolarSystemWallpaperMachine.Core;

/// <summary>
/// 데이터 파일 위치. 실행 파일 옆에 <c>portable.flag</c>가 있거나 포터블을 강제하면 <c>.\data</c>,
/// 아니면 <c>%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine</c>를 쓴다.
/// </summary>
public sealed record AppPaths(string Root, string InstallDir)
{
    public string DataDir => Path.Combine(Root, "data");
    public string AppDb => Path.Combine(DataDir, "app.db");
    public string CacheDb => Path.Combine(DataDir, "cache.db");
    public string RunDir => Path.Combine(Root, "run");
    public string LogDir => Path.Combine(Root, "logs");
    public string UserCatalogDir => Path.Combine(Root, "catalog.d");
    public string SeedDb => Path.Combine(InstallDir, "seed", "seed.db");
    public string CatalogDir => Path.Combine(InstallDir, "catalog");

    public static AppPaths Resolve(string installDir, bool forcePortable = false)
    {
        bool portable = forcePortable || File.Exists(Path.Combine(installDir, "portable.flag"));
        string root = portable
            ? Path.Combine(installDir, "data")
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrcusSolarSystemWallpaperMachine");
        return new AppPaths(root, installDir);
    }
}
