using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Samples;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Ipc;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ui.Tests;

internal static class SchemaFiles
{
    public static bool IsValid(string name, JsonNode? value) => Evaluate(name, value).IsValid;

    public static void AssertValid(string name, JsonNode? value)
    {
        EvaluationResults result = Evaluate(name, value);
        Assert.True(result.IsValid, $"{name}: {string.Join(" / ", result.Details.Where(d => d.HasErrors).SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation} {e.Value}")).Take(5))}");
    }

    private static EvaluationResults Evaluate(string name, JsonNode? value) =>
        JsonSchema.FromText(File.ReadAllText(Repo.PathOf("contracts", name + ".schema.json"))).Evaluate(value, new EvaluationOptions { OutputFormat = OutputFormat.List });

    public static double[] Deserialize(this JsonNode node) => JsonSerializer.Deserialize<double[]>(node)!;
}

public class IpcTests
{
    private static JsonObject Object(string json) => JsonNode.Parse(json)!.AsObject();

    private static string Code(string source, string json, UiRole role = UiRole.Preview) =>
        UiMessageParser.Parse(source, json, role) is { IsOk: false } r ? r.Error.Code : "ok";

    /// <summary>계약 검사에서 쓸 역할. 그 메시지를 보낼 수 있는 역할을 고른다.</summary>
    private static UiRole RoleOf(string type, string payload) =>
        type == "ui.camera.changed" ? UiRole.Layer
        : payload.Contains("\"settings.", StringComparison.Ordinal) ? UiRole.Settings
        : type == "ui.panel.resize" || payload.Contains("panel.", StringComparison.Ordinal) || payload.Contains("link.", StringComparison.Ordinal) ? UiRole.Panel
        : UiRole.Preview;

    [Fact]
    public void Ready_sends_the_whole_state_in_order_and_every_message_matches_the_contract()
    {
        using var ui = new UiFixture();

        IReadOnlyList<JsonObject> sent = ui.Ready();

        Assert.Equal(["host.hello", "host.settings.sync", "host.catalog.sync", "host.time.sync"], sent.Take(4).Select(m => m["type"]!.GetValue<string>()));
        Assert.All(sent.Skip(4), m => Assert.Equal("host.ephem.segment", m["type"]!.GetValue<string>()));
        Assert.Equal(Enumerable.Range(1, sent.Count), sent.Select(m => m["seq"]!.GetValue<int>()));
        foreach (JsonObject message in sent)
        {
            SchemaFiles.AssertValid("ipc/envelope", message);
            SchemaFiles.AssertValid($"ipc/{message["type"]!.GetValue<string>()}", message["payload"]);
        }
    }

    [Fact]
    public void Segments_cover_every_body_that_has_a_position()
    {
        using var ui = new UiFixture();
        ui.Ready();

        Dictionary<string, JsonObject> segments = ui.Payloads("host.ephem.segment").ToDictionary(s => s["bodyId"]!.GetValue<string>());
        string[] unknown = [.. ui.Bodies.Bodies.Where(b => b.Moon?.Mode == MoonMode.Schematic).Select(b => b.Id)];

        Assert.Equal(7, unknown.Length);
        Assert.Equal(ui.Bodies.Bodies.Select(b => b.Id).Except(unknown).Except(["sun"]).Order(), segments.Keys.Order());
        foreach (JsonObject s in segments.Values)
        {
            int n = s["n"]!.GetValue<int>();
            double start = s["jdStart"]!.GetValue<double>(), end = start + (s["stepDays"]!.GetValue<double>() * (n - 1));
            Assert.InRange(ui.Now, start, end);
            Assert.InRange(n, 2, UiSession.MaxSamples);
            Assert.Equal(n * 6, SegmentEncoder.FromBase64(s["dataB64"]!.GetValue<string>()).Length);
        }
    }

