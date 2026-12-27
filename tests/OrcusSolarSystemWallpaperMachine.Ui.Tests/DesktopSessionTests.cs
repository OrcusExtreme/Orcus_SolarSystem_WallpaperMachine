using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Ipc;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

/// <summary>바탕화면 레이어와 상세 패널의 대화: 역할, 배치, 포인터, 일시 중단.</summary>
public class DesktopSessionTests
{
    private static JsonObject Object(string json) => JsonNode.Parse(json)!.AsObject();

    private static string[] Types(UiFixture ui) => [.. ui.Sent.Select(m => m["type"]!.GetValue<string>())];

    private static void AssertContracts(UiFixture ui) =>
        Assert.All(ui.Sent, m => SchemaFiles.AssertValid($"ipc/{m["type"]!.GetValue<string>()}", m["payload"]));

    public static TheoryData<UiRole, string, string, bool> Permissions
    {
        get
        {
            (string Type, string Payload, UiRole[] Allowed)[] rows =
            [
                ("ui.firstFrame", """{"msSinceNavigation":1}""", [UiRole.Preview, UiRole.Layer]),
                ("ui.hitRegions.sync", """{"monitorId":"m","epoch":1,"regions":[],"tooltipSizePx":{"w":1,"h":1}}""", [UiRole.Preview, UiRole.Layer]),
                ("ui.ephem.requestRange", """{"bodies":["earth"],"jdFrom":2461000,"jdTo":2462000,"priority":"interactive"}""", [UiRole.Preview, UiRole.Layer]),
                ("ui.error.report", """{"code":"SCRIPT","message":"x","stackHash":null,"fatal":false}""", [UiRole.Preview, UiRole.Layer, UiRole.Panel, UiRole.Settings]),
                ("ui.settings.patch", """{"patch":{"view.preset":"kuiper"}}""", [UiRole.Preview, UiRole.Settings]),
                ("ui.command", """{"name":"time.pause","args":{}}""", [UiRole.Preview, UiRole.Settings]),
                ("ui.command", """{"name":"panel.pin","args":{"pinned":true}}""", [UiRole.Panel]),
                ("ui.command", """{"name":"link.open","args":{"linkId":"source.horizons"}}""", [UiRole.Panel, UiRole.Settings]),
                ("ui.command", """{"name":"settings.close","args":{}}""", [UiRole.Settings]),
                ("ui.command", """{"name":"settings.reset","args":{}}""", [UiRole.Settings]),
                ("ui.camera.changed", """{"zoom":2,"x":0,"y":0}""", [UiRole.Layer]),
                ("ui.command", """{"name":"panel.close","args":{}}""", [UiRole.Panel]),
                ("ui.command", """{"name":"panel.selectBody","args":{"bodyId":"mars"}}""", [UiRole.Panel]),
                ("ui.panel.resize", """{"heightCssPx":10}""", [UiRole.Panel]),
            ];
            var data = new TheoryData<UiRole, string, string, bool>();
            foreach ((string type, string payload, UiRole[] allowed) in rows)
            {
                foreach (UiRole role in Enum.GetValues<UiRole>())
                    data.Add(role, type, payload, allowed.Contains(role));
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Permissions))]
    public void Each_page_can_send_only_what_its_role_needs(UiRole role, string type, string payload, bool allowed)
    {
        using var ui = new UiFixture(role);

        ui.Receive(type, Object(payload));

        Assert.Equal(allowed ? [] : ["role"], ui.Rejected);
    }

    [Theory]
    [InlineData("preview")]
    [InlineData("panel")]
    [InlineData("admin")]
    public void A_page_cannot_claim_another_role(string claimed)
    {
        using var ui = new UiFixture(UiRole.Layer);

        ui.Receive("ui.ready", UiFixture.ReadyAs(claimed));

        Assert.Single(ui.Rejected);
        Assert.Empty(ui.Sent);
    }

