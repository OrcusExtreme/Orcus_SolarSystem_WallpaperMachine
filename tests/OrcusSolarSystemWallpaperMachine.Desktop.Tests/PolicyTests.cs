using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

public class PolicyEngineTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    private static PolicyDecision After(PolicySignals signals)
    {
        var engine = new PolicyEngine();
        engine.Update(signals, At(0));
        return engine.Current;
    }

    [Fact]
    public void Nothing_is_held_back_by_default()
    {
        var engine = new PolicyEngine();

        Assert.False(engine.Update(new PolicySignals(), At(0)));
        Assert.Equal(new PolicyDecision(PolicyState.Active, true, true, true, false, false), engine.Current);
    }

    public static TheoryData<int, bool, bool, bool> Reasons => new()
    {
        // 상태, 자료 갱신, 그림 남기기, 그래픽 메모리 반환
        { (int)PolicyState.SystemSuspended, false, false, false },
        { (int)PolicyState.SessionLocked, true, false, false },
        { (int)PolicyState.DisplayOff, true, false, false },
        { (int)PolicyState.Fullscreen, false, false, true },
        { (int)PolicyState.UserPaused, false, true, false },
        { (int)PolicyState.RemoteSession, true, true, false },
    };

    private static PolicySignals For(PolicyState state) => state switch
    {
        PolicyState.SystemSuspended => new(SystemSuspended: true),
        PolicyState.SessionLocked => new(SessionLocked: true),
        PolicyState.DisplayOff => new(DisplayOff: true),
        PolicyState.Fullscreen => new(Fullscreen: true),
        PolicyState.UserPaused => new(UserPaused: true),
        _ => new(RemoteSession: true),
    };

    [Theory]
    [MemberData(nameof(Reasons))]
    public void Every_reason_stops_both_input_and_drawing(int value, bool fetch, bool keepImage, bool releaseGpu)
    {
        var state = (PolicyState)value;

        Assert.Equal(new PolicyDecision(state, false, false, fetch, keepImage, releaseGpu), After(For(state)));
    }

    [Fact]
    public void The_strongest_reason_wins()
    {
        Assert.Equal(PolicyState.SessionLocked, After(new(SessionLocked: true, DisplayOff: true, Fullscreen: true)).State);
        Assert.Equal(PolicyState.Fullscreen, After(new(Fullscreen: true, UserPaused: true, RemoteSession: true)).State);
    }

    [Fact]
    public void Fullscreen_stops_at_once_and_returns_after_three_quiet_seconds()
    {
        var engine = new PolicyEngine();
        Assert.True(engine.Update(new(Fullscreen: true), At(10)));
        Assert.False(engine.Current.Render);

        Assert.False(engine.Update(new(), At(11)));
        Assert.False(engine.Update(new(Fullscreen: true), At(13))); // 영상이 다시 전체 화면이 됐다
        Assert.False(engine.Update(new(), At(14)));
        Assert.False(engine.Update(new(), At(16.9)));
        Assert.True(engine.Update(new(), At(17)));
        Assert.Equal(PolicyState.Active, engine.Current.State);
    }

    [Fact]
    public void Energy_saver_keeps_drawing_but_downloads_nothing()
    {
        PolicyDecision saver = After(new(EnergySaver: true));

        Assert.True(saver is { State: PolicyState.Active, Input: true, Render: true, Fetch: false });
    }

    [Fact]
    public void A_long_rest_ends_the_view_even_when_the_reason_changes()
    {
        var engine = new PolicyEngine();
        TimeSpan after = TimeSpan.FromMinutes(5);
        engine.Update(new(DisplayOff: true), At(100), after);
        Assert.False(engine.Current.DeepSleep);
        engine.Update(new(SessionLocked: true), At(300), after); // 잠금 화면으로 바뀌어도 이어서 잰다
        Assert.False(engine.Update(new(SessionLocked: true), At(399), after));

        Assert.True(engine.Update(new(SessionLocked: true), At(400), after));
        Assert.True(engine.Current is { DeepSleep: true, Render: false, State: PolicyState.SessionLocked });

        Assert.True(engine.Update(new(), At(401), after));
        Assert.False(engine.Current.DeepSleep);
        engine.Update(new(UserPaused: true), At(402), after); // 다음 쉼은 처음부터 잰다
        Assert.False(engine.Current.DeepSleep);
    }

    [Fact]
    public void Deep_sleep_can_be_turned_off()
    {
        var engine = new PolicyEngine();
        engine.Update(new(UserPaused: true), At(0));

        Assert.False(engine.Update(new(UserPaused: true), At(100000)));
        Assert.False(engine.Current.DeepSleep);
    }

    [Fact]
    public void The_frame_rate_is_capped_only_away_from_the_mains()
    {
        Assert.Null(new PolicySignals().FpsCap(30));
        Assert.Equal(30, new PolicySignals(OnBattery: true).FpsCap(30));
        Assert.Equal(15, new PolicySignals(EnergySaver: true, OnBattery: true).FpsCap(60));
    }
}

public class FullscreenDetectorTests
{
    private static readonly PixelRect Main = new(0, 0, 1920, 1080), Side = new(1920, 0, 3840, 1080);

    private static ForegroundWindow Window(PixelRect bounds, string name = "Game") => new(name, bounds, false, false, false);

    private static bool Detect(ForegroundWindow? window, int? state = 5) => FullscreenDetector.IsFullscreen(state, window, [Main, Side]);

