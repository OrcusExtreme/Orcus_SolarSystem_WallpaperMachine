using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

internal sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "orcussolarsystemwallpapermachine-desktop-" + Guid.NewGuid().ToString("N"));

    public RunFiles Files => new(Path);

    public void Dispose()
    {
        if (Directory.Exists(Path))
            Directory.Delete(Path, recursive: true);
    }
}

public class GuardianTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    private static DateTimeOffset[] Before(params double[] minutes) => [.. minutes.Select(m => Now.AddMinutes(-m))];

    private static GuardianDecision Decide(params double[] minutes) => GuardianPolicy.Decide(false, false, Before(minutes), Now);

    [Fact]
    public void A_clean_exit_ends_the_watch() =>
        Assert.Equal(GuardianVerdict.Finished, GuardianPolicy.Decide(true, false, Before(1, 2), Now).Verdict);

    [Fact]
    public void Three_crashes_in_ten_minutes_switch_to_safe_mode()
    {
        Assert.Equal((GuardianVerdict.Restart, TimeSpan.FromSeconds(2)), (Decide().Verdict, Decide().Delay));
        Assert.Equal((GuardianVerdict.Restart, TimeSpan.FromSeconds(4)), (Decide(9).Verdict, Decide(9).Delay));
        Assert.Equal(GuardianVerdict.RestartSafely, Decide(9, 1).Verdict);
        Assert.Equal(GuardianVerdict.Restart, Decide(30, 11, 1).Verdict); // 오래된 것은 세지 않는다
        Assert.Equal(GuardianVerdict.Restart, Decide(-60, -61).Verdict);  // 시계를 되돌리기 전의 기록
    }

    [Fact]
    public void A_crash_in_safe_mode_gives_up() =>
        Assert.Equal(GuardianVerdict.GiveUp, GuardianPolicy.Decide(false, true, [], Now).Verdict);

    /// <summary>실제 프로세스 대신 정해 둔 종료 코드를 돌려준다.</summary>
    private sealed class Script(RunFiles files, params (int? Code, bool LeavesLock)[] exits) : IGuardedProcess
    {
        private int _next;

        public List<TimeSpan> Waits { get; } = [];

        public int Restarts { get; private set; }

        public bool CanRestart { get; init; } = true;

        public int? WaitForExit(int pid)
        {
            Assert.Equal(100 + Restarts, pid);
            (int? code, bool leaves) = exits[_next++];
            if (leaves)
                files.WriteLock(new LayerLock(pid, Now.UtcDateTime, "Raised", 1, [7]));
            return code;
        }

        public int? Restart()
        {
            Assert.False(files.HasLock); // 되돌린 뒤에 다시 시작한다
            return CanRestart ? 100 + ++Restarts : null;
        }

        public void Wait(TimeSpan time) => Waits.Add(time);
    }

    private sealed class NoApp : IRunningApp
    {
        public bool RequestQuit() => throw new InvalidOperationException("감시 프로그램은 다른 프로세스를 끝내지 않는다.");

        public bool WaitForExit(TimeSpan timeout) => throw new InvalidOperationException();

        public bool Kill(LayerLock owner) => throw new InvalidOperationException();
    }

    private static (GuardianVerdict Verdict, Script Target, FakeShell Shell) Run(RunFiles files, bool canRestart, params (int?, bool)[] exits)
    {
        var target = new Script(files, exits) { CanRestart = canRestart };
        var shell = new FakeShell(DesktopTopologyKind.Raised);
        var loop = new GuardianLoop(target, files, new DesktopRestorer(shell, files, new NoApp()), new ManualTimeProvider(Now));
        return (loop.Run(100), target, shell);
    }

    [Fact]
    public void After_a_crash_the_desktop_is_redrawn_before_restarting()
    {
        using var folder = new TempFolder();

        (GuardianVerdict verdict, Script target, FakeShell shell) = Run(folder.Files, true, (-1, true), (0, false));

        Assert.Equal((GuardianVerdict.Finished, 1), (verdict, target.Restarts));
        Assert.Equal([$"Redraw:{FakeShell.Progman}"], shell.Calls);
        Assert.Equal([TimeSpan.FromSeconds(2)], target.Waits);
        Assert.Single(folder.Files.ReadCrashes());
    }

    [Theory]
    [InlineData(0, true, 1)]    // 정상 코드로 끝났지만 되돌리지 못했다
    [InlineData(null, true, 1)] // 코드를 모르면 표시로 판단한다
    [InlineData(null, false, 0)]
    public void A_leftover_lock_counts_as_a_crash(int? code, bool leavesLock, int restarts)
    {
        using var folder = new TempFolder();

        Assert.Equal(restarts, Run(folder.Files, true, (code, leavesLock), (0, false)).Target.Restarts);
    }

    [Fact]
    public void Repeated_crashes_end_in_safe_mode_and_then_stop()
    {
        using var folder = new TempFolder();

        (GuardianVerdict verdict, Script target, _) = Run(folder.Files, true, (-1, true), (-1, true), (-1, true), (-1, true));

        Assert.Equal((GuardianVerdict.GiveUp, 3), (verdict, target.Restarts));
        Assert.True(folder.Files.SafeMode);
        Assert.False(folder.Files.HasLock);
    }

    [Fact]
    public void It_stops_when_the_app_cannot_be_started()
    {
        using var folder = new TempFolder();

        Assert.Equal(GuardianVerdict.GiveUp, Run(folder.Files, false, (-1, true)).Verdict);
    }
}

