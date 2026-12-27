using System.Diagnostics;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Serilog;
using SystemBG.Core;
using SystemBG.Desktop.Binding;
using SystemBG.Desktop.Guard;
using SystemBG.Desktop.Policy;
using SystemBG.Host;
using SystemBG.Host.Desktop;
using SystemBG.Ipc;

namespace SystemBG.App;

/// <summary>
/// 상주 프로그램 전체를 화면 밖의 가짜 바탕화면(<see cref="SelfTestDesktop"/>)에서 돌려 본다.
/// 결합, 배치, 호버, 패널, 일시 중단, Explorer 재시작, 화면 프로세스 충돌, 종료를 실제 WebView2로 확인한다.
/// </summary>
internal sealed class SelfTest
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(80), StepLimit = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Check(string Name, bool Ok, string Detail);

    private readonly List<Check> _checks = [];
    private readonly SelfTestDesktop _desktop = new();
    private readonly DesktopApp _app;
    private readonly RunFiles _files;
    private readonly string _outDir;
    private readonly bool _webGl;

    private SelfTest(DesktopApp app, SelfTestDesktop desktop, RunFiles files, string outDir, bool webGl)
    {
        (_app, _desktop, _files, _outDir, _webGl) = (app, desktop, files, outDir, webGl);
        _desktop.Panel = () => app.Panel.IsShown ? (app.Panel.Handle, app.Panel.Bounds) : null;
    }

    public static int Run(EphemerisRuntime runtime, UiSources sources, AppPaths paths, RunFiles files, AppOptions options, string version, ILogger log)
    {
        var desktop = new SelfTestDesktop();
        // 같은 폴더로 다시 실행해도 처음과 같은 조건에서 시작한다.
        runtime.Settings.Reset();
        File.Delete(files.SnapshotPath);
        files.WriteLock(LayerLock.ForCurrentProcess() with { Pid = int.MaxValue }); // 지난번에 비정상 종료한 흔적
        using var app = new DesktopApp(desktop, runtime, sources, paths, files, options, version, log);
        var test = new SelfTest(app, desktop, files, options.OutDir!, !options.NoWebGl);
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
                await StepsAsync().WaitAsync(Limit);
            }
            catch (Exception ex)
            {
                Add("실행", false, $"{ex.GetType().Name}: {ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("SystemBG"))?.Trim()}");
            }

            context.ExitThread();
        };
        start.Start();
        Application.Run(context);
    }

    private async Task StepsAsync()
    {
        using var delay = new UiDelay();
        await BindAsync();
        double starting = delay.Take();
        await LayoutAsync();
        await HoverAsync();
        await PanelAsync();
        await PickerAsync();
        await DragAsync();
        await SettingsAsync();
        await SuspendAsync();
        await PauseAsync();
        await ExplorerRestartAsync();
        await RefusedAsync();
        await CrashAsync();
        await StaticAsync();
        await ResizeAsync();
        // 레이어는 Explorer 창의 자식이라 이 스레드가 오래 멈추면 바탕화면 조작도 늦어질 수 있다.
        double running = delay.Take();
        Add("UI 스레드가 오래 멈추지 않음", starting < 1000 && running < 500, $"가장 긴 멈춤: 시작할 때 {starting:0}ms, 그 뒤 {running:0}ms");
        Quit();
    }

    /// <summary>다른 스레드에서 20ms마다 일을 넘겨 UI 스레드가 받을 때까지 걸린 가장 긴 시간을 잰다.</summary>
    private sealed class UiDelay : IDisposable
    {
        private readonly SynchronizationContext _ui = SynchronizationContext.Current!;
        private readonly System.Threading.Timer _timer;
        private double _longest;

        public UiDelay() => _timer = new System.Threading.Timer(_ => Send(), null, 0, 20);

        /// <summary>지난번에 물은 뒤의 가장 긴 멈춤 [ms]. UI 스레드에서만 부른다.</summary>
        public double Take() => (_longest, _longest = 0).Item1;

        public void Dispose() => _timer.Dispose();

        private void Send()
        {
            long sent = Stopwatch.GetTimestamp();
            _ui.Post(_ => _longest = Math.Max(_longest, Stopwatch.GetElapsedTime(sent).TotalMilliseconds), null);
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
        string renderer = await EvalAsync(View, "systemBg.status().renderer");
        Add("그리는 방식", renderer == (_webGl ? "webgl2" : "canvas2d"), renderer);
        await UntilAsync(() => _desktop.InputRegistered, "입력 등록", 3);
        Add("입력 등록", true, "화면이 뜬 뒤에 등록");
    }

    private async Task LayoutAsync()
    {
        await UntilAsync(() => _app.Icons.Calibration is not null, "아이콘 보정", 5);
        var calibration = _app.Icons.Calibration!.Value;
        Add("아이콘 보정", (calibration.Dx, calibration.Dy) == (SelfTestDesktop.IconDx, SelfTestDesktop.IconDy), $"dx {calibration.Dx}, dy {calibration.Dy}, 아이콘 {_app.Icons.Map!.Rects.Count}개");
        await Task.Delay(700);
        int band = _app.Icons.Map.Rects.Max(r => r.Right) - _desktop.Screen.Left;
        JsonNode hud = JsonNode.Parse(await EvalAsync(View, "JSON.stringify(document.getElementById('hud').getBoundingClientRect())"))!;
        Add("HUD가 아이콘을 피함", hud["left"]!.GetValue<double>() >= band, $"HUD 왼쪽 {hud["left"]}, 아이콘 띠 {band}px");
        PixelRect sun = Find("sun"), neptune = Find("neptune");
        double center = ((sun.Left + sun.Right) / 2.0) - _desktop.Screen.Left;
        Add("태양계가 안전 영역 가운데", Math.Abs(center - ((band + 12 + 1280 - 24) / 2.0)) < 3, $"태양 x {center}");
        Add("해왕성이 작업 표시줄 위", neptune.Bottom < _desktop.Screen.Bottom - 48, $"해왕성 {neptune}");
        await CaptureAsync(View, "layer");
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
        await Task.Delay(800);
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
        await UntilAsync(async () => await EvalAsync(View, "systemBg.status().paused") == "False", "화면 재개", 2);
        await UntilAsync(async () => await EvalAsync(View, "systemBg.status().renderer") == (_webGl ? "webgl2" : "canvas2d"), "그래픽 복구", 3);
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
        try
        {
            await View.Web.CallDevToolsProtocolMethodAsync("Page.crash", "{}").WaitAsync(TimeSpan.FromMilliseconds(500));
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
