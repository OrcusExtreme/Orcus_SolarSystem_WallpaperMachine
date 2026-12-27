using System.Collections.Concurrent;
using System.ComponentModel;
using System.Text.Json.Nodes;
using OrcusSolarSystemWallpaperMachine.Desktop.Icons;
using OrcusSolarSystemWallpaperMachine.Desktop.Input;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Ipc;
using OrcusSolarSystemWallpaperMachine.Tests;
using OrcusSolarSystemWallpaperMachine.Ui.Tests;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

public class PointerMachineTests
{
    /// <summary>x 좌표로 나눈 가상의 바탕화면: 0~99 아이콘, 100~199 mars, 200~299 겹친 천체, 300~399 빈 곳, 그 밖은 다른 창.</summary>
    private sealed class World : IPointerWorld
    {
        public Func<PixelPoint, PointerTarget> At { get; set; } = p => p.X switch
        {
            < 100 => new(PointerSurface.Icon, BodyHit.None),
            < 200 => new(PointerSurface.Open, new BodyHit("mars", ["mars"], false)),
            < 300 => new(PointerSurface.Open, new BodyHit("pluto", ["pluto", "charon"], true)),
            < 400 => new(PointerSurface.Open, BodyHit.None),
            _ => PointerTarget.Foreign,
        };

        public PointerButtons Buttons { get; set; }

        /// <summary>시점 조작을 받아들이는가. 아이콘과 다른 창 위에서는 늘 물러난다.</summary>
        public bool View { get; set; }

        public PointerTarget Probe(PixelPoint at, string? hovered) => At(at);

        public bool AllowsView(PixelPoint at, bool wheel) => View && At(at).Surface == PointerSurface.Open;

        public PointerButtons Held() => Buttons;
    }

    private const int Icon = 50, Mars = 150, Cluster = 250, Empty = 350, Foreign = 500;

    private readonly World _world = new();
    private readonly PointerMachine _machine;
    private readonly List<string> _log = [];
    private long _now;

    public PointerMachineTests()
    {
        _machine = new PointerMachine(_world, new PointerTimings(TimeSpan.FromMilliseconds(180), 4));
        _machine.Resume(new PixelPoint(Foreign, 0), 0);
        Wait(200);
    }

    private void Note(IReadOnlyList<PointerAction> actions) => _log.AddRange(actions.Select(a => a switch
    {
        HoverBody h => $"hover {h.Id} x{h.ClusterCount}{(h.Tooltip ? " tip" : "")}",
        HoverEnded => "leave",
        PressedBody p => $"press {p.Id}",
        ClickedBody c => $"click {c.Id}",
        ClickedCluster c => $"pick {string.Join(',', c.Candidates)}",
        PressedOutside => "outside",
        ZoomView z => $"zoom {z.Delta}",
        PanView p => $"pan {p.From.X} {p.Dx},{p.Dy}",
        _ => "icons",
    }));

    /// <summary>예약한 시각마다 깨우며 시간을 보낸다.</summary>
    private void Wait(long ms)
    {
        long until = _now + ms;
        while (_machine.Deadline is { } due && due <= until)
        {
            _now = Math.Max(_now, due);
            Note(_machine.Tick(_now));
        }

        _now = until;
    }

    private void Move(int x, int y = 0) => Note(_machine.Handle(new PointerEvent(PointerEventKind.Move, PointerButtons.None, new PixelPoint(x, y), _now)));

    private void Down(int x, PointerButtons button = PointerButtons.Left)
    {
        _world.Buttons |= button;
        Note(_machine.Handle(new PointerEvent(PointerEventKind.Down, button, new PixelPoint(x, 0), _now)));
    }

    private void Up(int x, PointerButtons button = PointerButtons.Left)
    {
        _world.Buttons &= ~button;
        Note(_machine.Handle(new PointerEvent(PointerEventKind.Up, button, new PixelPoint(x, 0), _now)));
    }