    [Fact]
    public void Unknown_numbers_and_names_travel_as_null()
    {
        using var ui = new UiFixture();
        ui.Ready();
        JsonObject catalog = ui.Payloads("host.catalog.sync").Single();

        Assert.Equal(18, catalog["bodies"]!.AsArray().Count);
        Assert.Equal(15, catalog["moons"]!.AsArray().Count);
        foreach (string id in new[] { "orcus", "quaoar", "gonggong", "sedna" })
        {
            JsonNode body = catalog["bodies"]!.AsArray().Single(b => b!["id"]!.GetValue<string>() == id)!;
            Assert.True(body["physical"]!.AsObject().ContainsKey("radiusKm"));
            Assert.Null(body["physical"]!["radiusKm"]);
            Assert.Null(body["physical"]!["massKg"]);
        }

        Assert.Equal(35, catalog["constellations"]!["names"]!.AsObject().Count(n => n.Value!["ko"] is null));
    }

    [Theory]
    [InlineData("http://app.orcussolarsystemwallpapermachine.example/preview.html")]
    [InlineData("https://app.orcussolarsystemwallpapermachine.example.evil.test/preview.html")]
    [InlineData("https://app.orcussolarsystemwallpapermachine.example:8443/preview.html")]
    [InlineData("https://user@app.orcussolarsystemwallpapermachine.example/")]
    [InlineData("file:///C:/ui/preview.html")]
    [InlineData("about:blank")]
    [InlineData("")]
    public void Messages_from_any_other_origin_are_rejected(string source)
    {
        using var ui = new UiFixture();

        ui.Session.Receive(source, ui.Message("ui.ready", UiFixture.ReadyPayload));

        Assert.Equal(["origin"], ui.Rejected);
        Assert.Empty(ui.Sent);
    }

    public static TheoryData<string, string> ValidMessages => new()
    {
        { "ui.firstFrame", """{"msSinceNavigation":12.5}""" },
        { "ui.hitRegions.sync", """{"monitorId":"preview","epoch":1,"regions":[{"id":"sun","cx":1,"cy":2.5,"r":24,"z":0}],"tooltipSizePx":{"w":300,"h":120}}""" },
        { "ui.settings.patch", """{"patch":{"view.preset":"kuiper"}}""" },
        { "ui.ephem.requestRange", """{"bodies":["earth"],"jdFrom":2461000,"jdTo":2462000,"priority":"interactive"}""" },
        { "ui.error.report", """{"code":"SCRIPT","message":"x","stackHash":null,"fatal":false}""" },
        { "ui.command", """{"name":"time.set","args":{"utcMs":3360528000000}}""" },
        { "ui.command", """{"name":"time.play","args":{"rate":-2629800}}""" },
        { "ui.command", """{"name":"time.pause","args":{}}""" },
        { "ui.command", """{"name":"time.step","args":{"unit":"month","count":-1}}""" },
        { "ui.command", """{"name":"panel.close","args":{}}""" },
        { "ui.command", """{"name":"panel.selectBody","args":{"bodyId":"mars"}}""" },
        { "ui.command", """{"name":"panel.pin","args":{"pinned":true}}""" },
        { "ui.command", """{"name":"link.open","args":{"linkId":"mission.voyager_1"}}""" },
        { "ui.command", """{"name":"settings.close","args":{}}""" },
        { "ui.command", """{"name":"settings.reset","args":{}}""" },
        { "ui.camera.changed", """{"zoom":12.5,"x":-3.25,"y":0}""" },
        { "ui.panel.resize", """{"heightCssPx":612.5}""" },
    };

    [Theory]
    [MemberData(nameof(ValidMessages))]
    public void Host_and_schema_accept_the_same_messages(string type, string payload)
    {
        using var ui = new UiFixture();

        Assert.Equal("ok", Code(UiFixture.Source, ui.Message(type, Object(payload)), RoleOf(type, payload)));
        SchemaFiles.AssertValid($"ipc/{type}", Object(payload));
    }

