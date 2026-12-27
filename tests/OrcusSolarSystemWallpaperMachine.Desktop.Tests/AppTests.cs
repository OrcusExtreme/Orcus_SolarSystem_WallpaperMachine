using System.Text;
using OrcusSolarSystemWallpaperMachine.App;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

/// <summary>상주 프로그램 가운데 창 없이 확인할 수 있는 부분. 전체 흐름은 <c>OrcusSolarSystemWallpaperMachine.App --self-test</c>가 확인한다.</summary>
public class AppOptionsTests
{
    [Fact]
    public void No_arguments_means_run_with_everything_on() => Assert.Equal(new AppOptions(AppCommand.Run), AppOptions.Parse([]));

    [Fact]
    public void Commands_and_flags_are_read_in_any_order()
    {
        Assert.Equal(new AppOptions(AppCommand.Restore, Portable: true, ReapplyWallpaper: true), AppOptions.Parse(["--reapply-wallpaper", "--portable", "--restore"]));
        Assert.Equal(new AppOptions(AppCommand.Quit), AppOptions.Parse(["--quit"]));
        Assert.Equal(new AppOptions(AppCommand.SelfTest, NoWebGl: true, OutDir: "out"), AppOptions.Parse(["--self-test", "out", "--no-webgl"]));
        Assert.Equal(new AppOptions(AppCommand.Run, Recovered: true, SafeMode: true, NoInput: true, NoGuardian: true),
            AppOptions.Parse(["--recovered", "--safe-mode", "--no-input", "--no-guardian"]));
        Assert.Equal(new AppOptions(AppCommand.Run, ShowSettings: true), AppOptions.Parse(["--settings"]));
        Assert.Equal(new AppOptions(AppCommand.SelfTest, OutDir: "out", Clicks: 1000), AppOptions.Parse(["--clicks", "1000", "--self-test", "out"]));
        Assert.Equal(new AppOptions(AppCommand.SelfTest, OutDir: "out", IdleSeconds: 60), AppOptions.Parse(["--self-test", "out", "--idle", "60"]));
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("restore")]
    [InlineData("--restore", "--quit")]
    [InlineData("--reapply-wallpaper")]      // 복원할 때만 뜻이 있다
    [InlineData("--self-test")]              // 폴더가 없다
    [InlineData("--self-test", "--no-webgl")]
    [InlineData("--clicks", "1000")]         // 실제 바탕화면에서는 누르지 않는다
    [InlineData("--self-test", "out", "--clicks")]
    [InlineData("--self-test", "out", "--clicks", "0")]
    [InlineData("--self-test", "out", "--clicks", "-5")]
    [InlineData("--idle", "60")]
    [InlineData("--self-test", "out", "--idle", "60", "--clicks", "10")]
    public void A_mistyped_command_never_starts_the_app(params string[] args) => Assert.Null(AppOptions.Parse(args));

    [Fact]
    public void Every_option_is_in_the_usage_text()
    {
        foreach (string option in new[] { "--restore", "--quit", "--self-test", "--portable", "--safe-mode", "--no-input", "--no-guardian", "--no-webgl", "--reapply-wallpaper", "--settings", "--autostart", "--clicks", "--idle" })
            Assert.Contains(option, AppOptions.Usage);
    }
}

public class AppStatusTests
{
    private static string Describe(PolicyState policy, BindingState binding, bool safeMode = false, bool starting = false, bool isStatic = false) =>
        StatusText.Describe(safeMode, policy, binding, starting, isStatic);

    [Fact]
    public void The_status_names_what_the_user_can_act_on()
    {
        Assert.Equal("실행 중", Describe(PolicyState.Active, BindingState.Bound));
        Assert.StartsWith("멈춘 화면", Describe(PolicyState.Active, BindingState.Bound, isStatic: true));
        Assert.StartsWith("바탕화면에 결합하지 못함", Describe(PolicyState.Active, BindingState.Degraded));
        Assert.StartsWith("안전 모드", Describe(PolicyState.Fullscreen, BindingState.Bound, safeMode: true));
        Assert.Equal("쉬는 중: 전체 화면 앱", Describe(PolicyState.Fullscreen, BindingState.Bound));
        Assert.Equal("시작하는 중", Describe(PolicyState.Active, BindingState.Backoff, starting: true));
    }