public class RunFilesTests
{
    [Fact]
    public void The_lock_survives_a_round_trip_and_names_this_process()
    {
        using var folder = new TempFolder();
        LayerLock mine = LayerLock.ForCurrentProcess() with { Topology = "Raised", Parent = 5, Layers = [6, 7] };

        folder.Files.WriteLock(mine);

        LayerLock read = folder.Files.ReadLock()!;
        Assert.Equal((mine.Pid, mine.StartedUtc, "Raised", 5L), (read.Pid, read.StartedUtc, read.Topology, read.Parent));
        Assert.Equal([6L, 7L], read.Layers);
        using var owner = read.FindOwner();
        Assert.Equal(Environment.ProcessId, owner!.Id);
    }

    [Fact]
    public void A_reused_process_number_is_not_the_owner()
    {
        LayerLock mine = LayerLock.ForCurrentProcess();

        Assert.Null((mine with { StartedUtc = mine.StartedUtc.AddMinutes(-5) }).FindOwner());
        Assert.Null((mine with { Pid = int.MaxValue }).FindOwner());
    }

    [Fact]
    public void A_damaged_lock_still_counts_as_a_leftover()
    {
        using var folder = new TempFolder();
        RunFiles files = folder.Files;
        File.WriteAllText(Path.Combine(folder.Path, "layer.lock"), "{ \"Pid\": ");

        Assert.True(files.HasLock);
        Assert.Null(files.ReadLock());
        files.DeleteLock();
        Assert.False(files.HasLock);
        files.DeleteLock(); // 이미 없어도 된다
    }

    [Fact]
    public void Leaving_safe_mode_forgets_the_crashes()
    {
        using var folder = new TempFolder();
        RunFiles files = folder.Files;
        files.WriteCrashes([DateTimeOffset.UnixEpoch]);
        files.SetSafeMode(true);
        Assert.True(files.SafeMode);

        files.SetSafeMode(false);

        Assert.False(files.SafeMode);
        Assert.Empty(files.ReadCrashes());
    }
}

public class RestorerTests
{
    private sealed class FakeApp : IRunningApp
    {
        public bool Running { get; set; }

        public bool Hangs { get; init; }

        public List<LayerLock> Killed { get; } = [];

        public bool RequestQuit() => Running;

        public bool WaitForExit(TimeSpan timeout) => !Running || (Running = Hangs) == false;

        public bool Kill(LayerLock owner)
        {
            Killed.Add(owner);
            Running = false;
            return true;
        }
    }

    private static readonly LayerLock Lock = new(42, DateTime.UnixEpoch, "Raised", 1, [7]);

