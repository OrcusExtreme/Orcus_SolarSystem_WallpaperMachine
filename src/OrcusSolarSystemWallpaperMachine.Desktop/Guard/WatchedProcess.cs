using System.ComponentModel;
using System.Diagnostics;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Guard;

/// <summary>감시하는 실제 프로세스.</summary>
/// <param name="executable">다시 시작할 프로그램.</param>
internal sealed class WatchedProcess(string executable, IReadOnlyList<string> arguments) : IGuardedProcess
{
    public int? WaitForExit(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            // 끝나기 전에 핸들을 열어 두어야 끝난 뒤에 종료 코드를 읽을 수 있다.
            _ = process.SafeHandle;
            process.WaitForExit();
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return null; // 이미 끝났다. 정상이었는지는 결합 표시로 판단한다.
        }
    }

    public int? Restart()
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable, arguments) { UseShellExecute = false });
            return process?.Id;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return null;
        }
    }

    public void Wait(TimeSpan time) => Thread.Sleep(time);
}