    private void Wheel(int x, int delta) =>
        Note(_machine.Handle(new PointerEvent(PointerEventKind.Wheel, PointerButtons.None, new PixelPoint(x, 0), _now, delta)));

    private void Expect(params string[] actions)
    {
        Assert.Equal(actions, _log);
        _log.Clear();
    }

    [Fact]
    public void The_ring_comes_at_once_and_the_tooltip_after_the_delay()
    {
        Move(Mars);
        Expect("hover mars x1");
        Wait(179);
        Expect();
        Wait(1);
        Expect("hover mars x1 tip");
        Move(Mars + 5);
        Wait(1000);
        Expect();
    }

    [Fact]
    public void Passing_over_a_body_shows_no_tooltip()
    {
        Move(Mars);
        Wait(100);
        Move(Empty);
        Wait(1000);
        Expect("hover mars x1", "leave");
    }

    [Fact]
    public void Leaving_waits_a_moment_so_the_edge_does_not_flicker()
    {
        Move(Mars);
        Wait(200);
        _log.Clear();

        Move(Empty);
        Wait(59);
        Move(Mars); // 60ms 안에 돌아왔다
        Wait(1000);
        Expect();

        Move(Empty);
        Wait(60);
        Expect("leave");
    }

    [Theory]
    [InlineData(Icon)]
    [InlineData(Foreign)]
    public void Icons_and_other_windows_end_the_hover_at_once(int x)
    {
        Move(Mars);
        Wait(200);
        _log.Clear();

        Move(x);
        Expect("leave");
    }

    [Fact]
    public void Moving_to_another_body_switches_without_a_gap()
    {
        Move(Mars);
        Wait(200);
        _log.Clear();

        Move(Cluster);
        Wait(180);
        Expect("hover pluto x2", "hover pluto x2 tip");
    }

    [Fact]
    public void A_click_is_decided_on_release()
    {
        Move(Mars);
        Down(Mars);
        Expect("hover mars x1", "press mars");
        Wait(120);
        Up(Mars + 2);
        Expect("click mars");
    }

    [Fact]
    public void Clicking_an_overlap_asks_which_one()
    {
        Down(Cluster);
        Up(Cluster);
        Expect("hover pluto x2", "press pluto", "pick pluto,charon");
    }

    [Fact]
    public void A_drag_that_starts_on_a_body_is_a_selection_box()
    {
        Down(Mars);
        Move(Mars + 5);
        Expect("hover mars x1", "press mars", "leave");
        Move(Mars + 40);
        Up(Mars + 40);
        Expect("icons"); // 끌기로 아이콘이 옮겨졌을 수 있다
    }

    [Fact]
    public void Holding_too_long_or_releasing_elsewhere_is_not_a_click()
    {
        Down(Mars);
        Wait(1001);
        Up(Mars);
        Expect("hover mars x1", "press mars", "leave");

        Down(Mars);
        _world.At = _ => PointerTarget.Foreign; // 누르는 동안 창이 떴다
        Up(Mars);
        Expect("hover mars x1", "press mars", "leave");
    }

    [Fact]
    public void Pressing_an_icon_belongs_to_the_desktop()
    {
        Down(Icon);
        Move(Mars); // 아이콘을 천체 위로 끈다
        Move(Empty);
        Up(Empty);
        Expect("outside", "icons");
        Wait(1000);
        Expect();
    }

    [Fact]
    public void A_selection_box_on_the_empty_desktop_may_have_moved_icons()
    {
        Down(Empty);
        Up(Empty);
        Expect("outside");

        Down(Empty);
        Move(Empty + 30);
        Up(Empty + 30);
        Expect("outside", "icons");
    }

    [Fact]
    public void Presses_in_other_windows_select_nothing()
    {
        Down(Foreign);
        Up(Foreign);
        Expect("outside");
    }

