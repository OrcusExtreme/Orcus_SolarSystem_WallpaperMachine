using System.Diagnostics;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Guard;

/// <summary>실행 중인 상주 프로그램에 대한 조작. 시험에서는 가짜로 바꾼다.</summary>
internal interface IRunningApp
{
    /// <returns>실행 중인 프로그램이 있어 종료를 요청했으면 true.</returns>
    bool RequestQuit();

    bool WaitForExit(TimeSpan timeout);

    /// <summary>응답하지 않는 상주 프로그램을 끝낸다. 표시를 남긴 바로 그 프로세스일 때만 끝낸다.</summary>
    bool Kill(LayerLock owner);
}

/// <param name="WasRunning">상주 프로그램이 실행 중이었다.</param>
/// <param name="Stopped">지금은 실행 중이 아니다.</param>
/// <param name="HadLock">비정상 종료의 흔적이 있었다.</param>
/// <param name="ShellFound">다시 그릴 바탕화면 창을 찾았다.</param>
internal sealed record RestoreReport(bool WasRunning, bool Stopped, bool HadLock, bool ShellFound)
{
    public bool Ok => Stopped && ShellFound;
}

/// <summary>
/// 바탕화면을 원래대로 되돌린다(§3.7). 상주 프로그램이 끝나면 레이어 창은 Windows가 없애므로, 남은 일은 배경을 다시 그리는 것이다.
/// </summary>
internal sealed class DesktopRestorer(IDesktopShell shell, RunFiles files, IRunningApp app)
{
    public static readonly TimeSpan QuitTimeout = TimeSpan.FromSeconds(10);

    /// <summary><c>--restore</c>: 실행 중이면 끝내고, 배경을 다시 그리고, 남은 표시와 안전 모드를 지운다.</summary>
    public RestoreReport Run(bool reapplyWallpaper)
    {
        bool running = app.RequestQuit();
        bool stopped = !running || app.WaitForExit(QuitTimeout) || (files.ReadLock() is { } owner && app.Kill(owner));
        bool hadLock = files.HasLock, found = false;
        if (stopped)
        {
            found = Redraw();
            if (reapplyWallpaper)
                shell.ReapplyWallpaper();
            files.DeleteLock();
            files.SetSafeMode(false);
        }

        return new RestoreReport(running, stopped, hadLock, found);
    }

    /// <summary>비정상 종료 뒤의 정리. 다른 프로세스는 건드리지 않는다.</summary>
    public bool CleanUp()
    {
        bool found = Redraw();
        files.DeleteLock();
        return found;
    }

    private bool Redraw()
    {
        DesktopTopology topology = shell.Detect();
        if (topology.Parent == 0)
            return false;
        shell.Redraw(topology.Parent);
        return true;
    }
}

/// <summary>상주 프로그램은 한 번에 하나만 실행한다. 이름은 로그인 세션 안에서만 통한다.</summary>
internal sealed class AppInstance : IRunningApp, IDisposable
{
    private readonly string _mutexName, _quitName, _showName;
    private readonly List<(EventWaitHandle Event, RegisteredWaitHandle Wait)> _requests = [];
    private Mutex? _mutex;

    /// <param name="name">시험에서는 다른 이름을 써서 실제 상주 프로그램과 섞이지 않게 한다.</param>
    public AppInstance(string name = "OrcusSolarSystemWallpaperMachine.App") => (_mutexName, _quitName, _showName) = ($@"Local\{name}", $@"Local\{name}.Quit", $@"Local\{name}.Show");

    /// <summary>상주 프로그램이 부른다. 이미 실행 중이면 false.</summary>
    /// <param name="onQuit">다른 프로세스가 종료를 요청했을 때. 스레드 풀에서 부른다.</param>
    /// <param name="onShow">다른 프로세스가 설정 창을 열라고 했을 때. 스레드 풀에서 여러 번 부를 수 있다.</param>
    public bool TryClaim(Action onQuit, Action? onShow = null)
    {
        // 소유권이 아니라 이름이 있는지만 본다. 소유권은 스레드에 묶여 해제하는 스레드가 달라지면 예외가 난다.
        _mutex = new Mutex(false, _mutexName, out bool created);
        if (!created)
        {
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        Listen(_quitName, onQuit, once: true);
        if (onShow is not null)
            Listen(_showName, onShow, once: false);
        return true;

        void Listen(string name, Action act, bool once)
        {
            var request = new EventWaitHandle(false, EventResetMode.AutoReset, name);
            _requests.Add((request, ThreadPool.RegisterWaitForSingleObject(request, (_, _) => act(), null, Timeout.Infinite, once)));
        }
    }

    public bool RequestQuit() => Signal(_quitName);

    /// <summary>실행 중인 프로그램에 설정 창을 열라고 한다.</summary>
    /// <returns>실행 중이면 true.</returns>
    public bool RequestShow() => Signal(_showName);

    public bool WaitForExit(TimeSpan timeout)
    {
        long start = Stopwatch.GetTimestamp();
        while (Mutex.TryOpenExisting(_mutexName, out Mutex? mutex))
        {
            mutex.Dispose();
            if (Stopwatch.GetElapsedTime(start) >= timeout)
                return false;
            Thread.Sleep(50);
        }

        return true;
    }

    public bool Kill(LayerLock owner)
    {
        using Process? process = owner.FindOwner();
        if (process is null)
            return true;
        process.Kill();
        return process.WaitForExit(5000);
    }

    public void Dispose()
    {
        foreach ((EventWaitHandle request, RegisteredWaitHandle wait) in _requests)
        {
            wait.Unregister(null);
            request.Dispose();
        }

        _requests.Clear();
        _mutex?.Dispose();
    }

    private static bool Signal(string name)
    {
        if (!EventWaitHandle.TryOpenExisting(name, out EventWaitHandle? request))
            return false;
        using (request)
            request.Set();
        return true;
    }
}
