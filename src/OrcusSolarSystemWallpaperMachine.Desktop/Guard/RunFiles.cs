using System.Diagnostics;
using System.Text.Json;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Guard;

/// <summary>
/// 바탕화면에 결합한 동안 남겨 두는 표시. 정상으로 끝나면 지우므로, 남아 있으면 복원하지 못하고 끝난 것이다.
/// </summary>
/// <param name="StartedUtc">프로세스 시작 시각. 번호가 재사용된 다른 프로세스와 구분한다.</param>
/// <param name="Topology">결합한 구조. 결합하기 직전에는 null.</param>
internal sealed record LayerLock(int Pid, DateTime StartedUtc, string? Topology, long Parent, IReadOnlyList<long> Layers)
{
    public static LayerLock ForCurrentProcess()
    {
        using var process = Process.GetCurrentProcess();
        return new LayerLock(process.Id, process.StartTime.ToUniversalTime(), null, 0, []);
    }

    /// <summary>이 표시를 남긴 프로세스가 아직 살아 있으면 돌려준다. 부른 쪽이 해제한다.</summary>
    public Process? FindOwner()
    {
        try
        {
            var process = Process.GetProcessById(Pid);
            if (Math.Abs((process.StartTime.ToUniversalTime() - StartedUtc).TotalSeconds) < 1 && !process.HasExited)
                return process;
            process.Dispose();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // 이미 끝났거나 권한이 달라 우리 프로세스일 수 없다.
        }

        return null;
    }
}

/// <summary>상주 프로그램과 감시 프로그램이 함께 쓰는 <c>run</c> 폴더의 파일.</summary>
internal sealed class RunFiles
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public RunFiles(string directory)
    {
        Folder = directory;
        Directory.CreateDirectory(directory);
    }

    public string Folder { get; }

    /// <summary>마지막으로 그린 화면. 화면을 그리지 못할 때 대신 보여 준다.</summary>
    public string SnapshotPath => Path.Combine(Folder, "snapshot.png");

    private string LockPath => Path.Combine(Folder, "layer.lock");

    private string CrashPath => Path.Combine(Folder, "crashes.json");

    private string SafeModePath => Path.Combine(Folder, "safe_mode.flag");

    public bool HasLock => File.Exists(LockPath);

    public bool SafeMode => File.Exists(SafeModePath);

    /// <returns>없거나 읽을 수 없으면 null. 파일이 있는지는 <see cref="HasLock"/>으로 따로 본다.</returns>
    public LayerLock? ReadLock() => Read<LayerLock>(LockPath);

    public void WriteLock(LayerLock value) => Write(LockPath, value);

    public void DeleteLock() => File.Delete(LockPath);

    public IReadOnlyList<DateTimeOffset> ReadCrashes() => Read<DateTimeOffset[]>(CrashPath) ?? [];

    public void WriteCrashes(IEnumerable<DateTimeOffset> crashes) => Write(CrashPath, crashes.ToArray());

    public void SetSafeMode(bool on)
    {
        if (on)
        {
            File.WriteAllText(SafeModePath, "");
        }
        else
        {
            File.Delete(SafeModePath);
            File.Delete(CrashPath);
        }
    }

    private static T? Read<T>(string path) where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // 쓰는 도중에 끝나도 반쯤 쓴 파일이 남지 않게 한다.
    private static void Write<T>(string path, T value)
    {
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Json));
        File.Move(temporary, path, overwrite: true);
    }
}