    [Fact]
    public void Actions_say_where_they_happened()
    {
        IReadOnlyList<PointerAction> pressed = [.. _machine.Handle(new PointerEvent(PointerEventKind.Down, PointerButtons.Left, new PixelPoint(Cluster, 7), _now))];
        IReadOnlyList<PointerAction> clicked = [.. _machine.Handle(new PointerEvent(PointerEventKind.Up, PointerButtons.Left, new PixelPoint(Cluster + 1, 7), _now))];

        Assert.Equal(new PixelPoint(Cluster, 7), Assert.IsType<HoverBody>(pressed[0]).At);
        Assert.Equal(new PixelPoint(Cluster, 7), Assert.IsType<ClickedCluster>(clicked[0]).At);
    }

    [Fact]
    public void The_right_button_never_selects()
    {
        Move(Mars);
        Wait(200);
        _log.Clear();

        Down(Mars, PointerButtons.Right);
        Up(Mars, PointerButtons.Right);
        Expect("leave", "outside", "icons"); // 메뉴에서 정렬을 고를 수 있다
    }

    [Fact]
    public void A_second_button_cancels_the_click()
    {
        Down(Mars);
        Down(Mars, PointerButtons.Right);
        Up(Mars, PointerButtons.Right);
        Up(Mars);
        Expect("hover mars x1", "press mars", "leave");
    }

    [Fact]
    public void A_button_released_out_of_sight_does_not_stay_down()
    {
        Down(Empty, PointerButtons.Right);
        _world.Buttons = PointerButtons.None; // 잠금 화면에서 뗐다
        _log.Clear();

        Down(Mars);
        Up(Mars);
        Expect("hover mars x1", "press mars", "click mars");
    }

    [Fact]
    public void Hovering_resumes_shortly_after_a_drag()
    {
        Down(Empty);
        Move(Mars);
        Up(Mars);
        Expect("outside", "icons");
        Move(Mars + 1);
        Expect(); // 놓은 직후에는 잠깐 기다린다
        Wait(100);
        Expect("hover mars x1");
    }

    [Fact]
    public void A_body_that_moves_away_ends_the_hover_without_mouse_movement()
    {
        Move(Mars);
        Wait(200);
        _log.Clear();

        _world.At = _ => new(PointerSurface.Open, BodyHit.None);
        Note(_machine.SceneChanged(_now));
        Wait(60);
        Expect("leave");
    }

    [Fact]
    public void The_wheel_zooms_only_where_the_view_may_change()
    {
        Wheel(Empty, 120);
        Expect(); // 허락되지 않았다

        _world.View = true;
        Wheel(Empty, 120);
        Wheel(Empty, -240);
        Wheel(Icon, 120);
        Wheel(Foreign, 120);
        Expect("zoom 120", "zoom -240");
    }

    [Fact]
    public void Zooming_ends_the_hover_and_looks_again()
    {
        _world.View = true;
        Move(Mars);
        Wait(200);
        _log.Clear();

        Wheel(Mars, 120);
        Expect("leave", "zoom 120");
        Wait(100);
        Expect("hover mars x1");
    }

    [Fact]
    public void The_wheel_does_nothing_while_a_button_is_down()
    {
        _world.View = true;
        Down(Empty);
        Wheel(Empty, 120);
        Expect("outside");
    }

    [Fact]
    public void The_middle_button_drags_the_view()
    {
        _world.View = true;
        Down(Empty, PointerButtons.Middle);
        Move(Empty + 3); // 아직 끌기가 아니다
        Expect("outside");

        Move(Empty + 10, 4);
        Move(Foreign, 4); // 끄는 동안에는 다른 창 위로 가도 이어진다
        Up(Foreign, PointerButtons.Middle);
        Expect("pan 350 10,4", "pan 350 140,0", "pan 350 0,-4"); // 뗀 자리까지 옮긴다
        Move(Empty);
        Wait(1000);
        Expect();
    }

    [Theory]
    [InlineData(Icon, true)]
    [InlineData(Foreign, true)]
    [InlineData(Empty, false)]
    public void The_middle_button_is_left_alone_elsewhere(int x, bool allowed)
    {
        _world.View = allowed;
        Down(x, PointerButtons.Middle);
        Move(Mars, 30);
        Assert.DoesNotContain(_log, a => a.StartsWith("pan", StringComparison.Ordinal));
    }