    public static TheoryData<string, string, string> InvalidMessages => new()
    {
        { "ui.firstFrame", """{"msSinceNavigation":-1}""", "range" },
        { "ui.firstFrame", """{"msSinceNavigation":1,"extra":true}""", "payload" },
        { "ui.firstFrame", "{}", "payload" },
        { "ui.firstFrame", """{"msSinceNavigation":"12"}""", "payload" },
        { "ui.settings.patch", """{"patch":{}}""", "range" },
        { "ui.settings.patch", """{"patch":null}""", "payload" },
        { "ui.ephem.requestRange", """{"bodies":[],"jdFrom":2461000,"jdTo":2462000,"priority":"interactive"}""", "range" },
        { "ui.ephem.requestRange", """{"bodies":["earth"],"jdFrom":2461000,"jdTo":2462000,"priority":"now"}""", "range" },
        { "ui.hitRegions.sync", """{"monitorId":"p","epoch":1,"regions":[{"id":"sun","cx":1,"cy":2,"r":0,"z":0}],"tooltipSizePx":{"w":1,"h":1}}""", "range" },
        { "ui.command", """{"name":"time.set","args":{"utcMs":4133980800000}}""", "range" },
        { "ui.command", """{"name":"time.set","args":{}}""", "payload" },
        { "ui.command", """{"name":"time.play","args":{"rate":0}}""", "range" },
        { "ui.command", """{"name":"time.play","args":{"rate":7}}""", "range" },
        { "ui.command", """{"name":"time.pause","args":{"rate":1}}""", "payload" },
        { "ui.command", """{"name":"time.step","args":{"unit":"day","count":-2147483648}}""", "range" },
        { "ui.command", """{"name":"app.quit","args":{}}""", "command" },
        { "ui.command", """{"name":"panel.close","args":{"bodyId":"mars"}}""", "payload" },
        { "ui.command", """{"name":"panel.selectBody","args":{}}""", "payload" },
        { "ui.command", """{"name":"panel.selectBody","args":{"bodyId":null}}""", "payload" },
        { "ui.command", """{"name":"panel.pin","args":{}}""", "payload" },
        { "ui.command", """{"name":"panel.pin","args":{"pinned":1}}""", "payload" },
        { "ui.command", """{"name":"link.open","args":{"linkId":"https://evil.example/"}}""", "range" },
        { "ui.command", """{"name":"link.open","args":{"linkId":""}}""", "range" },
        { "ui.command", """{"name":"link.open","args":{"url":"https://nasa.gov/"}}""", "payload" },
        { "ui.command", """{"name":"settings.reset","args":{"keys":[]}}""", "payload" },
        { "ui.camera.changed", """{"zoom":0.4,"x":0,"y":0}""", "range" },
        { "ui.camera.changed", """{"zoom":1,"x":2001,"y":0}""", "range" },
        { "ui.camera.changed", """{"zoom":1,"x":0}""", "payload" },
        { "ui.panel.resize", """{"heightCssPx":-1}""", "range" },
        { "ui.panel.resize", """{"heightCssPx":100001}""", "range" },
        { "ui.panel.resize", """{"heightCssPx":10,"widthCssPx":10}""", "payload" },
    };

    [Theory]
    [MemberData(nameof(InvalidMessages))]
    public void Host_and_schema_reject_the_same_messages(string type, string payload, string code)
    {
        using var ui = new UiFixture();

        Assert.Equal(code, Code(UiFixture.Source, ui.Message(type, Object(payload)), RoleOf(type, payload)));
        Assert.False(SchemaFiles.IsValid($"ipc/{type}", Object(payload)));
    }

    [Theory]
    [InlineData("""{"v":2,"type":"ui.ready","seq":1,"ts":0,"replyTo":null,"payload":{}}""", "version")]
    [InlineData("""{"v":1,"type":"ui.unknown","seq":1,"ts":0,"replyTo":null,"payload":{}}""", "type")]
    [InlineData("""{"v":1,"type":"host.hello","seq":1,"ts":0,"replyTo":null,"payload":{}}""", "type")]
    [InlineData("""{"v":1,"type":"ui.ready","seq":1,"ts":0,"payload":{},"extra":1}""", "payload")]
    [InlineData("""{"v":1,"type":"ui.ready","seq":1,"ts":0,"replyTo":null,"payload":[]}""", "payload")]
    [InlineData("null", "payload")]
    [InlineData("not json", "payload")]
    public void Broken_envelopes_are_rejected(string json, string code) => Assert.Equal(code, Code(UiFixture.Source, json));

