using System.Globalization;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.App;
using OrcusSolarSystemWallpaperMachine.Core.Events;
using OrcusSolarSystemWallpaperMachine.Data;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Ipc;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("ctrl+alt+z", 0x4003u, 0x5Au)]
    [InlineData("ctrl+alt+f9", 0x4003u, 0x78u)]
    [InlineData("alt+shift+0", 0x4005u, 0x30u)]
    public void A_combination_becomes_the_values_windows_wants(string text, uint modifiers, uint key) =>
        Assert.Equal(new Hotkey(modifiers, key), Hotkey.Parse(text));

    [Theory]
    [InlineData("none")]
    [InlineData("")]
    [InlineData("z")]        // 보조 키가 없으면 모든 프로그램의 입력을 빼앗는다
    [InlineData("ctrl+alt")]
    [InlineData("ctrl+z+x")]
    [InlineData("ctrl+f13")]
    public void Anything_else_registers_nothing(string text) => Assert.Null(Hotkey.Parse(text));

    /// <summary>고를 수 있는 단축키는 모두 등록할 수 있어야 한다.</summary>
    [Fact]
    public void Every_choice_in_the_settings_is_valid()
    {
        JsonNode rule = JsonNode.Parse(File.ReadAllText(Repo.PathOf("contracts", "settings.schema.json")))!["properties"]![SettingKeys.AdjustHotkey]!;

        Assert.All(rule["enum"]!.AsArray().Select(v => v!.GetValue<string>()), v => Assert.Equal(v != Hotkey.None, Hotkey.Parse(v) is not null));
        Assert.Equal("Ctrl+Alt+F9", Hotkey.Describe("ctrl+alt+f9"));
    }
}

public class ExternalLinksTests
{
    private readonly ManualTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly List<string> _opened = [];
    private bool _browser = true;

    private ExternalLinks Links(string? mission = null) => new(
        new LinkAllowlist(["nasa.gov"], new Dictionary<string, string> { ["source.nasa"] = "http://science.nasa.gov/a" }), _ => mission,
        uri =>
        {
            _opened.Add(uri.AbsoluteUri);
            return _browser;
        },
        _time);

    [Fact]
    public void Only_known_names_are_opened_and_always_over_https()
    {
        ExternalLinks links = Links("https://voyager.jpl.nasa.gov/");
        Assert.Equal(LinkResult.Opened, links.Open("source.nasa"));
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(LinkResult.Opened, links.Open("mission.voyager-2"));
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(LinkResult.Rejected, links.Open("source.other"));

        Assert.Equal(["https://science.nasa.gov/a", "https://voyager.jpl.nasa.gov/"], _opened);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://nasa.gov.example.com/")]
    [InlineData("file:///c:/windows/system32/calc.exe")]
    [InlineData("ms-settings:startupapps")]
    [InlineData("https://nasa.gov/ --flag")]
    public void An_address_outside_the_list_never_reaches_the_shell(string? address)
    {
        Assert.Equal(LinkResult.Rejected, Links(address).Open("mission.x"));
        Assert.Empty(_opened);
    }

    [Fact]
    public void Repeated_clicks_open_one_page()
    {
        ExternalLinks links = Links();
        links.Open("source.nasa");
        Assert.Equal(LinkResult.Ignored, links.Open("source.nasa"));
        _time.Advance(TimeSpan.FromSeconds(1));
        _browser = false;
        Assert.Equal(LinkResult.Failed, links.Open("source.nasa"));
        Assert.Equal(2, _opened.Count);
    }
}

public sealed class CameraKeeperTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly ManualTimeProvider _time = new(DateTimeOffset.UnixEpoch);
    private readonly SystemDatabase _db;
    private readonly SettingsService _settings;
    private readonly CameraKeeper _keeper;
    private readonly List<IReadOnlyList<string>> _changes = [];
    private readonly List<UiCamera> _shown = [];

    public CameraKeeperTests()
    {
        _db = SystemDatabase.Open(Path.Combine(_folder.Path, "app.db"), Path.Combine(_folder.Path, "cache.db"), null, _time);
        var bus = new EventBus(ex => throw ex);
        _settings = new SettingsService(_db, bus, _time);
        _keeper = new CameraKeeper(_settings, act => act(), _time);
        bus.Subscribe<SettingsChanged>(e =>
        {
            _changes.Add(e.Keys);
            if (_keeper.OnSettings(e.Keys) is { } camera)
                _shown.Add(camera);
        });
    }

    public void Dispose()
    {
        _keeper.Dispose();
        _db.Dispose();
        _folder.Dispose();
    }

    private double SavedZoom => _settings.Get<JsonObject>(SettingKeys.Camera)["zoom"]!.GetValue<double>();

    [Fact]
    public void A_gesture_is_saved_once_after_it_ends()
    {
        for (int i = 1; i <= 10; i++)
        {
            _keeper.Report(new UiCamera(i, 0, 0));
            _time.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.Empty(_changes);
        _time.Advance(TimeSpan.FromMilliseconds(400));

        Assert.Single(_changes);
        Assert.Equal(10, SavedZoom);
        Assert.Empty(_shown); // 화면이 이미 그 시점이다
    }

    [Fact]
    public void Nothing_is_lost_when_the_app_ends_in_the_middle()
    {
        _keeper.Report(new UiCamera(3, 1, -1));
        _keeper.Save();

        Assert.Equal(3, SavedZoom);
        Assert.Equal(new UiCamera(3, 1, -1), new CameraKeeper(_settings, act => act(), _time).Current);
    }

    [Fact]
    public void A_change_made_elsewhere_is_shown_and_wins_over_an_unsaved_gesture()
    {
        _keeper.Report(new UiCamera(3, 0, 0));
        _settings.Patch(new JsonObject { [SettingKeys.Camera] = new JsonObject { ["zoom"] = 5, ["x"] = 0, ["y"] = 0 } });
        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal([new UiCamera(5, 0, 0)], _shown);
        Assert.Equal((5.0, 5.0), (SavedZoom, _keeper.Current.Zoom));
    }

    [Theory]
    [InlineData(SettingKeys.Preset, "kuiper")]
    [InlineData(SettingKeys.ScaleLaw, "piecewise")]
    public void Another_range_or_scale_starts_from_home(string key, string value)
    {
        _keeper.Report(new UiCamera(8, 2, 0));
        _keeper.Save();
        _keeper.Report(new UiCamera(9, 2, 0));
        _settings.Patch(new JsonObject { [key] = value });
        _time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(1, SavedZoom);
        Assert.Equal(UiCamera.Home, _keeper.Current);
        Assert.Equal(UiCamera.Home, _shown[^1]);
    }
}

public class AppTextTests
{
    [Fact]
    public void The_tray_speaks_the_chosen_language()
    {
        Assert.Equal("끝내기", AppText.Of("ko")["끝내기", "Quit"]);
        Assert.Equal("Quit", AppText.Of("en")["끝내기", "Quit"]);
        Assert.Equal(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ko", AppText.Of("auto").English);
    }
}