    [Fact]
    public void A_middle_button_released_out_of_sight_stops_dragging()
    {
        _world.View = true;
        Down(Empty, PointerButtons.Middle);
        Move(Empty + 20);
        _world.Buttons = PointerButtons.None;
        _log.Clear();

        Move(Empty + 40); // 뗐다는 알림이 아직 줄에 있을 수 있다
        Expect("pan 350 20,0");
        Wait(121);
        Move(Empty + 60);
        Move(Empty + 80);
        Expect();
    }

    /// <summary>처리 스레드가 늦으면 밀린 이동을 볼 때 단추는 이미 올라가 있다.</summary>
    [Fact]
    public void A_quick_release_keeps_the_whole_middle_drag()
    {
        _world.View = true;
        Down(Empty, PointerButtons.Middle);
        _world.Buttons = PointerButtons.None;
        Move(Empty + 20);
        Up(Empty + 30, PointerButtons.Middle);
        Expect("outside", "pan 350 20,0", "pan 350 10,0");
    }

    [Fact]
    public void Another_button_ends_the_middle_drag()
    {
        _world.View = true;
        Down(Empty, PointerButtons.Middle);
        Move(Empty + 20);
        _log.Clear();

        Down(Empty + 20, PointerButtons.Left);
        Move(Empty + 40);
        Expect();
    }

    [Fact]
    public void Suspending_clears_everything_and_resuming_looks_again()
    {
        Move(Mars);
        Wait(200);
        Down(Mars);
        _log.Clear();

        Note(_machine.Suspend());
        Expect("leave");
        Up(Mars);
        Move(Cluster);
        Expect();

        _machine.Resume(new PixelPoint(Mars, 0), _now);
        Wait(149);
        Expect();
        Wait(1);
        Expect("hover mars x1"); // 커서가 이미 천체 위에 있다
    }
}

public class PointerQueueTests
{
    private static PointerEvent Move(int x) => new(PointerEventKind.Move, PointerButtons.None, new PixelPoint(x, 0), x);

    private static PointerEvent Down(int x) => new(PointerEventKind.Down, PointerButtons.Left, new PixelPoint(x, 0), x);

    [Fact]
    public void Moves_collapse_and_buttons_are_never_lost()
    {
        using var queue = new PointerQueue();
        for (int i = 0; i < 1000; i++)
            queue.Add(Move(i));
        queue.Add(Down(1000));
        queue.Add(Down(1001));
        queue.Add(Move(1002));
        queue.Add(Move(1003));

        Assert.Equal([999, 1000, 1001, 1003], queue.TakeAll().Select(e => e.At.X));
        Assert.Empty(queue.TakeAll());
        Assert.Equal(1004, queue.Received);
        Assert.Equal((2, 0), queue.Buttons);
    }

    /// <summary>V-06: 두 스레드가 함께 돌아도 누름과 뗌이 하나도 빠지지 않고 순서대로 나온다.</summary>
    [Fact]
    public async Task A_thousand_clicks_arrive_whole_and_in_order()
    {
        const int clicks = 1000;
        using var queue = new PointerQueue();
        Task input = Task.Run(
            () =>
            {
                for (int i = 0; i < clicks; i++)
                {
                    queue.Add(Move(i));
                    queue.Add(Down(i));
                    queue.Add(new PointerEvent(PointerEventKind.Up, PointerButtons.Left, new PixelPoint(i, 0), i));
                }
            },
            TestContext.Current.CancellationToken);

        List<PointerEvent> buttons = [];
        while (buttons.Count < clicks * 2)
        {
            bool done = input.IsCompleted;
            queue.Wait(50);
            buttons.AddRange(queue.TakeAll().Where(e => e.Kind != PointerEventKind.Move));
            Assert.False(done && buttons.Count < clicks * 2, $"{buttons.Count}개만 받음");
        }

        await input;
        Assert.Equal(Enumerable.Range(0, clicks * 2).Select(i => (i / 2, i % 2 == 0 ? PointerEventKind.Down : PointerEventKind.Up)), buttons.Select(e => (e.At.X, e.Kind)));
        Assert.Equal((clicks, clicks), queue.Buttons);
    }