    [Fact]
    public void Every_resting_state_says_why_and_fits_the_tray_tooltip()
    {
        foreach (PolicyState policy in Enum.GetValues<PolicyState>())
        {
            foreach (BindingState binding in Enum.GetValues<BindingState>())
            {
                string text = Describe(policy, binding, isStatic: true), english = StatusText.Describe(false, policy, binding, false, true, new AppText(true));
                Assert.All([text, english], t => Assert.True($"Orcus SolarSystem WallpaperMachine - {t}".Length <= 127, t));
                Assert.DoesNotContain(english, c => c >= 0x1100);
                if (policy != PolicyState.Active)
                    Assert.StartsWith("쉬는 중", text);
            }
        }
    }
}

public class AppWindowTests
{
    [Fact]
    public void The_size_of_a_snapshot_is_read_from_its_header()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0x07, 0x80, 0, 0, 0x04, 0x38, 8, 6];

        Assert.Equal((1920, 1080), LayerWindow.SizeOf(png) is { } size ? (size.Width, size.Height) : default);
        Assert.Null(LayerWindow.SizeOf(png.AsSpan(0, 20)));
        Assert.Null(LayerWindow.SizeOf(new byte[64]));
    }

    /// <summary>Windows 8 이상을 선언하지 않으면 자식 창의 WS_EX_LAYERED가 거절된다(PHASE0_RESULTS V-01).</summary>
    [Fact]
    public void The_app_declares_the_windows_versions_it_supports()
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "OrcusSolarSystemWallpaperMachine.App.exe");

        Assert.Contains("8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a", Encoding.Latin1.GetString(File.ReadAllBytes(exe)));
    }
}

public class AppInputTests
{
    /// <summary>만들기만 하고 시작하지 않으므로 아무것도 등록하지 않는다.</summary>
    [Theory]
    [InlineData("rawInput", typeof(RawInputSource))]
    [InlineData("llhook", typeof(LowLevelHookSource))]
    [InlineData("", typeof(RawInputSource))]
    public void The_hook_is_used_only_when_asked_for(string backend, Type expected)
    {
        using IMouseSource source = new WindowsDesktop().CreateMouse(backend, new PointerQueue());

        Assert.IsType(expected, source);
    }
}

public class WatchedProcessTests
{
    private static readonly string Cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");

    /// <summary>스스로 끝나는 명령으로 확인한다. 아무 프로세스도 강제로 끝내지 않는다.</summary>
    [Fact]
    public void The_exit_code_of_a_process_we_did_not_start_ourselves_is_read()
    {
        var target = new WatchedProcess(Cmd, ["/d", "/c", "ping -n 2 127.0.0.1 >nul & exit 3"]);
        int pid = target.Restart()!.Value;

        Assert.Equal(3, target.WaitForExit(pid));
        Assert.Null(target.WaitForExit(int.MaxValue)); // 이미 끝난 프로세스
    }

    [Fact]
    public void A_missing_program_is_reported_instead_of_thrown() =>
        Assert.Null(new WatchedProcess(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe"), []).Restart());

    [Fact]
    public void Each_decision_is_announced_with_the_exit_code()
    {
        using var folder = new TempFolder();
        var decided = new List<(int?, GuardianVerdict)>();
        var target = new Exits(-1, 0);
        var loop = new GuardianLoop(target, folder.Files, new DesktopRestorer(new FakeShell(DesktopTopologyKind.Raised), folder.Files, new AppInstance("OrcusSolarSystemWallpaperMachine.Test." + Guid.NewGuid())),
            new ManualTimeProvider(DateTimeOffset.UnixEpoch));
        loop.Decided += (code, decision) => decided.Add((code, decision.Verdict));

        loop.Run(1);

        Assert.Equal([(-1, GuardianVerdict.Restart), (0, GuardianVerdict.Finished)], decided);
    }

    private sealed class Exits(params int[] codes) : IGuardedProcess
    {
        private int _next;

        public int? WaitForExit(int pid) => codes[_next++];

        public int? Restart() => 1;

        public void Wait(TimeSpan time)
        {
        }
    }
}