    [Fact]
    public void Restore_stops_the_app_redraws_and_clears_the_leftovers()
    {
        using var folder = new TempFolder();
        folder.Files.WriteLock(Lock);
        folder.Files.SetSafeMode(true);
        var shell = new FakeShell(DesktopTopologyKind.Raised);
        var app = new FakeApp { Running = true };

        RestoreReport report = new DesktopRestorer(shell, folder.Files, app).Run(reapplyWallpaper: false);

        Assert.Equal(new RestoreReport(true, true, true, true), report);
        Assert.Empty(app.Killed);
        Assert.Equal([$"Redraw:{FakeShell.Progman}"], shell.Calls);
        Assert.False(folder.Files.HasLock || folder.Files.SafeMode);
    }

    [Fact]
    public void Restore_works_when_nothing_is_running()
    {
        using var folder = new TempFolder();
        var shell = new FakeShell(DesktopTopologyKind.Legacy);

        RestoreReport report = new DesktopRestorer(shell, folder.Files, new FakeApp()).Run(reapplyWallpaper: true);

        Assert.Equal(new RestoreReport(false, true, false, true), report);
        Assert.Equal([$"Redraw:{FakeShell.Wallpaper}", "ReapplyWallpaper"], shell.Calls);
    }

    [Fact]
    public void A_hung_app_is_ended_only_when_the_lock_names_it()
    {
        using var folder = new TempFolder();
        var shell = new FakeShell(DesktopTopologyKind.Raised);
        var hung = new FakeApp { Running = true, Hangs = true };

        RestoreReport unknown = new DesktopRestorer(shell, folder.Files, hung).Run(false);
        Assert.False(unknown.Ok);
        Assert.Empty(hung.Killed);
        Assert.Empty(shell.Calls);

        folder.Files.WriteLock(Lock);
        Assert.True(new DesktopRestorer(shell, folder.Files, hung).Run(false).Ok);
        Assert.Equal(Lock.Pid, Assert.Single(hung.Killed).Pid);
    }

    [Fact]
    public void Without_a_shell_the_report_is_not_ok()
    {
        using var folder = new TempFolder();

        Assert.False(new DesktopRestorer(new FakeShell(DesktopTopologyKind.NoShell), folder.Files, new FakeApp()).Run(false).Ok);
    }
}