    [Fact]
    public void Wheel_turns_add_up_and_keep_their_place()
    {
        static PointerEvent Wheel(int delta) => new(PointerEventKind.Wheel, PointerButtons.None, default, 0, delta);
        using var queue = new PointerQueue();
        queue.Add(Wheel(120));
        queue.Add(Wheel(120));
        queue.Add(Wheel(-30));
        queue.Add(Move(5));
        queue.Add(Wheel(-120));

        Assert.Equal([210, 0, -120], queue.TakeAll().Select(e => e.Delta));
    }

    [Theory]
    [InlineData(0x001, false, "Down Left")]
    [InlineData(0x002, false, "Up Left")]
    [InlineData(0x001, true, "Down Right")]
    [InlineData(0x008, true, "Up Left")]
    [InlineData(0x003, false, "Down Left,Up Left")] // 한 묶음에 눌림과 뗌이 함께 왔다
    [InlineData(0x005, false, "Down Left,Down Right")]
    [InlineData(0x120, false, "Up Middle,Down Extra")]
    [InlineData(0x400, false, "Wheel None")]
    [InlineData(0x411, true, "Down Right,Down Middle,Wheel None")]
    [InlineData(0x800, false, "")]                   // 가로 휠
    public void Raw_button_flags_are_decoded(int flags, bool swapped, string expected) => Assert.Equal(
        expected, string.Join(',', RawMouse.Decode((ushort)flags, 120, swapped, default, 0).Select(e => $"{e.Kind} {e.Button}")));

    [Fact]
    public void Wheel_flags_are_not_buttons() => Assert.Equal(0, RawMouse.AnyButton & 0xC00);

    [Theory]
    [InlineData(120, 120)]
    [InlineData(0xFF88, -120)]
    [InlineData(30, 30)] // 정밀 휠은 한 칸보다 잘게 알린다
    public void The_wheel_amount_is_signed(int data, int delta)
    {
        Assert.Equal(delta, Assert.Single(RawMouse.Decode(RawMouse.Wheel, (ushort)data, false, default, 0)).Delta);
        Assert.Equal(delta, LowLevelHookSource.WheelDelta((uint)data << 16));
        Assert.All(RawMouse.Decode(0x001, (ushort)data, false, default, 0), e => Assert.Equal(0, e.Delta));
    }

    [Theory]
    [InlineData(0x200, "Move None")]
    [InlineData(0x201, "Down Left")]
    [InlineData(0x205, "Up Right")]
    [InlineData(0x20B, "Down Extra")]
    [InlineData(0x20A, "Wheel None")]
    [InlineData(0x20E, null)] // 가로 휠
    public void Hook_messages_are_decoded(int message, string? expected) =>
        Assert.Equal(expected, LowLevelHookSource.Decode(message) is { } d ? $"{d.Kind} {d.Button}" : null);

    /// <summary>Raw Input 구조체의 자리가 틀리면 엉뚱한 단추를 읽는다.</summary>
    [Fact]
    public void The_raw_input_layout_matches_x64()
    {
        Assert.Equal(48, System.Runtime.InteropServices.Marshal.SizeOf<DesktopNative.RawMouseInput>());
        Assert.Equal(30, System.Runtime.InteropServices.Marshal.OffsetOf<DesktopNative.RawMouseInput>("ButtonData"));
        Assert.Equal(16, System.Runtime.InteropServices.Marshal.SizeOf<DesktopNative.RawInputDevice>());
        Assert.Equal(32, System.Runtime.InteropServices.Marshal.SizeOf<DesktopNative.LowLevelMouse>());
    }
}