    [Theory]
    [InlineData(1, false)] // 잠금 화면이나 화면 보호기. 세션 알림이 따로 알려 준다.
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(7, false)]
    [InlineData(null, false)]
    public void The_shell_state_is_enough_on_its_own(int? state, bool expected) => Assert.Equal(expected, Detect(null, state));

    [Fact]
    public void A_borderless_game_is_found_by_its_size_on_any_monitor()
    {
        Assert.True(Detect(Window(Main)));
        Assert.True(Detect(Window(Side)));
        Assert.True(Detect(Window(new(0, 0, 3840, 1080)), null));
        Assert.False(Detect(Window(new(0, 0, 1920, 1032)))); // 최대화한 창은 작업 표시줄을 남긴다
        Assert.False(Detect(null));
    }

    [Fact]
    public void Shell_hidden_and_our_own_windows_do_not_count()
    {
        foreach (string shell in new[] { "Progman", "WorkerW", "Shell_TrayWnd", "XamlExplorerHostIslandWindow", "Windows.UI.Core.CoreWindow" })
            Assert.False(Detect(Window(Main, shell)));
        Assert.False(Detect(Window(Main) with { Cloaked = true }));
        Assert.False(Detect(Window(Main) with { Minimized = true }));
        Assert.False(Detect(Window(Main) with { Own = true }));
    }
}

public class RenderGateTests
{
    private sealed class View : ISuspendableView
    {
        private bool _visible = true, _suspended;

        public List<string> Calls { get; } = [];

        public TaskCompletionSource? Image { get; set; }

        public TaskCompletionSource? Suspend { get; set; }

        public Exception? Fails { get; set; }

        public async Task KeepImageAsync()
        {
            Calls.Add("image");
            if (Image is not null)
                await Image.Task;
        }

        public void NotifySuspending(bool releaseGpu)
        {
            Assert.True(_visible && !_suspended); // 쉬는 화면에 메시지를 보내면 줄에 쌓인다
            Calls.Add(releaseGpu ? "notify+gpu" : "notify");
        }

        public void Hide()
        {
            Calls.Add("hide");
            _visible = false;
        }

        public async Task<bool> TrySuspendAsync()
        {
            Assert.False(_visible); // 보이는 화면에 부르면 WebView2가 예외를 낸다
            Calls.Add("suspend");
            if (Fails is not null)
                throw Fails;
            if (Suspend is not null)
                await Suspend.Task;
            return _suspended = true;
        }

        public void Wake()
        {
            Calls.Add("wake");
            (_visible, _suspended) = (true, false);
        }
    }

    private readonly View _view = new();
    private readonly List<Exception> _failures = [];

    private RenderGate Gate() => new(() => [_view], _failures.Add);

    [Fact]
    public async Task Views_are_hidden_before_they_are_suspended()
    {
        RenderGate gate = Gate();

        gate.Request(render: false, keepImage: true, releaseGpu: true);
        await gate.Settled;
        Assert.Equal(["image", "notify+gpu", "hide", "suspend"], _view.Calls);
        Assert.False(gate.Rendering);

        gate.Request(true, false, false);
        await gate.Settled;
        Assert.Equal("wake", _view.Calls[^1]);
        Assert.True(gate.Rendering);
        Assert.Empty(_failures);
    }

    [Fact]
    public async Task Repeating_a_request_does_nothing()
    {
        RenderGate gate = Gate();
        gate.Request(true, false, false);
        gate.Request(false, false, false);
        gate.Request(false, false, false);
        await gate.Settled;

        Assert.Equal(["notify", "hide", "suspend"], _view.Calls);
    }

    [Fact]
    public async Task A_change_of_mind_while_suspending_ends_awake()
    {
        _view.Suspend = new TaskCompletionSource();
        RenderGate gate = Gate();
        gate.Request(false, false, false);
        gate.Request(true, false, false);
        Assert.DoesNotContain("wake", _view.Calls); // 중단이 끝나기 전에 깨우지 않는다

        _view.Suspend.SetResult();
        await gate.Settled;

        Assert.Equal(["notify", "hide", "suspend", "wake"], _view.Calls);
        Assert.True(gate.Rendering);
    }

    [Fact]
    public async Task A_change_of_mind_while_keeping_the_image_never_hides()
    {
        _view.Image = new TaskCompletionSource();
        RenderGate gate = Gate();
        gate.Request(false, true, false);
        gate.Request(true, false, false);
        _view.Image.SetResult();
        await gate.Settled;

        Assert.Equal(["image"], _view.Calls);
    }

    [Fact]
    public async Task A_failed_suspension_is_reported_and_can_still_be_woken()
    {
        _view.Fails = new InvalidOperationException("E_FAIL");
        RenderGate gate = Gate();
        gate.Request(false, false, false);
        await gate.Settled;
        Assert.Single(_failures);

        gate.Request(true, false, false);
        await gate.Settled;
        Assert.Equal("wake", _view.Calls[^1]);
    }

    /// <summary>메모리 목표 수준은 TrySuspendAsync와 함께 쓰지 않는다(§8.3).</summary>
    [Fact]
    public void Memory_targets_are_never_set()
    {
        IEnumerable<string> users = Directory.EnumerateFiles(Repo.PathOf("src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => File.ReadLines(f).Any(l => l.Contains(".MemoryUsageTargetLevel", StringComparison.Ordinal)));

        Assert.Empty(users);
    }
}
