using System.Text.Json;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Core.Threading;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Ipc;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>
/// 바탕화면의 시점을 설정에 저장한다. 끄는 동안 초당 여러 번 바뀌므로 조용해진 뒤에 한 번만 쓴다. UI 스레드에서만 부른다.
/// </summary>
/// <param name="post">타이머 스레드에서 UI 스레드로 일을 넘긴다.</param>
internal sealed class CameraKeeper(SettingsService settings, Action<Action> post, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(500), Longest = TimeSpan.FromSeconds(3);

    private Debouncer? _save;
    private UiCamera? _pending, _own;

    /// <summary>지금 보이는 시점.</summary>
    public UiCamera Current { get; private set; } = Read(settings);

    /// <summary>화면에서 시점을 바꿨다.</summary>
    public void Report(UiCamera camera)
    {
        (Current, _pending) = (camera, camera);
        _save ??= new Debouncer(Quiet, () => post(Save), time, Longest);
        _save.Signal();
    }

    /// <summary>아직 쓰지 않은 시점을 지금 쓴다. 끝내기 전에도 부른다.</summary>
    public void Save()
    {
        if (_pending is not { } camera)
            return;
        (_pending, _own) = (null, camera);
        Write(camera);
    }

    /// <summary>설정이 바뀐 뒤에 부른다. 보이는 범위나 축척이 바뀌면 옛 시점은 뜻이 없으므로 처음으로 되돌린다.</summary>
    /// <returns>화면에 알려야 하는 시점. 화면이 스스로 바꾼 것을 저장했을 뿐이면 null.</returns>
    public UiCamera? OnSettings(IReadOnlyList<string> keys)
    {
        if (!keys.Contains(SettingKeys.Camera) && (keys.Contains(SettingKeys.Preset) || keys.Contains(SettingKeys.ScaleLaw)))
        {
            Forget();
            Current = UiCamera.Home;
            Write(UiCamera.Home);
            return UiCamera.Home;
        }

        if (!keys.Contains(SettingKeys.Camera) || Read(settings) is var saved && saved == _own)
            return null;
        Forget();
        return Current = saved;
    }

    public void Dispose() => _save?.Dispose();

    private void Forget()
    {
        (_pending, _own) = (null, null);
        _save?.Cancel();
    }

    private void Write(UiCamera camera) => settings.Patch(new JsonObject
    {
        [SettingKeys.Camera] = new JsonObject { ["zoom"] = camera.Zoom, ["x"] = camera.X, ["y"] = camera.Y },
    });

    private static UiCamera Read(SettingsService settings)
    {
        JsonObject value = settings.Get<JsonObject>(SettingKeys.Camera);
        return new UiCamera(value["zoom"].Deserialize<double>(), value["x"].Deserialize<double>(), value["y"].Deserialize<double>());
    }
}