public class BodyHitTesterTests
{
    private static readonly PixelRect Layer = new(-1920, 100, 0, 1180);
    private static readonly string[] Kinds = ["planet", "star", "dwarf_planet", "dwarf_candidate", "asteroid", "comet", "moon", "spacecraft", "other"];

    /// <summary>같은 배치를 화면의 hit.js와 여기서 함께 판정해 결과가 같은지 본다.</summary>
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    public void The_rules_match_the_page(double scale)
    {
        var random = new Random(20261227);
        var cases = Enumerable.Range(0, 60).Select(_ =>
        {
            var bodies = Enumerable.Range(0, random.Next(1, 7)).Select(i => new
            {
                Id = $"b{i}", Kind = Kinds[random.Next(Kinds.Length)],
                X = (double)random.Next(0, 60), Y = (double)random.Next(0, 60), R = 16.0 + random.Next(0, 12),
            }).ToArray();
            return new { Bodies = bodies, X = random.Next(0, 70), Y = random.Next(0, 70), Selected = random.Next(3) == 0 ? "b1" : null };
        }).ToArray();
        // 물리 픽셀을 화면이 쓰는 CSS px로 바꿔 넘긴다.
        JsonArray expected = Js.Run(
            """
            return input.cases.map(c => hit.hitTest(
              c.bodies.map(b => ({ ...b, x: b.x / input.scale, y: b.y / input.scale, r: b.r / input.scale })), c.x / input.scale, c.y / input.scale, c.selected));
            """, new { cases, scale }).AsArray();

        int ambiguous = 0;
        foreach (var (c, js) in cases.Zip(expected))
        {
            var map = new BodyRegions(Layer, scale, [.. c.Bodies.Select(b => new HitRegion(b.Id, b.X, b.Y, b.R, 0))], id => c.Bodies.First(b => b.Id == id).Kind);
            BodyHit hit = BodyHitTester.Test(map, new PixelPoint(Layer.Left + c.X, Layer.Top + c.Y), c.Selected);

            Assert.Equal(js!["hit"]?.GetValue<string>(), hit.Body);
            Assert.Equal(js["candidates"]!.AsArray().Select(n => n!.GetValue<string>()), hit.Candidates);
            Assert.Equal(js["ambiguous"]!.GetValue<bool>(), hit.Ambiguous);
            ambiguous += hit.Ambiguous ? 1 : 0;
        }

        Assert.InRange(ambiguous, 5, 55); // 두 경우가 모두 들어 있어야 비교에 뜻이 있다
    }

    [Fact]
    public void The_hovered_body_is_kept_a_little_past_its_edge()
    {
        var map = new BodyRegions(Layer, 1.5, [new HitRegion("mars", 100, 100, 20, 0)], _ => "planet");
        PixelPoint At(int dx) => new(Layer.Left + 100 + dx, Layer.Top + 100);

        Assert.Equal("mars", BodyHitTester.Test(map, At(20), null).Body);
        Assert.Null(BodyHitTester.Test(map, At(26), null).Body);
        Assert.Equal("mars", BodyHitTester.Test(map, At(26), null, "mars").Body);
        Assert.Null(BodyHitTester.Test(map, At(27), null, "mars").Body);
    }

    [Fact]
    public void A_body_is_located_on_the_screen()
    {
        var map = new BodyRegions(Layer, 1, [new HitRegion("mars", 100, 50, 16, 0)], _ => null);

        Assert.Equal(new PixelRect(-1836, 134, -1804, 166), map.Find("mars"));
        Assert.Null(map.Find("venus"));
    }
}

public class DesktopPointerWorldTests
{
    private const nint ListView = 3, Progman = 1, Editor = 50, Taskbar = 60;

    private sealed class Cursor : ICursorProbe
    {
        public nint Window { get; set; } = ListView;

        public nint Active { get; set; } = Editor;

        public int Key { get; set; }

        /// <summary><see cref="Key"/>와 함께 눌린 키.</summary>
        public int SecondKey { get; set; }

        public nint WindowAt(PixelPoint at) => Window;

