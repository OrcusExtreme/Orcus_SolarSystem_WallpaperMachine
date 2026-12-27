using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Desktop;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Desktop.Icons;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Host;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>
/// 상주 프로그램 전체를 화면 밖의 가짜 바탕화면(<see cref="SelfTestDesktop"/>)에서 돌려 본다.
/// 결합, 배치, 호버, 패널, 일시 중단, Explorer 재시작, 화면 프로세스 충돌, 종료를 실제 WebView2로 확인한다.
/// </summary>
internal sealed class SelfTest
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(110), StepLimit = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Check(string Name, bool Ok, string Detail);

    private readonly List<Check> _checks = [];
    private readonly SelfTestDesktop _desktop = new();
    private readonly DesktopApp _app;
    private readonly RunFiles _files;
    private readonly string _outDir;
    private readonly bool _webGl;
    private readonly int _clicks, _idleSeconds;

    private SelfTest(DesktopApp app, SelfTestDesktop desktop, RunFiles files, AppOptions options)
    {
        (_app, _desktop, _files, _outDir, _webGl, _clicks, _idleSeconds) = (app, desktop, files, options.OutDir!, !options.NoWebGl, options.Clicks, options.IdleSeconds);
        _desktop.Panel = () => app.Panel.IsShown ? (app.Panel.Handle, app.Panel.Bounds) : null;
    }

    public static int Run(EphemerisRuntime runtime, UiSources sources, AppPaths paths, RunFiles files, AppOptions options, string version, ILogger log)
    {
        var desktop = new SelfTestDesktop();
        // 같은 폴더로 다시 실행해도 처음과 같은 조건에서 시작한다.
        runtime.Settings.Reset();
        runtime.Settings.Patch(new JsonObject { ["general.language"] = "ko" }); // 문구를 확인하므로 Windows의 표시 언어와 무관하게 한다
        File.Delete(files.SnapshotPath);
        files.WriteLock(LayerLock.ForCurrentProcess() with { Pid = int.MaxValue }); // 지난번에 비정상 종료한 흔적
        using var app = new DesktopApp(desktop, runtime, sources, paths, files, options, version, log);
        var test = new SelfTest(app, desktop, files, options);
        test.Loop();
        test.CheckLog(paths.LogDir);
        File.WriteAllText(Path.Combine(options.OutDir!, "self-test.json"), JsonSerializer.Serialize(test._checks, Json));
        return test._checks.TrueForAll(c => c.Ok) ? 0 : 1;
    }

    private void Loop()
    {
        var context = new ApplicationContext();
        using var start = new System.Windows.Forms.Timer { Interval = 1 };
        start.Tick += async (_, _) =>
        {
            start.Stop();
            try
            {
                Task steps = _clicks > 0 ? ClicksAsync() : _idleSeconds > 0 ? IdleAsync() : StepsAsync();
                await steps.WaitAsync(Limit + TimeSpan.FromSeconds(_clicks + _idleSeconds));
            }
            catch (Exception ex)
            {
                Add("실행", false, $"{ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("OrcusSolarSystemWallpaperMachine"))?.Trim()}");
            }

            context.ExitThread();
        };
        start.Start();
        Application.Run(context);
    }

    private async Task StepsAsync()
    {
        using var delay = new UiDelay(() => _checks.LastOrDefault()?.Name ?? "시작");
        await BindAsync();
        (double starting, _) = delay.Take();
        await LayoutAsync();
        await IdleClockAsync();
        await IconReaderAsync();
        await HoverAsync();
        await PanelAsync();
        await PickerAsync();
        await DragAsync();
        await SettingsAsync();
        await CameraAsync();
        await AdjustAsync();
        await SettingsWindowAsync();
        await LanguageAsync();
        await PinAsync();
        await PowerAsync();
        await SuspendAsync();
        await PauseAsync();
        await DeepSleepAsync();
        await ExplorerRestartAsync();
        await RefusedAsync();
        await CrashAsync();
        await StaticAsync();
        await ResizeAsync();
        // 레이어는 Explorer 창의 자식이라 이 스레드가 오래 멈추면 바탕화면 조작도 늦어질 수 있다.
        (double running, string after) = delay.Take();
        Add("UI 스레드가 오래 멈추지 않음", starting < 1000 && running < 500, $"가장 긴 멈춤: 시작할 때 {starting:0}ms, 그 뒤 {running:0}ms(\"{after}\" 다음)");
        Quit();
    }

    /// <summary>화면만 띄우고 기다린다. 화면 밖의 창이라도 WebView2는 보이는 것으로 알고 그린다.</summary>
    private async Task IdleAsync()
    {
        await BindAsync();
        await LayoutAsync();
        await Task.Delay(TimeSpan.FromSeconds(_idleSeconds));
        string visible = await EvalAsync(View, "document.visibilityState");
        Add("기다리는 동안 계속 보임", visible == "visible" && _app.Status == "실행 중", $"{_idleSeconds}초, {visible}, {_app.Status}");
        Quit();
    }

    // ── 클릭 되풀이 ──────────────────────────────────────────────────

    /// <summary>쌓이면 안 되는 것들. 메모리는 바이트.</summary>
    private readonly record struct Usage(long Host, long Web, int Handles, uint Gdi, uint User, int Threads, int Nodes, int Listeners);

    /// <summary>
    /// 천체와 빈 곳을 번갈아 눌러 패널을 여닫으며, 놓친 클릭과 열리는 시간, 늘어나는 자원을 잰다(V-06, T-PERF-005의 짧은 판).
    /// 실제 마우스가 아니라 입력 줄에 바로 넣으므로 Windows가 전달하는 부분은 여기서 확인하지 못한다.
    /// </summary>
    private async Task ClicksAsync()
    {
        const int warmup = 100; // 처음에는 JIT와 화면의 캐시가 채워진다
        await BindAsync();
        await LayoutAsync();
        await UntilAsync(() => _app.Panel.View is { Web.IsSuspended: true }, "미리 띄운 패널이 쉼", 6);
        await PressManyAsync(warmup, [], []);
        Usage before = await UsageAsync();

        List<double> opened = [], closed = [];
        (long presses, long releases) = _app.Router.Buttons;
        long handled = _app.Handled;
        var watch = Stopwatch.StartNew();
        int lost = await PressManyAsync(_clicks, opened, closed);
        double seconds = watch.Elapsed.TotalSeconds;
        (presses, releases, handled) = (_app.Router.Buttons.Presses - presses, _app.Router.Buttons.Releases - releases, _app.Handled - handled);
        Usage after = await UsageAsync();

        Add("놓친 클릭 없음", lost == 0 && presses == _clicks && releases == _clicks && handled == _clicks, $"{_clicks}번 누름, 받은 누름 {presses}, 뗌 {releases}, 처리 {handled}, 화면에 나타나지 않음 {lost}, {seconds:0}초");
        Add("클릭에서 패널까지", Percentile(opened, 0.95) <= 150, Times(opened));
        Add("바깥 클릭에서 닫힘까지", Percentile(closed, 0.95) <= 150, Times(closed));
        // 스레드 풀이 스레드를 늘리고 줄이면서 USER 핸들도 몇 개 오르내린다. 4,000번을 눌러도 ±3개라 클릭마다 새는 것과는 뚜렷이 구별된다.
        Add("핸들이 쌓이지 않음", after.Handles - before.Handles <= 30 && after.Gdi <= before.Gdi + 5 && after.User <= before.User + 5 && after.Threads - before.Threads <= 5,
            $"핸들 {before.Handles}→{after.Handles}, GDI {before.Gdi}→{after.Gdi}, USER {before.User}→{after.User}, 스레드 {before.Threads}→{after.Threads}");
        Add("화면 요소가 쌓이지 않음", after.Nodes <= before.Nodes * 1.05 && after.Listeners <= before.Listeners * 1.05, $"DOM {before.Nodes}→{after.Nodes}, 이벤트 처리기 {before.Listeners}→{after.Listeners}");
        Add("메모리가 쌓이지 않음", after.Host <= (before.Host * 1.05) + (4 << 20) && after.Web <= before.Web * 1.05, $"Host {Mb(before.Host)}→{Mb(after.Host)}, WebView2 {Mb(before.Web)}→{Mb(after.Web)}");
        Quit();

        static string Mb(long bytes) => $"{bytes / 1048576.0:0.0}MB";
        static string Times(List<double> ms) => $"{ms.Count}번, p50 {Percentile(ms, 0.5):0}ms, p95 {Percentile(ms, 0.95):0}ms, 최대 {(ms.Count == 0 ? 0 : ms.Max()):0}ms";
    }

    /// <returns>눌렀는데 패널이 열리거나 닫히지 않은 횟수.</returns>
    private async Task<int> PressManyAsync(int count, List<double> opened, List<double> closed)
    {
        int lost = 0;
        for (int i = 0; i < count; i++)
        {
            bool open = !_app.Panel.IsOpen;
            PixelPoint at = open ? Center("jupiter") : Empty();
            _desktop.ForegroundWindow = _desktop.Progman;
            long start = Stopwatch.GetTimestamp();
            _desktop.Move(at);
            _desktop.Press(at);
            _desktop.Release(at);
            while (open ? !_app.Panel.IsShown : _app.Panel.IsOpen)
            {
                if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(2))
                {
                    lost++;
                    break;
                }

                await Task.Delay(1);
            }

            (open ? opened : closed).Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        return lost;
    }

    private async Task<Usage> UsageAsync()
    {
        int nodes = 0, listeners = 0;
        foreach (UiView view in new[] { View, _app.Panel.View! })
        {
            view.Web.Resume(); // 쉬는 화면은 답하지 않는다
            await view.Web.CallDevToolsProtocolMethodAsync("HeapProfiler.collectGarbage", "{}").WaitAsync(StepLimit);
            JsonNode dom = JsonNode.Parse(await view.Web.CallDevToolsProtocolMethodAsync("Memory.getDOMCounters", "{}").WaitAsync(StepLimit))!;
            (nodes, listeners) = (nodes + dom["nodes"]!.GetValue<int>(), listeners + dom["jsEventListeners"]!.GetValue<int>());
        }

        await Task.Delay(1000);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long web = 0;
        foreach (CoreWebView2ProcessInfo info in View.Web.Environment.GetProcessInfos())
        {
            using var process = Process.GetProcessById(info.ProcessId);
            web += process.PrivateMemorySize64;
        }

        using var self = Process.GetCurrentProcess();
        return new Usage(self.PrivateMemorySize64, web, self.HandleCount, GetGuiResources(self.Handle, 0), GetGuiResources(self.Handle, 1), self.Threads.Count, nodes, listeners);
    }

    private static double Percentile(List<double> values, double rank) => values.Count == 0 ? 0 : values.Order().ElementAt((int)Math.Ceiling(rank * values.Count) - 1);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint kind);

    /// <summary>다른 스레드에서 20ms마다 일을 넘겨 UI 스레드가 받을 때까지 걸린 가장 긴 시간을 잰다.</summary>
    private sealed class UiDelay : IDisposable
    {
        private readonly SynchronizationContext _ui = SynchronizationContext.Current!;
        private readonly System.Threading.Timer _timer;
        private readonly Func<string> _step;
        private (double Ms, string After) _longest = (0, "");

        /// <param name="step">마지막으로 끝난 점검의 이름. 멈춘 자리를 찾는 데 쓴다.</param>
        public UiDelay(Func<string> step)
        {
            _step = step;
            _timer = new System.Threading.Timer(_ => Send(), null, 0, 20);
        }

        /// <summary>지난번에 물은 뒤의 가장 긴 멈춤 [ms]과 그 자리. UI 스레드에서만 부른다.</summary>
        public (double Ms, string After) Take() => (_longest, _longest = (0, "")).Item1;

        public void Dispose() => _timer.Dispose();

        private void Send()
        {
            long sent = Stopwatch.GetTimestamp();
            _ui.Post(_ =>
            {
                double ms = Stopwatch.GetElapsedTime(sent).TotalMilliseconds;
                if (ms > _longest.Ms)
                    _longest = (ms, _step());
            }, null);
        }
    }

    // ── 단계 ─────────────────────────────────────────────────────────

    private async Task BindAsync()
    {
        var watch = Stopwatch.StartNew();
        _app.Start();
        Add("시작 전 잠금 정리", !_files.HasLock || _files.ReadLock()?.Pid != int.MaxValue, "지난 비정상 종료의 표시를 지움");
        await UntilAsync(() => _app.Layers.IsLive, "결합", 25);
        Add("결합과 첫 프레임", _app.Status == "실행 중", $"{watch.ElapsedMilliseconds}ms, {_app.Status}");
        Add("창 순서와 WS_EX_LAYERED", _desktop.Order == "아이콘>레이어>배경", _desktop.Order);
        LayerLock? mark = _files.ReadLock();
        Add("잠금 파일", mark is { Topology: "Raised", Layers.Count: 1 } && mark.Pid == Environment.ProcessId, $"{mark?.Topology}, 레이어 {mark?.Layers.Count}개");
        string renderer = await EvalAsync(View, "orcussolarsystemwallpapermachine.status().renderer");
        Add("그리는 방식", renderer == (_webGl ? "webgl2" : "canvas2d"), renderer);
        await UntilAsync(() => _desktop.InputRegistered, "입력 등록", 3);
        Add("입력 등록", true, "화면이 뜬 뒤에 등록");
    }

    private async Task LayoutAsync()
    {
        await UntilAsync(() => _app.Icons.Calibration is not null, "아이콘 보정", 5);
        var calibration = _app.Icons.Calibration!.Value;
        Add("아이콘 보정", (calibration.Dx, calibration.Dy) == (SelfTestDesktop.IconDx, SelfTestDesktop.IconDy), $"dx {calibration.Dx}, dy {calibration.Dy}, 아이콘 {_app.Icons.Map!.Rects.Count}개");
        // 천체의 위치는 하나씩 도착하고, 첫 화면은 태양 말고 하나만 있어도 나온다.
        await UntilAsync(() => View.Session.HitRegions?.Regions.Any(r => r.Id == "neptune") == true, "해왕성의 위치", 5);
        await SettledAsync();
        int band = _app.Icons.Map.Rects.Max(r => r.Right) - _desktop.Screen.Left;
        JsonNode hud = JsonNode.Parse(await EvalAsync(View, "JSON.stringify(document.getElementById('hud').getBoundingClientRect())"))!;
        Add("HUD가 아이콘을 피함", hud["left"]!.GetValue<double>() >= band, $"HUD 왼쪽 {hud["left"]}, 아이콘 띠 {band}px");
        PixelRect sun = Find("sun"), neptune = Find("neptune");
        double center = ((sun.Left + sun.Right) / 2.0) - _desktop.Screen.Left;
        Add("태양계가 안전 영역 가운데", Math.Abs(center - ((band + 12 + 1280 - 24) / 2.0)) < 3, $"태양 x {center}");
        Add("해왕성이 작업 표시줄 위", neptune.Bottom < _desktop.Screen.Bottom - 48, $"해왕성 {neptune}");
        await CaptureAsync(View, "layer");
    }

    /// <summary>
    /// 시계는 분까지만 보이므로 가만히 있으면 바뀌는 것이 없어야 한다. 같은 글자를 매초 다시 쓰면 눈에는 똑같지만 그때마다 화면을 새로 그린다.
    /// </summary>
    private async Task IdleClockAsync()
    {
        const string Clock = "document.getElementById('hud-date').textContent";
        await EvalAsync(View, "(() => { window.clockWrites = 0; new MutationObserver(list => { window.clockWrites += list.length; }).observe(document.getElementById('hud-time'), { subtree: true, childList: true, characterData: true, attributes: true }); })()");
        string before = await EvalAsync(View, Clock);
        await Task.Delay(3000);
        string writes = await EvalAsync(View, "window.clockWrites"), after = await EvalAsync(View, Clock);
        Add("가만히 있으면 시계를 다시 쓰지 않음", writes == (before == after ? "0" : "1"), $"3초 동안 {writes}번, {before} → {after}"); // 분이 바뀔 때만 한 번
    }

    /// <summary>
    /// 가짜 바탕화면은 아이콘의 경계를 지어내므로, 실제로 쓰는 UI Automation 코드는 여기서 따로 돌려 본다.
    /// 배포본에 그 코드가 쓰는 어셈블리가 빠지면 개발 PC에서는 드러나지 않고 바탕화면에 붙은 직후에 죽는다.
    /// </summary>
    private async Task IconReaderAsync()
    {
        using var form = new Form { ShowInTaskbar = false }; // 보이지 않는 창. 창만 만들어도 읽을 수 있다
        using var list = new ListView { Dock = DockStyle.Fill };
        list.Items.AddRange([new ListViewItem("a"), new ListViewItem("b")]);
        form.Controls.Add(list);
        _ = form.Handle;
        nint handle = list.Handle;
        var read = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new Thread(() =>
        {
            try
            {
                read.SetResult(new ShellIconSource().ReadBounds(handle).Count);
            }
            catch (Exception ex)
            {
                read.SetException(ex);
            }
        })
        { IsBackground = true, Name = "icons" };
        reader.SetApartmentState(ApartmentState.STA);
        reader.Start();
        int count;
        string detail;
        try
        {
            count = await read.Task.WaitAsync(StepLimit);
            detail = $"목록 창의 항목 {count}개";
        }
        catch (Exception ex)
        {
            (count, detail) = (-1, $"{ex.GetType().Name}: {ex.GetBaseException().Message}"); // 형식 초기화 실패는 안쪽에 원인이 있다
        }

        Add("실제 아이콘 읽기(UI Automation)", count == 2, detail);
    }
    private async Task HoverAsync()
    {
        PixelPoint jupiter = Center("jupiter");
        _desktop.Move(jupiter);
        await UntilAsync(async () => await EvalAsync(View, "document.getElementById('tooltip').hidden") == "False", "툴팁", 3);
        string text = await EvalAsync(View, "document.getElementById('tooltip').textContent"), loupe = await EvalAsync(View, "document.querySelectorAll('#tooltip canvas.loupe').length");
        JsonNode tip = JsonNode.Parse(await EvalAsync(View, "JSON.stringify(document.getElementById('tooltip').getBoundingClientRect())"))!;
        Add("호버 툴팁과 확대 구체", text.Contains("목성") && loupe == "1", text);
        Add("툴팁이 아이콘을 피함", tip["left"]!.GetValue<double>() >= _app.Icons.Map!.Rects.Max(r => r.Right) - _desktop.Screen.Left, $"툴팁 왼쪽 {tip["left"]}");
        await CaptureAsync(View, "hover");

        _desktop.Move(new PixelPoint(_desktop.Screen.Left + 50, _desktop.Screen.Top + 50)); // 아이콘 위
        await UntilAsync(async () => await EvalAsync(View, "document.getElementById('tooltip').hidden") == "True", "툴팁 닫힘", 2);
        Add("아이콘 위에서는 물러남", true, "툴팁이 닫힘");
    }

    private async Task PanelAsync()
    {
        PixelPoint jupiter = Center("jupiter");
        // 미리 띄운 패널이 아직 쉬기 전일 때와 쉬고 있을 때를 나눠 본다.
        if (!_webGl)
            await UntilAsync(() => _app.Panel.View is { Web.IsSuspended: true }, "미리 띄운 패널이 쉼", 5);
        var watch = Stopwatch.StartNew();
        await ClickAsync(jupiter);
        await UntilAsync(() => _app.Panel.IsShown, "패널", 6);
        PixelRect panel = _app.Panel.Bounds, work = _app.Layers.Layers[0].Target.Work;
        string text = await EvalAsync(_app.Panel.View!, "document.getElementById('panel').textContent");
        string same = View.Web.Environment.BrowserVersionString == _app.Panel.View!.Web.Environment.BrowserVersionString && View.Web.BrowserProcessId == _app.Panel.View.Web.BrowserProcessId ? "같음" : "다름";
        Add("클릭하면 상세 패널", text.Contains("목성") && text.Contains("Jupiter"), $"{watch.ElapsedMilliseconds}ms, {text.Length}자");
        Add("패널 자리", work.Contains(panel) && !panel.Contains(jupiter) && panel.Width == 380, $"{panel}");
        Add("브라우저 프로세스 공유", same == "같음", same);
        Add("패널이 키보드를 받음", _desktop.ForegroundWindow == _app.Panel.Handle, $"높이 {panel.Height}px");
        string visible = await EvalAsync(_app.Panel.View, "document.visibilityState"), needed = await EvalAsync(_app.Panel.View, "document.getElementById('panel').offsetHeight");
        Add("패널이 그려지고 높이를 맞춤", visible == "visible" && (panel.Height == int.Parse(needed, CultureInfo.InvariantCulture) || panel.Height >= work.Height - 24), $"{visible}, 내용 {needed}px, 창 {panel.Height}px");
        await CaptureAsync(_app.Panel.View, "panel");
        Add("선택 고리", await EvalAsync(View, "document.getElementById('ring-select').hidden") == "False", "목성");

        // 패널 안을 눌러도 닫히지 않고, 바탕화면을 누르면 닫힌다.
        await ClickAsync(new PixelPoint(panel.Left + 40, panel.Top + 40));
        await Task.Delay(200);
        Add("패널 안을 누르면 그대로", _app.Panel.IsShown, "열려 있음");
        await _app.Panel.View.Web.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", """{"type":"keyDown","key":"Escape","code":"Escape","windowsVirtualKeyCode":27}""");
        await UntilAsync(() => !_app.Panel.IsOpen, "ESC", 2);
        await UntilAsync(async () => await EvalAsync(View, "document.getElementById('ring-select').hidden") == "True", "선택 고리", 2);
        Add("ESC로 닫힘", true, "선택 고리도 사라짐");

        // Windows가 키보드를 주지 않은 경우
        _desktop.GrantsFocus = false;
        _desktop.ForegroundWindow = _desktop.Progman;
        await ClickAsync(Center("saturn"));
        await UntilAsync(() => _app.Panel.IsShown, "두 번째 패널", 4);
        await Task.Delay(150);
        _desktop.Key = 0x1B;
        await UntilAsync(() => !_app.Panel.IsOpen, "바탕화면에서 ESC", 2);
        _desktop.Key = 0;
        Add("포커스가 없어도 ESC로 닫힘", true, "바탕화면이 활성 창일 때만");
        _desktop.GrantsFocus = true;

        await ClickAsync(Center("neptune"));
        await UntilAsync(() => _app.Panel.IsShown, "세 번째 패널", 4);
        await ClickAsync(Empty());
        await UntilAsync(() => !_app.Panel.IsOpen, "바깥 클릭", 2);
        await _app.Panel.Settled;
        Add("바깥을 누르면 닫힘", !_app.Panel.IsRendering, "닫힌 패널은 쉰다");
    }

    private async Task PickerAsync()
    {
        await ClickAsync(Center("earth"));
        await UntilAsync(() => _app.Panel.IsShown, "겹친 천체 목록", 4);
        UiView panel = _app.Panel.View!;
        string list = await EvalAsync(panel, "document.getElementById('panel').textContent");
        await CaptureAsync(panel, "picker");
        await EvalAsync(panel, "[...document.querySelectorAll('#panel button')].find(b => b.textContent.includes('금성')).click()");
        await UntilAsync(async () => (await EvalAsync(panel, "document.getElementById('panel').textContent")).Contains("Venus") && !(await EvalAsync(panel, "document.getElementById('panel').textContent")).Contains("겹친"), "금성 상세", 3);
        Add("겹친 천체에서 고르기", list.Contains("겹친 천체") && list.Contains("지구") && list.Contains("금성"), list);
        await ClickAsync(Empty());
        await UntilAsync(() => !_app.Panel.IsOpen, "목록 닫힘", 2);
    }

    private async Task DragAsync()
    {
        PixelPoint jupiter = Center("jupiter");
        _desktop.Press(jupiter);
        for (int i = 1; i <= 5; i++)
        {
            await Task.Delay(20);
            _desktop.Move(new PixelPoint(jupiter.X + (i * 20), jupiter.Y));
        }

        _desktop.Release(new PixelPoint(jupiter.X + 100, jupiter.Y));
        await Task.Delay(400);
        bool opened = _app.Panel.IsOpen;
        int reads = _desktop.IconReads;
        var icon = new PixelPoint(_desktop.Screen.Left + 50, _desktop.Screen.Top + 50);
        _desktop.Press(icon);
        await Task.Delay(30);
        _desktop.Move(new PixelPoint(jupiter.X, jupiter.Y));
        _desktop.Release(jupiter);
        await Task.Delay(300);
        Add("천체 위에서 끌면 고르지 않음", !opened, "범위 선택으로 봄");
        Add("아이콘을 천체 위에 놓아도 고르지 않음", !_app.Panel.IsOpen, "바탕화면의 조작");
        await UntilAsync(() => _desktop.IconReads > reads, "아이콘 다시 읽기", 3);
        Add("끈 뒤 아이콘 지도 갱신", true, $"{reads} → {_desktop.IconReads}회");
    }

    private async Task SettingsAsync()
    {
        double before = Find("neptune").Left;
        _app.Change("view.preset", "kuiper");
        await UntilAsync(() => Math.Abs(Find("neptune").Left - before) > 5 && _app.Layers.Layers[0].View!.Session.HitRegions!.Regions.Any(r => r.Id == "pluto"), "범위 변경", 3);
        Add("트레이 설정이 화면에 반영", true, "카이퍼대로 바꿈");
        _app.Change("interaction.enabled", false);
        await UntilAsync(() => !_desktop.InputRegistered, "입력 해제", 2);
        _app.Change("interaction.enabled", true);
        await UntilAsync(() => _desktop.InputRegistered, "입력 재등록", 2);
        Add("상호작용을 끄면 입력 해제", true, "다시 켜면 등록");
        _app.Change("view.preset", "planets8");
        await Task.Delay(100);
        await SettledAsync();
    }

    /// <summary>바탕화면을 고정한 채로 하는 확대와 이동. 바탕화면이 쓰는 조작에는 반응하지 않아야 한다.</summary>
    private async Task CameraAsync()
    {
        PixelPoint jupiter = Center("jupiter"), empty = new(jupiter.X, _desktop.Screen.Top + 60);
        _desktop.Wheel(jupiter, 120);
        await Task.Delay(300);
        Add("Shift 없는 휠에는 그대로", await ZoomAsync() == 1, "바탕화면의 몫");
        _desktop.Key = PointerRules.Shift;
        _desktop.Wheel(new PixelPoint(_desktop.Screen.Left + 50, _desktop.Screen.Top + 50), 120);
        await Task.Delay(200);
        Add("아이콘 위의 휠에는 그대로", await ZoomAsync() == 1, "아이콘에서 물러남");
        _desktop.Wheel(jupiter, 360);
        await UntilAsync(async () => await ZoomAsync() > 1.9, "Shift+휠", 2);
        _desktop.Key = 0;
        await SettledAsync();
        PixelPoint now = Center("jupiter");
        Add("Shift+휠로 커서 밑을 확대", Math.Abs(now.X - jupiter.X) <= 2 && Math.Abs(now.Y - jupiter.Y) <= 2, $"{await ZoomAsync():0.00}배, 목성 {jupiter} → {now}");

        PixelPoint sun = Center("sun");
        await _desktop.MiddleDragAsync(empty, 80, 40);
        await UntilAsync(() => Center("sun") is var c && Math.Abs(c.X - sun.X - 80) <= 2 && Math.Abs(c.Y - sun.Y - 40) <= 2, "가운데 단추 끌기", 2);
        Add("가운데 단추로 끌어 이동", !_app.Panel.IsOpen, "80, 40px");
        await UntilAsync(() => SavedZoom() > 1.9, "시점 저장", 3);
        Add("시점을 모아서 저장", true, $"{SavedZoom():0.00}배");
        await CaptureAsync(View, "zoomed");
        _app.ResetView();
        await UntilAsync(async () => await ZoomAsync() == 1 && SavedZoom() == 1, "시점 초기화", 2);
        await SettledAsync();
        Add("시점 초기화", Center("jupiter") is var home && Math.Abs(home.X - jupiter.X) <= 2, "처음 위치로 돌아옴");
    }

    private async Task AdjustAsync()
    {
        Add("단축키는 화면이 뜬 뒤에 등록", _desktop.RegisteredHotkey == Hotkey.Parse("ctrl+alt+z"), "Ctrl+Alt+Z");
        _app.OnNotice(DesktopNative.WmHotkey, 1, 0);
        await UntilAsync(() => _app.Adjusting is not null, "시점 조절 모드", 2);
        ViewAdjust adjust = _app.Adjusting!;
        Add("시점 조절 모드에서는 전역 입력을 풂", !_desktop.InputRegistered && _app.Setting<bool>("interaction.viewAdjust") && _desktop.ForegroundWindow == adjust.Surface, "바탕화면 위의 창이 직접 받음");

        PixelPoint sun = Center("sun");
        const int wheel = 0x20A, leftDown = 0x201, move = 0x200, leftUp = 0x202, keyDown = 0x100;
        SendTo(adjust.Surface, wheel, 240 << 16, Pack(sun.X, sun.Y));
        await UntilAsync(async () => await ZoomAsync() > 1.5, "휠 확대", 2);
        SendTo(adjust.Surface, leftDown, 1, Pack(600, 300));
        await Task.Delay(20);
        SendTo(adjust.Surface, move, 1, Pack(570, 320));
        await Task.Delay(20);
        SendTo(adjust.Surface, move, 1, Pack(540, 340));
        SendTo(adjust.Surface, leftUp, 0, Pack(540, 340));
        await UntilAsync(() => Center("sun") is var c && Math.Abs(c.X - sun.X + 60) <= 2 && Math.Abs(c.Y - sun.Y - 40) <= 2, "왼쪽 단추 끌기", 2);
        Add("시점 조절 모드의 휠과 끌기", !_app.Panel.IsOpen, $"{await ZoomAsync():0.00}배, -60, 40px");
        using (var picture = new Bitmap(adjust.Bar.Width, adjust.Bar.Height))
        {
            adjust.Bar.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
            picture.Save(Path.Combine(_outDir, "adjust-bar.png"));
        }

        SendTo(adjust.Surface, keyDown, 0x1B, 0);
        await UntilAsync(() => _app.Adjusting is null && _desktop.InputRegistered, "Esc", 2);
        Add("Esc로 바로 고정", !_app.Setting<bool>("interaction.viewAdjust") && !_desktop.IsWindow(adjust.Surface), "창이 사라지고 입력을 다시 등록");

        _app.SetAdjusting(true);
        await UntilAsync(() => _app.Adjusting is { Settling: false }, "다시 켜기", 3);
        _desktop.SwitchTo(_desktop.Progman);
        await UntilAsync(() => _app.Adjusting is null && !_app.Setting<bool>("interaction.viewAdjust"), "바깥 누르기", 2);
        Add("바깥을 누르면 고정", true, "설정도 꺼짐");
        _app.ResetView();
        await UntilAsync(async () => await ZoomAsync() == 1, "시점 초기화", 2);
        await SettledAsync();
    }

    private async Task SettingsWindowAsync()
    {
        var watch = Stopwatch.StartNew();
        _app.OpenSettings();
        await UntilAsync(() => _app.SettingsWindow.View is { Session.IsReady: true }, "설정 창", 6);
        UiView window = _app.SettingsWindow.View!;
        await UntilAsync(async () => await EvalAsync(window, "document.querySelectorAll('#tabs button').length") == "7", "설정 창의 탭", 3);
        Add("설정 창", window.Web.BrowserProcessId == View.Web.BrowserProcessId, $"{watch.ElapsedMilliseconds}ms, 브라우저 프로세스 공유");
        await UntilAsync(async () => await EvalAsync(window, "document.visibilityState") == "visible", "설정 창 그리기", 2);
        await CaptureAsync(window, "settings");

        await ToggleAsync(window, "Windows를 시작할 때 실행");
        await UntilAsync(() => _desktop.RunCommand is not null, "자동 시작 등록", 2);
        string command = _desktop.RunCommand!;
        await ToggleAsync(window, "Windows를 시작할 때 실행");
        await UntilAsync(() => _desktop.RunCommand is null, "자동 시작 해제", 2);
        Add("자동 시작은 사용자가 바꿀 때만", command.EndsWith("OrcusSolarSystemWallpaperMachine.App.exe\" --autostart", StringComparison.OrdinalIgnoreCase), "가짜 레지스트리에 등록하고 지움");

        await EvalAsync(window, "document.getElementById('tab-about').click(), [...document.querySelectorAll('#page-about button')].find(b => b.textContent.includes('Horizons')).click()");
        await UntilAsync(() => _desktop.Opened.Count == 1, "외부 링크", 2);
        Add("외부 링크는 허용 목록의 https만", _desktop.Opened[0] is { Scheme: "https" } link && link.Host.EndsWith("nasa.gov", StringComparison.Ordinal), _desktop.Opened[0].AbsoluteUri);
        await CaptureAsync(window, "settings-about");

        // 타임 머신: 설정 창에서 옮긴 시각이 바탕화면에 나타나고, 창을 닫으면 실시간으로 돌아온다.
        PixelPoint earth = Center("earth");
        await EvalAsync(window, "document.getElementById('tab-time').click(), (year => { year.value = '1990.25'; year.dispatchEvent(new Event('input')); year.dispatchEvent(new Event('change')); })(document.getElementById('year'))");
        await UntilAsync(async () => (await EvalAsync(View, "document.getElementById('hud-date').textContent")).Contains("1990"), "시간 이동", 3);
        await UntilAsync(() => Center("earth") != earth, "천체 이동", 3);
        string badge = await EvalAsync(View, "document.getElementById('hud-mode').className");
        Add("타임 머신", _app.IsSimulating && badge.Contains("sim"), await EvalAsync(View, "document.getElementById('hud-date').textContent"));
        await CaptureAsync(window, "settings-time");
        await EvalAsync(window, "document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))");
        await UntilAsync(() => !_app.SettingsWindow.IsOpen, "설정 창 닫기", 2);
        await UntilAsync(async () => await EvalAsync(View, "document.getElementById('hud-mode').className") == "badge", "실시간 복귀", 2);
        Add("설정 창을 닫으면 실시간으로", !_app.IsSimulating && _app.SettingsWindow.View is null, "창과 화면을 없앰");
    }

    private async Task LanguageAsync()
    {
        _app.Change("general.language", "en");
        await UntilAsync(async () => (await EvalAsync(View, "document.getElementById('hud').textContent")).Contains("Live", StringComparison.OrdinalIgnoreCase), "영어", 3);
        string status = _app.Status;
        await CaptureAsync(View, "english");
        _app.Change("general.language", "ko");
        await UntilAsync(async () => (await EvalAsync(View, "document.getElementById('hud').textContent")).Contains("실시간"), "한국어", 3);
        Add("한국어와 영어 전환", status == "Running", status);
    }

    private async Task PinAsync()
    {
        await ClickAsync(Center("jupiter"));
        await UntilAsync(() => _app.Panel.IsShown, "패널", 4);
        await EvalAsync(_app.Panel.View!, "document.querySelector('#panel .pin').click()");
        await UntilAsync(() => _app.Panel.IsPinned, "고정", 2);
        PixelRect at = _app.Panel.Bounds;
        await ClickAsync(Empty());
        await Task.Delay(300);
        Add("고정하면 바깥을 눌러도 그대로", _app.Panel.IsShown && _app.Panel.Bounds == at, "열려 있음");
        await ClickAsync(Center("saturn"));
        await UntilAsync(async () => (await EvalAsync(_app.Panel.View!, "document.getElementById('panel').textContent")).Contains("Saturn"), "다른 천체", 3);
        Add("고정한 채 다른 천체를 고르면 제자리에서 바뀜", (_app.Panel.Bounds.Left, _app.Panel.Bounds.Top) == (at.Left, at.Top), $"{_app.Panel.Bounds}");
        _app.UserPaused = true;
        await UntilAsync(() => !_app.Panel.IsShown, "쉴 때 치움", 2);
        _app.UserPaused = false;
        await UntilAsync(() => _app.Panel.IsShown && _app.Panel.IsPinned && _desktop.InputRegistered, "쉰 뒤 되돌림", 4);
        await UntilAsync(async () => await EvalAsync(View, "document.getElementById('ring-select').hidden") == "False", "선택 고리", 2);
        Add("쉬는 동안 치웠다가 되돌림", true, "선택 고리도 돌아옴");
        _app.Panel.Close();
        Add("닫으면 고정도 풀림", !_app.Panel.IsPinned && !_app.Panel.IsOpen, "저장하지 않음");
    }

    private async Task PowerAsync()
    {
        _desktop.Signals = new PolicySignals(OnBattery: true);
        await UntilAsync(async () => await EvalAsync(View, "orcussolarsystemwallpapermachine.status().fpsCap") == "30", "배터리", 3);
        _desktop.Signals = new PolicySignals(EnergySaver: true, OnBattery: true);
        await UntilAsync(async () => await EvalAsync(View, "orcussolarsystemwallpapermachine.status().fpsCap") == "15", "절전 모드", 3);
        _desktop.Signals = new PolicySignals();
        await UntilAsync(async () => await EvalAsync(View, "orcussolarsystemwallpapermachine.status().fpsCap === null") == "True", "전원 연결", 3);
        Add("배터리와 절전 모드에서 FPS를 낮춤", _app.Layers.IsRendering, "30, 15, 제한 없음");
    }

    /// <summary>오래 쉬면 브라우저 프로세스까지 끝나고, 돌아오면 스스로 다시 띄운다.</summary>
    private async Task DeepSleepAsync()
    {
        using var browser = Process.GetProcessById((int)View.Web.BrowserProcessId);
        nint window = _app.Layers.Layers[0].Window.Handle;
        _app.DeepSleepUnit = TimeSpan.FromMilliseconds(100);
        _app.UserPaused = true;
        await UntilAsync(() => _app.Layers.IsAsleep, "딥슬립", 6);
        await UntilAsync(() => browser.HasExited, "브라우저 프로세스 종료", 8);
        using var self = Process.GetCurrentProcess();
        Color at = PixelAt(_app.Layers.Layers[0], new PixelRect(_desktop.Screen.Left, _desktop.Screen.Top, _desktop.Screen.Right, _desktop.Screen.Bottom), null);
        Add("딥슬립: 화면 프로세스를 끝내고 그림만 남김", _app.Layers.Layers[0].Window.Handle == window && !_desktop.InputRegistered && _desktop.RegisteredHotkey is null,
            $"상주 프로그램의 전용 메모리 {self.PrivateMemorySize64 / 1048576}MB, 가운데 색 {at.R},{at.G},{at.B}");
        _app.DeepSleepUnit = TimeSpan.FromMinutes(1);
        var watch = Stopwatch.StartNew();
        _app.UserPaused = false;
        await UntilAsync(() => _app.Layers.IsRendering && _desktop.InputRegistered, "깨어남", 10);
        long waited = watch.ElapsedMilliseconds;
        await UntilAsync(() => View.Session.HitRegions?.Regions.Any(r => r.Id == "jupiter") == true, "다시 그리기", 3);
        await Task.Delay(300);
        await ClickAsync(Center("jupiter"));
        await UntilAsync(() => _app.Panel.IsShown, "깨어난 뒤 패널", 6);
        Add("딥슬립에서 깨어나 다시 조작됨", _desktop.Order == "아이콘>레이어>배경", $"{waited}ms");
        await ClickAsync(Empty());
        await UntilAsync(() => !_app.Panel.IsOpen, "패널 닫기", 2);
    }

    private async Task SuspendAsync()
    {
        await ClickAsync(Center("jupiter"));
        await UntilAsync(() => _app.Panel.IsShown, "패널", 4);
        _desktop.Signals = new PolicySignals(Fullscreen: true);
        await UntilAsync(() => View.Web.IsSuspended, "일시 중단", 4);
        Add("전체 화면: 입력 해제와 TrySuspend", !_desktop.InputRegistered && !_app.Layers.IsRendering && !_app.Panel.IsOpen, _app.Status);
        _desktop.Signals = new PolicySignals();
        var watch = Stopwatch.StartNew();
        await UntilAsync(() => _app.Layers.IsRendering && _desktop.InputRegistered, "재개", 7);
        long waited = watch.ElapsedMilliseconds;
        await UntilAsync(async () => await EvalAsync(View, "orcussolarsystemwallpapermachine.status().paused") == "False", "화면 재개", 2);
        await UntilAsync(async () => await EvalAsync(View, "orcussolarsystemwallpapermachine.status().renderer") == (_webGl ? "webgl2" : "canvas2d"), "그래픽 복구", 3);
        Add("전체 화면이 끝나면 재개", waited >= 2500, $"{waited}ms 뒤(3초 지켜봄)");
        await Task.Delay(600);
        await CaptureAsync(View, "resumed");
        await ClickAsync(Center("jupiter"));
        await UntilAsync(() => _app.Panel.IsShown, "재개 뒤 패널", 4);
        Add("재개 뒤에도 조작됨", true, "패널이 열림");
        await ClickAsync(Empty());
    }

    private async Task PauseAsync()
    {
        _app.UserPaused = true;
        await UntilAsync(() => View.Web.IsSuspended, "사용자 멈춤", 5);
        Layer layer = _app.Layers.Layers[0];
        Color at = PixelAt(layer, Find("sun"), "paused.png");
        Add("쉬는 동안 창이 마지막 화면을 그림", _desktop.Children(layer.Window.Handle).All(c => !c.Visible) && at.R > 120 && File.Exists(_files.SnapshotPath), $"태양 자리의 색 {at.R},{at.G},{at.B}");
        _app.UserPaused = false;
        await UntilAsync(() => _app.Layers.IsRendering && _desktop.InputRegistered, "다시 시작", 3);
    }

    private async Task ExplorerRestartAsync()
    {
        _desktop.KillShell();
        await UntilAsync(() => _app.Layers.Layers.Count == 0, "레이어 정리", 3);
        Add("Explorer가 끝나면 물러남", _app.Layers.State == BindingState.WaitingShell && !_desktop.InputRegistered && !_files.HasLock, _app.Status);
        await Task.Delay(500);
        _desktop.StartShell();
        var watch = Stopwatch.StartNew();
        _app.OnNotice(NoticeWindow.TaskbarCreated, 0, 0);
        await UntilAsync(() => _app.Layers.IsLive && _desktop.InputRegistered, "재결합", 15);
        Add("Explorer가 다시 뜨면 재결합", _desktop.Order == "아이콘>레이어>배경", $"{watch.ElapsedMilliseconds}ms, {_desktop.Order}");
        nint window = _app.Layers.Layers[0].Window.Handle;
        _app.OnNotice(NoticeWindow.TaskbarCreated, 0, 0);
        await Task.Delay(700);
        Add("배율 변경의 TaskbarCreated에는 그대로", _app.Layers.IsLive && _app.Layers.Layers[0].Window.Handle == window, "창을 다시 만들지 않음");
    }

    private async Task RefusedAsync()
    {
        _desktop.AcceptsLayers = false;
        _app.Rebind();
        await UntilAsync(() => _app.Layers.State == BindingState.Backoff && !_app.Layers.IsStarting, "결합 실패", 3);
        Add("결합하지 못하면 바탕화면을 그대로 둠", _desktop.Order == "아이콘>배경" && !_files.HasLock && !_desktop.InputRegistered && _app.Layers.Layers.Count == 0, $"{_desktop.Order}, {_app.Status}");
        _desktop.AcceptsLayers = true;
        await UntilAsync(() => _app.Layers.IsLive && _desktop.InputRegistered, "다시 결합", 10);
        Add("물러났다가 스스로 다시 결합", _desktop.Order == "아이콘>레이어>배경", _desktop.Order);
    }

    private async Task CrashAsync()
    {
        int frames = 0;
        View.Session.FirstFrame += _ => frames++;
        await KillPageAsync();
        await UntilAsync(() => frames > 0, "충돌 뒤 새로 고침", 10);
        await Task.Delay(400);
        await ClickAsync(Center("jupiter"));
        await UntilAsync(() => _app.Panel.IsShown, "충돌 뒤 패널", 5);
        Add("화면 프로세스가 죽으면 스스로 복구", _app.Layers.IsLive, "새로 고친 화면에서 다시 조작됨");
        await ClickAsync(Empty());
    }

    /// <summary>잇따라 죽으면 마지막 화면을 멈춘 채로 보여 주고, 사용자가 다시 붙이면 살아난다.</summary>
    private async Task StaticAsync()
    {
        PixelRect sun = Find("sun");
        int frames = 0;
        View.Session.FirstFrame += _ => frames++;
        await KillPageAsync();
        await UntilAsync(() => frames > 0, "두 번째 새로 고침", 10);
        await KillPageAsync();
        await UntilAsync(() => _app.Layers.IsStatic, "정적 화면", 5);
        Layer layer = _app.Layers.Layers[0];
        Color at = PixelAt(layer, sun, null);
        Add("잇따라 죽으면 마지막 화면으로 대신함", layer.View is null && at.R > 120 && !_desktop.InputRegistered && _desktop.Order == "아이콘>레이어>배경", $"{_app.Status}, 태양 자리의 색 {at.R},{at.G},{at.B}");
        _app.Rebind();
        await UntilAsync(() => _app.Layers.IsLive && _desktop.InputRegistered, "정적 화면에서 복귀", 10);
        Add("다시 붙이면 움직이는 화면으로 돌아옴", !_app.Layers.IsStatic, _app.Status);
    }

    private async Task KillPageAsync()
    {
        Task<string> crash = View.Web.CallDevToolsProtocolMethodAsync("Page.crash", "{}");
        _ = crash.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default); // 늦게 온 실패는 기록에 남기지 않는다
        try
        {
            await crash.WaitAsync(TimeSpan.FromMilliseconds(500));
        }
        catch (Exception ex) when (ex is TimeoutException or System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException)
        {
            // 응답할 프로세스가 죽었으므로 답이 오지 않거나 실패로 온다.
        }
    }

    private async Task ResizeAsync()
    {
        nint window = _app.Layers.Layers[0].Window.Handle;
        _desktop.Screen = _desktop.Screen with { Right = _desktop.Screen.Left + 1600, Bottom = _desktop.Screen.Top + 900 };
        const int displayChange = 0x7E;
        _app.OnNotice(displayChange, 0, 0);
        await UntilAsync(async () => await EvalAsync(View, "innerWidth + 'x' + innerHeight") == "1600x900", "해상도 변경", 4);
        await UntilAsync(() => Find("neptune").Right > 0 || Find("sun").Left - _desktop.Screen.Left > 700, "다시 배치", 3);
        Add("해상도가 바뀌면 창을 유지한 채 맞춤", _app.Layers.Layers[0].Window.Handle == window && _app.Layers.IsLive, "1600x900");
        await CaptureAsync(View, "resized");
    }

    private void Quit()
    {
        nint window = _app.Layers.Layers[0].Window.Handle;
        _app.Quit();
        Add("종료하면 원래 계층", _desktop.Order == "아이콘>배경" && !_desktop.IsWindow(window) && !_files.HasLock && !_desktop.InputRegistered, _desktop.Order);
        Add("마지막 화면 저장", File.Exists(_files.SnapshotPath) && LayerWindow.SizeOf(File.ReadAllBytes(_files.SnapshotPath)) is not null, "run\\snapshot.png");
    }

    /// <summary>기록에 남은 오류를 확인한다. 화면 프로세스 충돌은 일부러 낸 것이다.</summary>
    private void CheckLog(string logDir)
    {
        string newest = new DirectoryInfo(logDir).GetFiles("*.log").OrderBy(f => f.LastWriteTimeUtc).Last().FullName;
        using var reader = new StreamReader(new FileStream(newest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        string[] lines = reader.ReadToEnd().Split('\n');
        int from = Array.FindLastIndex(lines, l => l.Contains("\"app.start\""));
        string[] bad = [.. lines.Skip(from).Where(l =>
            (l.Contains("\"@l\":\"Error\"") || l.Contains("\"@l\":\"Fatal\"") || l.Contains("ipc.reject") || l.Contains("ui.error") || l.Contains("ui.hang")) && !l.Contains("RenderProcessExited"))];
        Add("기록에 오류 없음", bad.Length == 0, bad.Length == 0 ? $"{lines.Length - from}줄" : string.Join(" / ", bad.Take(5)));
    }

    // ── 도구 ─────────────────────────────────────────────────────────

    private UiView View => _app.Layers.Layers[0].View!;

    private void Add(string name, bool ok, string detail) => _checks.Add(new Check(name, ok, detail));

    /// <summary>천체의 화면 사각형.</summary>
    private PixelRect Find(string id)
    {
        HitRegion region = View.Session.HitRegions?.Regions.FirstOrDefault(r => r.Id == id) ?? throw new InvalidOperationException($"화면에 {id}가 없다.");
        PixelRect bounds = _app.Layers.Layers[0].Target.Bounds;
        int x = bounds.Left + (int)region.Cx, y = bounds.Top + (int)region.Cy, r = (int)region.R;
        return new PixelRect(x - r, y - r, x + r, y + r);
    }

    /// <summary>
    /// 천체의 위치가 멈출 때까지 기다린다. 시점은 0.6초 동안 움직이고 위치는 0.1초마다 오므로, 정해진 시간만 기다리면 컴퓨터가 바쁠 때 옛 위치를 읽는다.
    /// </summary>
    private async Task SettledAsync()
    {
        var watch = Stopwatch.StartNew();
        int epoch;
        do
        {
            epoch = View.Session.HitRegions?.Epoch ?? -1;
            await Task.Delay(300);
        }
        while ((epoch == -1 || View.Session.HitRegions?.Epoch != epoch) && watch.Elapsed < StepLimit);
    }

    private async Task<double> ZoomAsync() => double.Parse(await EvalAsync(View, "orcussolarsystemwallpapermachine.status().aim.zoom"), CultureInfo.InvariantCulture);

    private double SavedZoom() => _app.Setting<JsonObject>("view.camera")["zoom"]!.Deserialize<double>();

    private static void SendTo(nint window, int message, nint wParam, nint lParam) => DesktopNative.SendMessageTimeout(window, (uint)message, wParam, lParam, 0, 1000, out _);

    private static nint Pack(int x, int y) => (nint)(((y & 0xFFFF) << 16) | (x & 0xFFFF));

    /// <summary>설정 창에서 이름표가 <paramref name="label"/>인 확인란을 누른다.</summary>
    private static Task<string> ToggleAsync(UiView window, string label) =>
        EvalAsync(window, $"document.getElementById([...document.querySelectorAll('.row label')].find(l => l.textContent === '{label}').htmlFor).click()");

    private PixelPoint Center(string id) => Find(id) is var r ? new PixelPoint((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2) : default;

    /// <summary>천체도 아이콘도 없는 자리(오른쪽 위 귀퉁이).</summary>
    private PixelPoint Empty() => new(_desktop.Screen.Right - 6, _desktop.Screen.Top + 6);

    private async Task ClickAsync(PixelPoint at)
    {
        _desktop.Move(at);
        await Task.Delay(60);
        if (_desktop.WindowAt(at) != _app.Panel.Handle)
            _desktop.ForegroundWindow = _desktop.Progman;
        _desktop.Press(at);
        await Task.Delay(40);
        _desktop.Release(at);
    }

    /// <summary>레이어 창이 스스로 그린 그림에서 <paramref name="rect"/> 가운데의 색.</summary>
    private Color PixelAt(Layer layer, PixelRect rect, string? saveAs)
    {
        PixelRect bounds = layer.Target.Bounds;
        using Bitmap picture = SelfTestDesktop.Capture(layer.Window.Handle, bounds.Width, bounds.Height);
        if (saveAs is not null)
            picture.Save(Path.Combine(_outDir, saveAs));
        return picture.GetPixel(((rect.Left + rect.Right) / 2) - bounds.Left, ((rect.Top + rect.Bottom) / 2) - bounds.Top);
    }

    private static async Task<string> EvalAsync(UiView view, string script) =>
        JsonSerializer.Deserialize<JsonElement>(await view.Web.ExecuteScriptAsync(script).WaitAsync(StepLimit)).ToString();

    private async Task CaptureAsync(UiView view, string name)
    {
        await using FileStream file = File.Create(Path.Combine(_outDir, name + ".png"));
        await view.Web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file).WaitAsync(StepLimit);
    }

    private static Task UntilAsync(Func<bool> condition, string what, double seconds) => UntilAsync(() => Task.FromResult(condition()), what, seconds);

    private static async Task UntilAsync(Func<Task<bool>> condition, string what, double seconds)
    {
        var watch = Stopwatch.StartNew();
        while (!await condition())
        {
            if (watch.Elapsed.TotalSeconds > seconds)
                throw new TimeoutException($"{what}: {seconds.ToString(CultureInfo.InvariantCulture)}초를 넘김");
            await Task.Delay(30);
        }
    }
}
