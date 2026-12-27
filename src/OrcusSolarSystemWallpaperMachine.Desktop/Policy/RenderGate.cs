namespace OrcusSolarSystemWallpaperMachine.Desktop.Policy;

/// <summary>쉬게 할 수 있는 화면 하나. WebView2의 일시 중단은 숨긴 화면에만 걸 수 있다.</summary>
internal interface ISuspendableView
{
    /// <summary>쉬는 동안 대신 보여 줄 그림을 남긴다.</summary>
    Task KeepImageAsync();

    /// <summary>화면에 그리기를 멈추라고 알린다.</summary>
    void NotifySuspending(bool releaseGpu);

    void Hide();

    /// <summary>TrySuspendAsync. 실패해도 숨긴 상태로는 남는다.</summary>
    Task<bool> TrySuspendAsync();

    /// <summary>Resume한 뒤 다시 보이게 하고 전체 상태를 다시 보낸다. 쉬는 화면에는 이것보다 먼저 메시지를 보내면 안 된다.</summary>
    void Wake();
}

/// <summary>
/// 화면의 일시 중단과 재개(§8.3). 중단은 여러 단계를 기다려야 하므로 그사이에 마음이 바뀌면 마지막 요청대로 끝낸다.
/// 메모리 목표 수준(MemoryUsageTargetLevel)은 함께 쓰지 않는다. 중단한 화면의 메모리는 브라우저가 스스로 줄인다.
/// UI 스레드에서만 부른다.
/// </summary>
/// <param name="views">지금 있는 화면.</param>
/// <param name="failed">단계가 실패했을 때. 다음 요청 때 다시 시도한다.</param>
internal sealed class RenderGate(Func<IReadOnlyList<ISuspendableView>> views, Action<Exception> failed)
{
    private bool _wanted = true, _keepImage, _releaseGpu, _busy;

    /// <summary>모든 화면이 그리는 중이면 true.</summary>
    public bool Rendering { get; private set; } = true;

    /// <summary>진행 중인 작업. 시험과 종료에서 기다린다.</summary>
    public Task Settled { get; private set; } = Task.CompletedTask;

    public void Request(bool render, bool keepImage, bool releaseGpu)
    {
        (_wanted, _keepImage, _releaseGpu) = (render, keepImage, releaseGpu);
        if (!_busy)
            Settled = SettleAsync();
    }

    private async Task SettleAsync()
    {
        _busy = true;
        try
        {
            while (Rendering != _wanted)
            {
                if (_wanted)
                {
                    Rendering = true;
                    foreach (ISuspendableView view in views())
                        view.Wake();
                }
                else
                {
                    await SuspendAsync();
                }
            }
        }
        catch (Exception ex)
        {
            failed(ex);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task SuspendAsync()
    {
        IReadOnlyList<ISuspendableView> all = views();
        if (_keepImage)
            await Task.WhenAll(all.Select(v => v.KeepImageAsync()));
        if (_wanted)
            return; // 그림을 남기는 동안 다시 그리라는 요청이 왔다. 아직 아무것도 멈추지 않았다.
        Rendering = false;
        foreach (ISuspendableView view in all)
        {
            view.NotifySuspending(_releaseGpu);
            view.Hide();
        }

        await Task.WhenAll(all.Select(v => v.TrySuspendAsync()));
    }
}