        public nint RootOf(nint window) => window == ListView ? Progman : window;

        public string ClassOf(nint window) => window switch { Progman => "Progman", Taskbar => "Shell_TrayWnd", _ => "Editor" };

        public nint Foreground() => Active;

        public bool IsKeyDown(int key) => key == Key || key == SecondKey;

        public PointerButtons Held() => PointerButtons.None;
    }

    private sealed class NoIcons : IIconSource
    {
        public IconLayout ReadLayout(nint listView) => IconMapTests.Layout();

        public IReadOnlyList<PixelRect> ReadBounds(nint listView) => [];

        public bool IsIconAt(PixelPoint at) => true;
    }

    private static readonly PixelRect Screen = new(0, 0, 1920, 1080);
    private static readonly PixelPoint OnBody = new(1000, 500), OnIcon = new(110, 60);

    private readonly Cursor _cursor = new();
    private readonly DesktopPointerWorld _world;

    public DesktopPointerWorldTests()
    {
        var icons = new IconTracker(new NoIcons());
        icons.Refresh(ListView, 1);
        _world = new DesktopPointerWorld(_cursor, icons)
        {
            Topology = new DesktopTopology(DesktopTopologyKind.Raised, Progman, 2, ListView, 4),
            Layers = [new BodyRegions(Screen, 1, [new HitRegion("mars", 1000, 500, 20, 0), new HitRegion("venus", 110, 60, 20, 0)], _ => "planet")],
        };
    }

    [Fact]
    public void A_body_is_found_on_the_open_desktop() => Assert.Equal("mars", _world.Probe(OnBody, null).Hit.Body);

    [Theory]
    [InlineData((int)Editor)]
    [InlineData((int)Taskbar)]
    [InlineData(0)]
    public void Anything_above_the_desktop_wins(int window)
    {
        _cursor.Window = window;

        Assert.Equal(PointerTarget.Foreign, _world.Probe(OnBody, null));
    }

    [Fact]
    public void Outside_the_layers_nothing_is_ours() => Assert.Equal(PointerTarget.Foreign, _world.Probe(new PixelPoint(2000, 500), null));

    [Fact]
    public void An_icon_covers_the_body_behind_it() =>
        Assert.Equal(new PointerTarget(PointerSurface.Icon, BodyHit.None), _world.Probe(OnIcon, null));

    [Fact]
    public void A_recreated_desktop_is_recognised_by_its_class()
    {
        _world.Topology = new DesktopTopology(DesktopTopologyKind.Raised, 91, 92, 93, 94);

        Assert.Equal("mars", _world.Probe(OnBody, null).Hit.Body);
    }

    [Fact]
    public void A_modifier_key_can_be_required()
    {
        _world.Rules = PointerRules.From("none", "modifierOnly", false);
        Assert.Equal(new PointerTarget(PointerSurface.Open, BodyHit.None), _world.Probe(OnBody, null));

        _cursor.Key = 0x12;
        Assert.Equal("mars", _world.Probe(OnBody, null).Hit.Body);
        _world.Rules = PointerRules.From("ctrl", "folderView", false);
        Assert.Null(_world.Probe(OnBody, null).Hit.Body);
    }

    [Fact]
    public void The_view_changes_only_with_gestures_the_desktop_does_not_use()
    {
        var empty = new PixelPoint(600, 700);
        _cursor.Key = PointerRules.Shift;
        Assert.False(_world.AllowsView(empty, wheel: true)); // 설정이 꺼져 있다

        _world.Rules = PointerRules.From("none", "folderView", false, viewGestures: true);
        Assert.True(_world.AllowsView(empty, wheel: true));
        Assert.True(_world.AllowsView(OnBody, wheel: true));
        Assert.False(_world.AllowsView(OnIcon, wheel: true));
        Assert.False(_world.AllowsView(OnIcon, wheel: false));
        Assert.False(_world.AllowsView(new PixelPoint(2000, 500), wheel: true));

        _cursor.SecondKey = PointerRules.Control; // 아이콘 크기 조절
        Assert.False(_world.AllowsView(empty, wheel: true));
        Assert.False(_world.AllowsView(empty, wheel: false));

        (_cursor.Key, _cursor.SecondKey) = (0, 0);
        Assert.False(_world.AllowsView(empty, wheel: true));
        Assert.True(_world.AllowsView(empty, wheel: false));
        _cursor.Window = Taskbar;
        Assert.False(_world.AllowsView(empty, wheel: false));
    }

