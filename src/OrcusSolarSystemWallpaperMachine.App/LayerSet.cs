using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Desktop.Layout;
using OrcusSolarSystemWallpaperMachine.Desktop.Policy;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>모니터 하나를 덮는 창과 그 안의 화면.</summary>
internal sealed class Layer(LayerTarget target, LayerWindow window) : IDisposable
{
    public LayerTarget Target { get; private set; } = target;

    public LayerWindow Window => window;

    /// <summary>아직 만들지 않았거나 만들 수 없었으면 null. 그동안 창이 마지막 화면을 보여 준다.</summary>
    public UiView? View { get; set; }

    public void Resize(LayerTarget next)
    {
        Target = next;
        View?.Fit(next.Bounds.Width, next.Bounds.Height);
    }

    public void Dispose()
    {
        View?.Dispose();
        View = null;
        window.Dispose();
    }
}

/// <summary>
/// 바탕화면에 들어간 레이어의 일생: 결합, 화면 띄우기, 점검과 복구, 일시 중단, 원복. UI 스레드에서만 쓴다.
/// 레이어 창을 먼저 바탕화면에 넣고 그 안에 WebView를 만든다. 실제 25H2에서 확인한 순서다(docs/PHASE0_RESULTS.md V-01).
/// </summary>
internal sealed class LayerSet(
    IDesktopEnvironment environment, RunFiles files, UiFactory factory, Func<string> monitorMode, SynchronizationContext ui, TimeProvider time, ILogger log)
{
    private const int MaxCrashes = 3;
    private static readonly TimeSpan FirstFrameTimeout = TimeSpan.FromSeconds(20), SnapshotDelay = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan CrashWindow = TimeSpan.FromMinutes(5), StaticRetry = TimeSpan.FromMinutes(5);
    private static readonly DesktopTopology Nothing = new(DesktopTopologyKind.NoShell, 0, 0, 0, 0);

    private readonly LayerBinder _binder = new(environment.Shell);
    private readonly BindingMachine _machine = new();
    private readonly Queue<TimeSpan> _crashes = new();
    private IReadOnlyList<Layer> _layers = [];
    private CancellationTokenSource? _attempt; // 결합하거나 화면을 띄우는 중이면 null이 아니다
    private RenderGate? _gate;
    private PolicyDecision _policy = new(PolicyState.Active, true, true, true, false, false);
    private TimeSpan? _staticUntil;
    private bool _asleep;

    /// <summary>레이어, 화면, 상태 가운데 무엇이든 바뀌었다.</summary>
    public event Action? Changed;

    /// <summary>천체가 움직였다.</summary>
    public event Action? SceneChanged;

    /// <summary>한 화면에서 시점을 바꿨다.</summary>
    public event Action<UiSession, UiCamera>? CameraChanged;

    public IReadOnlyList<Layer> Layers => _layers;

    public DesktopTopology Topology { get; private set; } = Nothing;

    public BindingState State => _machine.State;

    public bool IsStarting => _attempt is not null;

    /// <summary>화면을 띄우지 못해 마지막 그림을 대신 보여 주고 있다.</summary>
    public bool IsStatic => _staticUntil is not null;

    /// <summary>결합했고 화면이 돌고 있다(쉬는 중 포함).</summary>
    public bool IsLive => State == BindingState.Bound && !IsStarting && !IsStatic && _gate is not null;

    /// <summary>오래 쉬어 화면 프로세스까지 끝냈다. 창은 마지막 그림을 보여 준 채로 남아 있다.</summary>
    public bool IsAsleep => _asleep;

    /// <summary>진행 중인 일시 중단과 재개. 자동 점검이 기다린다.</summary>
    public Task Settled => _gate?.Settled ?? Task.CompletedTask;

    public bool IsRendering => IsLive && _gate!.Rendering;

    private TimeSpan Now => time.GetElapsedTime(0);

    public void Start()
    {
        Do(_machine.Start());
        Changed?.Invoke();
    }

    /// <summary>레이어를 빼고 배경을 되돌린다.</summary>
    public void Stop()
    {
        _machine.Stop();
        Drop();
        Changed?.Invoke();
    }

    /// <summary>처음부터 다시 결합한다(모니터 구성이나 설정이 바뀌었을 때, 사용자가 요청했을 때).</summary>
    public void Restart()
    {
        if (State == BindingState.Stopped)
            return;
        Drop();
        _crashes.Clear();
        Start();
    }

    /// <summary>쉬는 동안에는 새로 결합하지 않는다. 미뤄 둔 결합은 <see cref="Tick"/>이 이어서 한다.</summary>
    public void Apply(PolicyDecision policy)
    {
        _policy = policy;
        if (IsLive)
            _gate!.Request(policy.Render, policy.KeepImage, policy.ReleaseGpu);
        else if (_asleep && policy.Render)
            Begin();
        Doze();
    }

    /// <summary>
    /// 딥슬립: 화면을 모두 없애 브라우저 프로세스가 끝나게 한다. 대신 보여 줄 그림이 없으면 일시 중단에 머문다.
    /// 일시 중단이 끝나기 전에 없애지 않도록, 아직이면 <see cref="Tick"/>에서 다시 본다.
    /// </summary>
    private void Doze()
    {
        if (!_policy.DeepSleep || !IsLive || _gate!.Rendering || !Settled.IsCompleted || !_layers.All(l => l.Window.Backdrop is not null))
            return;
        DisposeViews();
        factory.Reset();
        _asleep = true;
        log.Event(LogEventLevel.Information, "layer.sleep");
        Changed?.Invoke();
    }

    /// <summary>1초마다 부른다.</summary>
    public void Tick()
    {
        if (IsStarting)
            return;
        if (State == BindingState.Bound)
        {
            if (!IsLive && (_staticUntil is null || Now >= _staticUntil))
                Begin();
            Doze();
        }
        else if (State != BindingState.Stopped)
        {
            Do(_machine.Tick(Now, environment.Shell.Detect().Kind is not (DesktopTopologyKind.NoShell or DesktopTopologyKind.Unknown)));
        }
    }

    /// <summary>5초마다 부른다. 다른 프로그램이나 Explorer가 레이어를 옮겼으면 고친다.</summary>
    public void Inspect()
    {
        if (State != BindingState.Bound)
            return;
        DesktopTopology now = environment.Shell.Detect();
        (Layer Layer, LayerFault Fault)[] found = [.. _layers.Select(l => (l, _binder.Inspect(l.Window.Handle, Topology, now, l.Target.Bounds)))];
        LayerFault all = found.Aggregate(LayerFault.None, (sum, f) => sum | f.Fault);
        if (all == LayerFault.None)
            Topology = now; // 배경 그림을 바꾸면 WorkerW가 새로 생긴다
        else
            log.Event(LogEventLevel.Warning, "layer.fault", ("fault", all.ToString()), ("topology", now.Kind.ToString()));

        BindingAction action = _machine.Inspected(all);
        if (action == BindingAction.Repair)
        {
            bool repaired = found.Where(f => f.Fault != LayerFault.None).All(f => _binder.Repair(f.Layer.Window.Handle, now, f.Layer.Target.Bounds, f.Fault));
            log.Event(LogEventLevel.Information, "layer.repair", ("ok", repaired));
            action = repaired ? BindingAction.None : _machine.Failed(false, Now);
        }

        if (action != BindingAction.None)
        {
            Do(action);
            Changed?.Invoke();
        }
    }

    /// <summary>작업 표시줄이 새로 만들어졌다(Explorer 재시작, 주 모니터 배율 변경).</summary>
    public void TaskbarCreated()
    {
        bool healthy = _layers.Count > 0 && environment.Shell.Detect().Parent == Topology.Parent && _layers.All(l => environment.Shell.IsWindow(l.Window.Handle));
        log.Event(LogEventLevel.Information, "shell.restart", ("layerHealthy", healthy));
        BindingAction action = _machine.TaskbarCreated(healthy);
        if (!healthy)
            Drop();
        Do(action);
        Changed?.Invoke();
    }

    /// <summary>해상도, 배율, 작업 영역이 바뀌었을 수 있다. 같은 모니터면 창만 옮기고, 구성이 달라졌으면 다시 결합한다.</summary>
    public void Relayout()
    {
        if (_layers.Count == 0)
            return;
        IReadOnlyList<LayerTarget> targets = Targets();
        if (!targets.Select(t => t.Id).SequenceEqual(_layers.Select(l => l.Target.Id)))
        {
            Restart();
            return;
        }

        DesktopTopology now = environment.Shell.Detect();
        foreach ((Layer layer, LayerTarget target) in _layers.Zip(targets).Where(p => p.First.Target != p.Second).ToArray())
        {
            log.Event(LogEventLevel.Information, "layer.resize", ("monitor", target.Id), ("w", target.Bounds.Width), ("h", target.Bounds.Height), ("scale", target.Scale));
            bool moved = layer.Target.Bounds != target.Bounds;
            layer.Resize(target);
            if (moved && !_binder.Repair(layer.Window.Handle, now, target.Bounds, LayerFault.Bounds))
            {
                Restart();
                return;
            }
        }

        Changed?.Invoke();
    }

    /// <summary>화면 좌표가 놓인 레이어.</summary>
    public Layer? At(PixelPoint at) => _layers.FirstOrDefault(l => l.Target.Bounds.Contains(at));

    private IReadOnlyList<LayerTarget> Targets() => LayerTarget.For(monitorMode(), environment.Monitors(), environment.Taskbar());

    private void Do(BindingAction action)
    {
        switch (action)
        {
            case BindingAction.Bind:
                Begin();
                break;
            case BindingAction.Degrade:
                log.Event(LogEventLevel.Error, "layer.degraded", ("failures", _machine.Failures));
                Drop();
                break;
            case BindingAction.Drop:
                Drop();
                break;
        }
    }

    /// <summary>결합하고 화면을 띄운다. 이미 결합해 있으면 화면만 다시 띄운다.</summary>
    private async void Begin()
    {
        if (IsStarting || !_policy.Render)
            return;
        var attempt = new CancellationTokenSource();
        _attempt = attempt;
        Changed?.Invoke();
        string? problem = null;
        bool shellMissing = false;
        try
        {
            if (_layers.Count == 0)
            {
                DesktopTopology topology = await Task.Run(_binder.Prepare);
                attempt.Token.ThrowIfCancellationRequested();
                shellMissing = topology.Kind == DesktopTopologyKind.NoShell;
                problem = LayerBinder.CanHost(topology) ? Attach(topology) : $"topology:{topology.Kind}";
                log.Event(
                    problem is null ? LogEventLevel.Information : LogEventLevel.Warning, "layer.bind",
                    ("topology", topology.Kind.ToString()), ("layers", _layers.Count), ("problem", problem));
            }

            problem ??= await ShowAsync(attempt.Token);
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested)
        {
            return; // 취소한 쪽이 레이어를 정리했다
        }
        catch (Exception ex)
        {
            log.Event(LogEventLevel.Error, "layer.bind.fail", ex);
            problem = ex.GetType().Name;
        }
        finally
        {
            if (_attempt == attempt)
                _attempt = null;
        }

        if (problem is null)
        {
            _machine.Succeeded();
            Apply(_policy);
        }
        else
        {
            Drop();
            Do(_machine.Failed(shellMissing, Now));
        }

        Changed?.Invoke();
    }

    /// <returns>실패한 단계. 성공하면 null.</returns>
    private string? Attach(DesktopTopology topology)
    {
        IReadOnlyList<LayerTarget> targets = Targets();
        if (targets.Count == 0)
            return "monitors";
        // 결합하는 도중에 죽어도 다음 실행이나 감시 프로그램이 알 수 있게 먼저 표시한다.
        LayerLock mark = LayerLock.ForCurrentProcess();
        files.WriteLock(mark);
        var layers = new List<Layer>();
        (_layers, Topology) = (layers, topology);
        foreach (LayerTarget target in targets)
        {
            var layer = new Layer(target, new LayerWindow(target.Bounds) { Backdrop = ReadSnapshot(target.Bounds) });
            layers.Add(layer);
            if (_binder.Attach(layer.Window.Handle, topology, target.Bounds) is { } step)
                return step;
            layer.Window.Destroyed += () => ui.Post(_ => OnDestroyed(layer), null);
        }

        files.WriteLock(mark with { Topology = topology.Kind.ToString(), Parent = topology.Parent, Layers = [.. layers.Select(l => (long)l.Window.Handle)] });
        return null;
    }

    /// <summary>레이어마다 화면을 만들고 첫 프레임을 기다린다.</summary>
    /// <returns>화면도 마지막 그림도 보여 줄 수 없으면 이유, 아니면 null.</returns>
    private async Task<string?> ShowAsync(CancellationToken token)
    {
        (_staticUntil, _asleep) = (null, false);
        using var show = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            await Task.WhenAll(_layers.Select(l => ShowAsync(l, show.Token))).WaitAsync(FirstFrameTimeout, time, token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            log.Event(LogEventLevel.Error, "webview.start.fail", ex);
            await show.CancelAsync();
            factory.Reset();
            return BecomeStatic() ? null : "webview";
        }

        _gate = new RenderGate(() => [.. _layers.Select(l => l.View).OfType<UiView>()], ex => log.Event(LogEventLevel.Error, "webview.suspend.fail", ex));
        KeepFirstImage(_gate);
        return null;
    }

    private async Task ShowAsync(Layer layer, CancellationToken token)
    {
        UiView view = await factory.CreateAsync(layer.Window.Handle, UiRole.Layer, layer.Target.Bounds.Width, layer.Target.Bounds.Height);
        if (token.IsCancellationRequested)
        {
            view.Dispose(); // 기다리는 동안 레이어가 없어졌거나 포기했다
            return;
        }

        layer.View = view;
        view.ImageKept = png => KeepImage(layer, png);
        view.Failed += browserGone => ui.Post(_ => OnViewFailed(layer, view, browserGone), null);
        view.Session.RegionsChanged += () => SceneChanged?.Invoke();
        view.Session.CameraChanged += camera => CameraChanged?.Invoke(view.Session, camera);
        Changed?.Invoke(); // 페이지가 열리기 전에 배치를 정해 둔다
        view.Open();
        await view.FirstFrame;
    }

    private void OnDestroyed(Layer layer)
    {
        if (!_layers.Contains(layer))
            return;
        log.Event(LogEventLevel.Warning, "layer.destroyed", ("monitor", layer.Target.Id));
        BindingAction action = _machine.ShellLost();
        Drop();
        Do(action);
        Changed?.Invoke();
    }

    private void OnViewFailed(Layer layer, UiView view, bool browserGone)
    {
        if (layer.View != view)
            return;
        while (_crashes.Count > 0 && Now - _crashes.Peek() > CrashWindow)
            _crashes.Dequeue();
        _crashes.Enqueue(Now);
        if (_crashes.Count >= MaxCrashes)
        {
            // 같은 자리에서 자꾸 죽는다. 바탕화면을 깜박이게 하는 대신 마지막 화면을 멈춘 채로 보여 준다.
            _crashes.Clear();
            CancelAttempt();
            factory.Reset();
            if (BecomeStatic())
                _machine.Succeeded();
            else
                Do(_machine.GiveUp(Now));
        }
        else if (browserGone)
        {
            CancelAttempt();
            DisposeViews();
            factory.Reset();
            Begin();
        }
        else
        {
            view.Reload();
        }

        Changed?.Invoke();
    }

    /// <returns>모든 레이어에 보여 줄 그림이 있으면 true.</returns>
    private bool BecomeStatic()
    {
        DisposeViews();
        if (!_layers.All(l => l.Window.Backdrop is not null))
            return false;
        _staticUntil = Now + StaticRetry;
        log.Event(LogEventLevel.Warning, "layer.static");
        return true;
    }

    private void Drop()
    {
        CancelAttempt();
        if (_layers.Count > 0)
        {
            foreach (Layer layer in _layers)
            {
                _binder.Detach(layer.Window.Handle, Topology);
                layer.Dispose();
            }

            log.Event(LogEventLevel.Information, "layer.detach", ("layers", _layers.Count));
            files.DeleteLock();
        }

        (_layers, Topology, _gate, _staticUntil, _asleep) = ([], Nothing, null, null, false);
    }

    private void DisposeViews()
    {
        _gate = null;
        foreach (Layer layer in _layers)
        {
            layer.View?.Dispose();
            layer.View = null;
        }
    }

    private void CancelAttempt()
    {
        _attempt?.Cancel();
        _attempt = null;
    }

    // ── 마지막 화면 ──

    /// <summary>첫 화면이 자리를 잡으면 한 장 남긴다. 다음에 켤 때 이 그림으로 시작한다.</summary>
    private async void KeepFirstImage(RenderGate gate)
    {
        await Task.Delay(SnapshotDelay, time);
        await KeepImagesAsync(gate);
    }

    /// <summary>마지막 화면을 지금 모습으로 바꾼다. 화면을 보지 않는 동안 딥슬립에 들어가면 깨어날 때 이 그림이 먼저 보인다.</summary>
    public async void RefreshImages()
    {
        if (IsRendering)
            await KeepImagesAsync(_gate!);
    }

    private async Task KeepImagesAsync(RenderGate gate)
    {
        foreach (UiView view in _layers.Select(l => l.View).OfType<UiView>().ToArray())
        {
            if (_gate == gate && gate.Rendering)
                await view.KeepImageAsync();
        }
    }

    private void KeepImage(Layer layer, byte[] png)
    {
        if (!_layers.Contains(layer))
            return;
        layer.Window.Backdrop = png;
        if (layer != _layers[0])
            return;
        try
        {
            string temporary = files.SnapshotPath + ".tmp";
            File.WriteAllBytes(temporary, png);
            File.Move(temporary, files.SnapshotPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Event(LogEventLevel.Warning, "snapshot.save.fail", ex);
        }
    }

    /// <summary>크기가 같은 모니터에서만 쓴다. 다른 크기에 늘리면 글자가 뭉개진다.</summary>
    private byte[]? ReadSnapshot(PixelRect bounds)
    {
        try
        {
            byte[]? png = File.Exists(files.SnapshotPath) ? File.ReadAllBytes(files.SnapshotPath) : null;
            return png is not null && LayerWindow.SizeOf(png) == new Size(bounds.Width, bounds.Height) ? png : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