    [Fact]
    public void Oversized_messages_are_rejected_before_parsing()
    {
        Assert.Equal("size", Code(UiFixture.Source, new string('x', UiMessageParser.MaxBytes + 1)));
        Assert.Equal("size", Code(UiFixture.Source, new string('가', (UiMessageParser.MaxBytes / 3) + 1)));
    }

    [Fact]
    public void Flooding_is_limited_and_recovers()
    {
        using var ui = new UiFixture();
        for (int i = 0; i < 1000; i++)
            ui.Receive("ui.firstFrame", Object("""{"msSinceNavigation":1}"""));
        Assert.Equal(760, ui.Rejected.Count(c => c == "rate"));

        ui.Rejected.Clear();
        ui.Time.Advance(TimeSpan.FromSeconds(1));
        ui.Receive("ui.firstFrame", Object("""{"msSinceNavigation":1}"""));
        Assert.Empty(ui.Rejected);
    }

    [Fact]
    public void Settings_are_saved_and_echoed()
    {
        using var ui = new UiFixture();
        ui.Ready();
        ui.Sent.Clear();

        ui.Receive("ui.settings.patch", Object("""{"patch":{"view.preset":"deep","view.mode":"tilt"}}"""));

        Assert.Equal("deep", ui.Settings.Get<string>("view.preset"));
        JsonObject settings = ui.Payloads("host.settings.sync").Single()["settings"]!.AsObject();
        Assert.Equal("tilt", settings["view.mode"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("""{"patch":{"view.preset":"galaxy"}}""")]
    [InlineData("""{"patch":{"view.preset":"deep","catalog.core":"x"}}""")]
    public void Rejected_settings_change_nothing_and_restore_the_controls(string payload)
    {
        using var ui = new UiFixture();
        ui.Ready();
        ui.Sent.Clear();

        ui.Receive("ui.settings.patch", Object(payload));

        Assert.Equal(["host.toast", "host.settings.sync"], ui.Sent.Select(m => m["type"]!.GetValue<string>()));
        SchemaFiles.AssertValid("ipc/host.toast", ui.Sent[0]["payload"]);
        Assert.Equal("planets8", ui.Settings.Get<string>("view.preset"));
    }

    [Fact]
    public void Time_commands_drive_the_simulation_clock()
    {
        using var ui = new UiFixture();
        ui.Ready();
        JsonObject Last()
        {
            JsonObject payload = ui.Payloads("host.time.sync").Last();
            SchemaFiles.AssertValid("ipc/host.time.sync", payload);
            return payload;
        }

        ui.Receive("ui.command", Object("""{"name":"time.set","args":{"utcMs":0}}"""));
        Assert.Equal((0, "simulation"), (Last()["utcMs"]!.GetValue<long>(), Last()["mode"]!.GetValue<string>()));

        ui.Receive("ui.command", Object("""{"name":"time.play","args":{"rate":86400}}"""));
        ui.Time.Advance(TimeSpan.FromSeconds(10));
        ui.Receive("ui.command", Object("""{"name":"time.pause","args":{}}"""));
        Assert.Equal((10 * 86400000L, 0.0), (Last()["utcMs"]!.GetValue<long>(), Last()["rate"]!.GetValue<double>()));

        ui.Receive("ui.command", Object("""{"name":"time.step","args":{"unit":"year","count":1}}"""));
        Assert.Equal(new DateTimeOffset(1971, 1, 11, 0, 0, 0, TimeSpan.Zero), ui.Clock.Read().Utc);

        ui.Receive("ui.command", Object("""{"name":"time.reset","args":{}}"""));
        Assert.Equal("realtime", Last()["mode"]!.GetValue<string>());
    }

    [Fact]
    public void Tick_reports_a_playback_that_hit_the_end_and_otherwise_stays_quiet()
    {
        using var ui = new UiFixture();
        ui.Session.Tick();
        Assert.Empty(ui.Sent); // 화면이 준비되기 전에는 보내지 않는다
        ui.Ready();
        ui.Clock.JumpTo(SimClock.MaxUtc.AddDays(-1));
        ui.Receive("ui.command", Object("""{"name":"time.play","args":{"rate":86400}}"""));
        ui.Sent.Clear();

        ui.Time.Advance(TimeSpan.FromSeconds(0.5));
        ui.Session.Tick();
        Assert.Empty(ui.Sent);

        ui.Time.Advance(TimeSpan.FromSeconds(5));
        ui.Session.Tick();
        JsonObject stopped = ui.Payloads("host.time.sync").Single();
        Assert.Equal(0, stopped["rate"]!.GetValue<double>());
        Assert.Equal(SimClock.MaxUtc.ToUnixTimeMilliseconds(), stopped["utcMs"]!.GetValue<long>());
    }

    [Theory]
    [InlineData("1900-01-01")]
    [InlineData("2076-07-01")]
    [InlineData("2100-12-31")]
    public void Requested_ranges_always_include_the_displayed_time(string date)
    {
        using var ui = new UiFixture();
        ui.Ready();
        ui.Clock.JumpTo(DateTimeOffset.Parse(date + "T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        double jd = ui.Clock.Read().JdTdb;
        ui.Sent.Clear();

        ui.Receive("ui.ephem.requestRange", new JsonObject
        {
            ["bodies"] = new JsonArray("mercury", "sedna", "io", "vanth", "nobody", "io"), ["jdFrom"] = jd - 7000, ["jdTo"] = jd + 7000, ["priority"] = "interactive",
        });

        Assert.Empty(ui.Rejected);
        JsonObject[] segments = [.. ui.Payloads("host.ephem.segment")];
        Assert.Equal(["mercury", "sedna", "io"], segments.Select(s => s["bodyId"]!.GetValue<string>())); // 위치가 없거나 모르는 천체는 조용히 건너뛴다
        foreach (JsonObject s in segments)
        {
            SchemaFiles.AssertValid("ipc/host.ephem.segment", s);
            double start = s["jdStart"]!.GetValue<double>();
            Assert.InRange(jd, start, start + (s["stepDays"]!.GetValue<double>() * (s["n"]!.GetValue<int>() - 1)));
        }
    }

    [Fact]
    public void Ui_side_rejects_messages_it_does_not_know()
    {
        JsonArray reasons = Js.Run("""
            const ok = { v: 1, type: 'host.hello', seq: 1, ts: 0, replyTo: null, payload: {} };
            return [ok, JSON.stringify(ok), { ...ok, v: 2 }, { ...ok, type: 'ui.ready' }, { ...ok, payload: null }, { ...ok, seq: 'x' }, null, [], '{']
              .map(m => { const r = ipc.parseEnvelope(m); return r.ok ? 'ok' : r.reason; });
            """).AsArray();

        Assert.Equal(["ok", "ok", "version", "type", "envelope", "envelope", "envelope", "envelope", "json"], reasons.Select(r => r!.GetValue<string>()));
    }

    [Fact]
    public void Ui_sender_produces_envelopes_the_host_accepts()
    {
        JsonArray sent = Js.Run("""
            const out = [], send = ipc.createSender(m => out.push(m), () => 1798243200123);
            send('ui.firstFrame', { msSinceNavigation: 5 });
            send('ui.command', { name: 'time.pause', args: {} });
            return out;
            """).AsArray();

        Assert.All(sent, m => SchemaFiles.AssertValid("ipc/envelope", m));
        Assert.Equal([1, 2], sent.Select(m => m!["seq"]!.GetValue<int>()));
        Assert.All(sent, m => Assert.True(UiMessageParser.Parse(UiFixture.Source, m!.ToJsonString()).IsOk));
    }
}