    [Fact]
    public void The_desktop_can_be_required_to_be_active()
    {
        _world.Rules = PointerRules.From("none", "folderView", requiresForeground: true);
        Assert.Equal(PointerTarget.Foreign, _world.Probe(OnBody, null));

        _cursor.Active = Progman;
        Assert.Equal("mars", _world.Probe(OnBody, null).Hit.Body);
    }

    [Theory]
    [InlineData("folderView", false)]
    [InlineData("uia", true)]
    [InlineData("lvmHitTest", true)] // Explorer의 메모리를 다뤄야 해서 쓰지 않고 대신 묻는다
    public void The_icon_guard_setting_chooses_who_is_asked(string guard, bool asks)
    {
        _world.Rules = PointerRules.From("none", guard, false);

        Assert.Equal(asks ? PointerSurface.Icon : PointerSurface.Open, _world.Probe(OnBody, null).Surface);
    }
}

public class PointerRouterTests
{
    private sealed class World : IPointerWorld
    {
        public PointerTarget Probe(PixelPoint at, string? hovered) =>
            at.X >= 100 ? new(PointerSurface.Open, new BodyHit("mars", ["mars"], false)) : new(PointerSurface.Open, BodyHit.None);

        public PointerButtons Held() => PointerButtons.None;

        public bool AllowsView(PixelPoint at, bool wheel) => false;
    }

    private sealed class Source(Exception? fails) : IMouseSource
    {
        public bool Started { get; private set; }

        public bool Disposed { get; private set; }

        public void Start() => Started = fails is null ? true : throw fails;

        public void Dispose() => Disposed = true;
    }

    private readonly ConcurrentQueue<PointerAction> _actions = new();
    private readonly List<Source> _sources = [];
    private PointerQueue? _queue;

    private PointerRouter Router(Exception? fails = null) => new(
        new PointerMachine(new World(), new PointerTimings(TimeSpan.FromMilliseconds(20), 4)),
        queue =>
        {
            _queue = queue;
            _sources.Add(new Source(fails));
            return _sources[^1];
        },
        () => new PixelPoint(0, 0), _actions.Enqueue, TimeProvider.System);

    private void Move(int x) => _queue!.Add(new PointerEvent(PointerEventKind.Move, PointerButtons.None, new PixelPoint(x, 0), TimeProvider.System.Milliseconds()));

    [Fact]
    public async Task Input_becomes_actions_until_it_is_released()
    {
        using PointerRouter router = Router();
        router.Activate();
        router.Activate();
        Assert.Single(_sources);
        await Task.Delay(PointerTimings.ResumeMs > 0 ? (int)PointerTimings.ResumeMs + 50 : 0, TestContext.Current.CancellationToken);

        Move(150);
        await Eventually.Until(() => _actions.Any(a => a is HoverBody { Tooltip: true }), "툴팁");

        router.Deactivate();
        Assert.True(_sources[0].Disposed);
        Assert.False(router.IsActive);
        Assert.IsType<HoverEnded>(_actions.Last());
        Move(150);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.IsType<HoverEnded>(_actions.Last());

        router.Activate();
        Assert.Equal(2, _sources.Count);
    }

    [Fact]
    public void A_failed_registration_leaves_nothing_behind()
    {
        using PointerRouter router = Router(new Win32Exception(5));

        Assert.Throws<Win32Exception>(router.Activate);
        Assert.False(router.IsActive);
        Assert.True(_sources[0].Disposed);
    }
}