    [Fact]
    public void The_layer_gets_its_layout_and_selection_even_if_they_were_set_before_it_was_ready()
    {
        using var ui = new UiFixture(UiRole.Layer);
        ui.Session.SetLayout(new UiLayout("DISPLAY1", new(24, 24, 1800, 900), new(0, 0, 1920, 1032), [new(0, 0, 90, 90)]));
        ui.Session.SetSelection("mars");
        ui.Session.SendPointer(UiPointerKind.Tooltip, "mars", 1);
        Assert.Empty(ui.Sent);

        ui.Ready();

        AssertContracts(ui);
        Assert.Equal(["host.hello", "host.settings.sync", "host.catalog.sync", "host.layout.sync", "host.selection.sync", "host.time.sync"], Types(ui).Take(6));
        Assert.Equal("layer", ui.Payloads("host.hello").Single()["role"]!.GetValue<string>());
        JsonObject layout = ui.Payloads("host.layout.sync").Single();
        Assert.Equal(1800, layout["safeZonePx"]!["w"]!.GetValue<int>());
        Assert.Equal(90, layout["iconRectsPx"]![0]!["h"]!.GetValue<int>());
        Assert.Equal("mars", ui.Payloads("host.selection.sync").Single()["bodyId"]!.GetValue<string>());
        Assert.DoesNotContain("host.pointer.event", Types(ui)); // 지나간 움직임은 다시 보내지 않는다
    }

    [Fact]
    public void Pointer_events_match_the_contract()
    {
        using var ui = new UiFixture(UiRole.Layer);
        ui.Ready();
        ui.Sent.Clear();

        ui.Session.SendPointer(UiPointerKind.Hover, "pluto", 2);
        ui.Session.SendPointer(UiPointerKind.Tooltip, "pluto", 2);
        ui.Session.SendPointer(UiPointerKind.Press, "pluto", 1);
        ui.Session.SendPointer(UiPointerKind.Leave, null, 1);

        AssertContracts(ui);
        Assert.Equal(["hover", "tooltip", "press", "leave"], ui.Payloads("host.pointer.event").Select(p => p["kind"]!.GetValue<string>()));
    }