public class AppInstanceTests
{
    [Fact]
    public async Task Only_one_instance_runs_and_another_process_can_ask_it_to_quit()
    {
        string name = "OrcusSolarSystemWallpaperMachine.Test." + Guid.NewGuid().ToString("N");
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var other = new AppInstance(name);
        Assert.False(other.RequestQuit());
        Assert.True(other.WaitForExit(TimeSpan.Zero));

        using (var app = new AppInstance(name))
        {
            Assert.True(app.TryClaim(asked.SetResult));
            Assert.False(other.TryClaim(() => { }));
            Assert.False(other.WaitForExit(TimeSpan.FromMilliseconds(60)));
            Assert.True(other.RequestQuit());
            await asked.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        Assert.True(other.WaitForExit(TimeSpan.FromSeconds(1)));
        Assert.True(other.TryClaim(() => { }));
    }

    [Fact]
    public async Task Starting_it_again_opens_the_settings_each_time()
    {
        string name = "OrcusSolarSystemWallpaperMachine.Test." + Guid.NewGuid().ToString("N");
        using var shown = new SemaphoreSlim(0);
        using var again = new AppInstance(name);
        Assert.False(again.RequestShow());
        using var app = new AppInstance(name);
        Assert.True(app.TryClaim(() => { }, () => shown.Release()));

        for (int i = 0; i < 2; i++)
        {
            Assert.True(again.RequestShow());
            Assert.True(await shown.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        }
    }
}

/// <summary>실제 레지스트리는 읽지도 쓰지도 않는다.</summary>
public class AutostartTests
{
    private sealed class FakeRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = new() { ["Other"] = "other.exe" };

        public byte[]? Approval { get; set; }

        public int Writes { get; private set; }

        public string? Read(string name) => Values.GetValueOrDefault(name);

        public void Write(string name, string command) => (Values[name], Writes) = (command, Writes + 1);

        public void Delete(string name)
        {
            Values.Remove(name);
            Writes++;
        }

        public byte[]? ReadApproval(string name) => Approval;
    }

    private const string Exe = @"C:\Apps\Orcus SolarSystem WallpaperMachine\OrcusSolarSystemWallpaperMachine.App.exe";

    private readonly FakeRunKey _key = new();

    private Autostart For(string exe = Exe, bool portable = false) => new(_key, Autostart.CommandFor(exe, portable));

    [Fact]
    public void Turning_it_on_and_off_touches_one_value_only()
    {
        Autostart autostart = For(portable: true);
        Assert.Equal(AutostartState.Off, autostart.Read());

        autostart.Set(true);
        Assert.Equal($"\"{Exe}\" --autostart --portable", _key.Values["OrcusSolarSystemWallpaperMachine"]); // 경로에 빈칸이 있어도 갈라지지 않는다
        Assert.Equal(AutostartState.On, autostart.Read());

        autostart.Set(false);
        Assert.Equal(["Other"], _key.Values.Keys);
    }

    [Fact]
    public void Nothing_is_written_when_it_is_already_as_wanted()
    {
        For().Set(false);
        Assert.Equal(0, _key.Writes);
        For().Set(true);
        For().Set(true);
        Assert.Equal(1, _key.Writes);
    }

    [Fact]
    public void A_copy_in_another_folder_is_reported_and_replaced_only_on_request()
    {
        For(@"D:\Old\OrcusSolarSystemWallpaperMachine.App.exe").Set(true);
        Assert.Equal(AutostartState.Moved, For().Read());
        Assert.Equal(1, _key.Writes);

        For().Set(true);
        Assert.Equal(AutostartState.On, For().Read());
    }

    [Theory]
    [InlineData(null, "On")]
    [InlineData(new byte[] { 2, 0, 0, 0 }, "On")]
    [InlineData(new byte[] { 3, 0, 0, 0 }, "Blocked")]
    [InlineData(new byte[] { 7, 0, 0, 0 }, "Blocked")]
    [InlineData(new byte[0], "On")]
    public void The_choice_made_in_windows_settings_is_respected(byte[]? approval, string expected)
    {
        For().Set(true);
        _key.Approval = approval;

        Assert.Equal(expected, For().Read().ToString());
    }

    /// <summary>상주 프로그램이 등록한 명령을 스스로 알아들어야 한다.</summary>
    [Fact]
    public void The_registered_command_is_understood_by_the_app()
    {
        string[] arguments = Autostart.CommandFor(Exe, portable: true)[(Exe.Length + 3)..].Split(' ');

        Assert.Equal(new App.AppOptions(App.AppCommand.Run, Portable: true, Autostart: true), App.AppOptions.Parse(arguments));
    }
}

public class WatchdogTests
{
    [Fact]
    public void A_thread_that_answers_is_never_reported()
    {
        var detector = new HangDetector();
        for (int i = 0; i < 100; i++)
        {
            Assert.Equal(HangLevel.None, detector.Check(out bool send));
            Assert.True(send);
            detector.Answered();
        }
    }

    [Fact]
    public void A_silent_thread_is_slow_once_and_then_hung()
    {
        var detector = new HangDetector();
        detector.Check(out _);
        var levels = Enumerable.Range(0, HangDetector.HungAfter).Select(_ => detector.Check(out bool send) is var level && !send ? level : (HangLevel)(-1)).ToList();

        Assert.Equal(HangLevel.Slow, levels[HangDetector.SlowAfter - 1]);
        Assert.Equal(HangLevel.Hung, levels[^1]);
        Assert.Equal(HangDetector.HungAfter - 2, levels.Count(l => l == HangLevel.None));

        detector.Answered();
        Assert.Equal(HangLevel.None, detector.Check(out _));
    }

    [Fact]
    public async Task The_watchdog_pings_the_ui_thread()
    {
        var pinged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watchdog = new UiWatchdog(
            answer =>
            {
                answer();
                pinged.TrySetResult();
            },
            _ => { });

        await pinged.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
    }
}
