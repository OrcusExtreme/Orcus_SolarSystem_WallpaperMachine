namespace OrcusSolarSystemWallpaperMachine.Core.Logging;

/// <summary>
/// 화면 프로세스가 죽을 때 WebView2가 남기는 덤프를 정리한다. 외부로 보내지 않게 했으므로(IsCustomCrashReportingEnabled) 지우는 것도 앱의 몫이다.
/// </summary>
public static class DumpRetention
{
    public const int MaxFiles = 5;
    public const long MaxBytes = 200L * 1024 * 1024;

    /// <summary>최근 것부터 남긴다. 쓰고 있거나 지울 수 없는 파일은 다음에 다시 시도한다.</summary>
    /// <returns>지운 파일 수.</returns>
    public static int Prune(string folder, int maxFiles = MaxFiles, long maxBytes = MaxBytes)
    {
        if (!Directory.Exists(folder))
            return 0;
        int kept = 0, deleted = 0;
        long bytes = 0;
        foreach (FileInfo dump in new DirectoryInfo(folder).EnumerateFiles("*.dmp", SearchOption.AllDirectories).OrderByDescending(f => f.LastWriteTimeUtc))
        {
            bytes += dump.Length;
            if (++kept <= maxFiles && bytes <= maxBytes)
                continue;
            try
            {
                dump.Delete();
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return deleted;
    }
}