    [Fact]
    public void The_panel_shows_what_was_asked_before_it_was_ready()
    {
        using var ui = new UiFixture(UiRole.Panel);
        ui.Session.OpenDetail("mars");
        ui.Session.OpenPicker(["pluto", "charon"]);

        ui.Ready();

        AssertContracts(ui);
        JsonObject panel = Assert.Single(ui.Payloads("host.panel.open"));
        Assert.Equal("host.panel.open", Types(ui)[^1]); // 자료가 모두 간 뒤에 연다
        Assert.Equal(["pluto", "charon"], panel["candidates"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.DoesNotContain("host.selection.sync", Types(ui));

        ui.Sent.Clear();
        ui.Session.OpenDetail("mars");
        AssertContracts(ui);
        Assert.Equal("detail", ui.Payloads("host.panel.open").Single()["mode"]!.GetValue<string>());
    }

    [Fact]
    public void A_panel_opened_while_suspended_is_shown_once_after_resuming()
    {
        using var ui = new UiFixture(UiRole.Panel);
        ui.Ready();
        ui.Session.OpenDetail("mars");
        ui.Session.Suspend(releaseGpu: false);
        ui.Session.OpenDetail("saturn");
        ui.Sent.Clear();

        ui.Session.Resume();
        Assert.Equal("saturn", ui.Payloads("host.panel.open").Single()["bodyId"]!.GetValue<string>());

        ui.Session.Suspend(releaseGpu: false);
        ui.Sent.Clear();
        ui.Session.Resume();
        Assert.Empty(ui.Payloads("host.panel.open")); // 닫혀 있던 패널의 내용을 다시 그리지 않는다
    }

    [Fact]
    public void The_picker_list_has_a_limit()
    {
        using var ui = new UiFixture(UiRole.Panel);
        ui.Ready();
        ui.Session.OpenPicker(Enumerable.Repeat("mars", 40));

        AssertContracts(ui);
        Assert.Equal(UiSession.MaxCandidates, ui.Payloads("host.panel.open").Single()["candidates"]!.AsArray().Count);
    }

    [Fact]
    public void Panel_requests_reach_the_host_but_unknown_bodies_do_not()
    {
        using var ui = new UiFixture(UiRole.Panel);
        var requests = new List<PanelRequest>();
        ui.Session.PanelRequested += requests.Add;

        ui.Receive("ui.command", Object("""{"name":"panel.selectBody","args":{"bodyId":"nobody"}}"""));
        ui.Receive("ui.command", Object("""{"name":"panel.selectBody","args":{"bodyId":"mars"}}"""));
        ui.Receive("ui.panel.resize", Object("""{"heightCssPx":640}"""));
        ui.Receive("ui.command", Object("""{"name":"panel.close","args":{}}"""));

        Assert.Equal(["range"], ui.Rejected);
        Assert.Equal([new PanelSelectBody("mars"), new PanelResize(640), new PanelClose()], requests);
    }

    [Fact]
    public void Pinning_keeps_the_content_and_travels_with_the_next_body()
    {
        using var ui = new UiFixture(UiRole.Panel);
        ui.Ready();
        ui.Session.SetPinned(false, show: true);
        Assert.Empty(ui.Payloads("host.panel.open")); // 아직 띄운 것이 없다

        ui.Session.OpenDetail("mars");
        ui.Session.SetPinned(true, show: true);
        ui.Session.OpenDetail("venus");
        ui.Session.SetPinned(false, show: false);
        ui.Session.OpenDetail("earth");

        AssertContracts(ui);
        Assert.Equal(
            [("mars", false), ("mars", true), ("venus", true), ("earth", false)],
            ui.Payloads("host.panel.open").Select(p => (p["bodyId"]!.GetValue<string>(), p["pinned"]!.GetValue<bool>())));
    }

    [Fact]
    public void View_gestures_and_limits_match_the_contract()
    {
        using var ui = new UiFixture(UiRole.Layer);
        ui.Session.SetPolicy(new UiPolicy(30, ReducedMotion: false));
        ui.Ready();
        Assert.Equal(30, ui.Payloads("host.policy.sync").Single()["fpsCap"]!.GetValue<int>());
        ui.Sent.Clear();

        ui.Session.ZoomView(1.25, 900, 400);
        ui.Session.PanView(-12, 30);
        ui.Session.ResetView();
        ui.Session.SetCamera(new UiCamera(4, 0.5, -0.25));
        ui.Session.SetPolicy(new UiPolicy(30, ReducedMotion: false)); // 그대로면 보내지 않는다
        ui.Session.SetPolicy(new UiPolicy(null, ReducedMotion: true));

        AssertContracts(ui);
        Assert.Equal(["zoom", "pan", "home"], ui.Payloads("host.camera.gesture").Select(p => p["kind"]!.GetValue<string>()));
        Assert.Equal("""{"zoom":4,"x":0.5,"y":-0.25}""", ui.Payloads("host.camera.sync").Single().ToJsonString());
        Assert.Null(ui.Payloads("host.policy.sync").Single()["fpsCap"]);
    }

    [Fact]
    public void A_view_changed_while_suspended_arrives_once_on_resume()
    {
        using var ui = new UiFixture(UiRole.Layer);
        ui.Ready();
        ui.Session.Suspend(releaseGpu: false);
        ui.Session.ZoomView(2, 0, 0);
        ui.Session.SetCamera(new UiCamera(9, 0, 0));
        ui.Session.SetCamera(new UiCamera(3, 0, 0));
        ui.Sent.Clear();

        ui.Session.Resume();
        Assert.Equal(3, ui.Payloads("host.camera.sync").Single()["zoom"]!.GetValue<double>());
        Assert.Empty(ui.Payloads("host.camera.gesture"));

        ui.Session.Suspend(releaseGpu: false);
        ui.Sent.Clear();
        ui.Session.Resume();
        Assert.Empty(ui.Payloads("host.camera.sync"));
    }

    [Fact]
    public void The_layer_reports_the_view_the_user_chose()
    {
        using var ui = new UiFixture(UiRole.Layer);
        UiCamera? seen = null;
        ui.Session.CameraChanged += c => seen = c;

        ui.Receive("ui.camera.changed", Object("""{"zoom":12.5,"x":-3.25,"y":0.5}"""));

        Assert.Equal(new UiCamera(12.5, -3.25, 0.5), seen);
    }

    [Fact]
    public void The_settings_window_gets_no_catalog_or_positions()
    {
        using var ui = new UiFixture(UiRole.Settings);
        ui.Session.SetStatus(new UiAppStatus("0.1.0", "실행 중", "ok", "off"));

        ui.Ready();
        ui.Session.SyncSegments(["mars"]);

        AssertContracts(ui);
        Assert.Equal(["host.hello", "host.settings.sync", "host.app.status", "host.time.sync"], Types(ui));
    }

    [Fact]
    public void Requests_from_the_settings_window_reach_the_host()
    {
        using var ui = new UiFixture(UiRole.Settings);
        var requests = new List<UiMessage>();
        ui.Session.SettingsRequested += requests.Add;
        ui.Session.LinkRequested += id => requests.Add(new LinkOpen(id));
        ui.Ready();

        ui.Receive("ui.command", Object("""{"name":"settings.reset","args":{}}"""));
        ui.Receive("ui.command", Object("""{"name":"link.open","args":{"linkId":"source.horizons"}}"""));
        ui.Receive("ui.command", Object("""{"name":"settings.close","args":{}}"""));
        ui.Receive("ui.command", Object("""{"name":"time.set","args":{"utcMs":0}}"""));
        ui.Session.Toast("link.rejected");

        Assert.Equal([new SettingsReset(), new LinkOpen("source.horizons"), new SettingsClose()], requests);
        Assert.Equal(0, ui.Clock.Read().Utc.ToUnixTimeMilliseconds());
        AssertContracts(ui);
    }

    [Theory]
    [InlineData("ko")]
    [InlineData("en")]
    public void The_chosen_language_is_sent_with_the_settings(string locale)
    {
        using var ui = new UiFixture(UiRole.Layer);
        ui.Settings.Patch(new JsonObject { ["general.language"] = locale });

        ui.Ready();

        Assert.Equal(locale, ui.Payloads("host.hello").Single()["locale"]!.GetValue<string>());
        Assert.Equal(locale, ui.Payloads("host.settings.sync").Single()["locale"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_is_sent_to_a_suspended_page_and_it_catches_up_on_resume(bool releaseGpu)
    {
        using var ui = new UiFixture(UiRole.Layer);
        ui.Ready();
        ui.Session.SetLayout(new UiLayout("DISPLAY1", new(0, 0, 100, 100), new(0, 0, 100, 100), []));
        ui.Sent.Clear();

        ui.Session.Suspend(releaseGpu);
        ui.Session.Suspend(releaseGpu);
        Assert.Equal(["host.lifecycle"], Types(ui));
        Assert.Equal(releaseGpu, ui.Payloads("host.lifecycle").Single()["releaseGpu"]!.GetValue<bool>());
        Assert.False(ui.Session.IsReady);

        ui.Sent.Clear();
        ui.Settings.Patch(new JsonObject { ["view.preset"] = "deep" });
        ui.Session.SyncSettings();
        ui.Session.SyncTime();
        ui.Session.SyncSegments(["mars", "sun"]);
        ui.Session.SyncSegments(["io"]);
        ui.Session.SetSelection("mars");
        ui.Session.SendPointer(UiPointerKind.Hover, "mars", 1);
        ui.Time.Advance(TimeSpan.FromMinutes(5));
        ui.Session.Tick();
        Assert.Empty(ui.Sent); // 쉬는 WebView에 보낸 메시지는 깨어날 때 한꺼번에 쏟아진다

        ui.Session.Resume();
        AssertContracts(ui);
        Assert.Equal(["host.lifecycle", "host.settings.sync", "host.layout.sync", "host.selection.sync", "host.time.sync"], Types(ui).Take(5));
        Assert.Equal(["io", "mars"], ui.Payloads("host.ephem.segment").Select(s => s["bodyId"]!.GetValue<string>()).Order());
        Assert.Equal("resume", ui.Payloads("host.lifecycle").Single()["phase"]!.GetValue<string>());
        Assert.Equal("deep", ui.Payloads("host.settings.sync").Single()["settings"]!["view.preset"]!.GetValue<string>());
        Assert.True(ui.Payloads("host.time.sync").Single()["discontinuity"]!.GetValue<bool>());
        ui.Sent.Clear();
        ui.Session.Resume();
        Assert.Empty(ui.Sent);
    }

    [Fact]
    public void A_page_that_reloads_while_suspended_gets_everything_on_resume()
    {
        using var ui = new UiFixture(UiRole.Layer);
        ui.Session.Suspend(releaseGpu: false);
        ui.Ready();
        Assert.Empty(ui.Sent);

        ui.Session.Resume();

        AssertContracts(ui);
        Assert.Equal(["host.lifecycle", "host.hello", "host.settings.sync", "host.catalog.sync"], Types(ui).Take(4));
    }

    [Fact]
    public void Updated_positions_and_moved_bodies_are_reported()
    {
        using var ui = new UiFixture(UiRole.Layer);
        ui.Ready();
        ui.Sent.Clear();
        int changes = 0;
        ui.Session.RegionsChanged += () => changes++;

        ui.Session.SyncSegments(["earth", "sun", "nobody"]);
        ui.Receive("ui.hitRegions.sync", Object("""{"monitorId":"layer","epoch":1,"regions":[{"id":"sun","cx":1,"cy":2,"r":3,"z":0}],"tooltipSizePx":{"w":1,"h":1}}"""));

        Assert.Equal(["earth"], ui.Payloads("host.ephem.segment").Select(s => s["bodyId"]!.GetValue<string>()));
        Assert.Equal((1, "sun"), (changes, ui.Session.HitRegions!.Regions.Single().Id));
    }
}
