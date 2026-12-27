using System.Runtime.InteropServices;
using System.Windows.Forms;
using OrcusSolarSystemWallpaperMachine.Desktop.Icons;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

public class IconMapTests
{
    private static readonly PixelPoint Origin = new(100, 50);
    private static readonly PixelPoint Cell = new(76, 100);
    private static readonly PixelPoint[] Positions = [new(14, 2), new(14, 102), new(90, 2)];
    private static readonly PixelPoint Reach = new(38, 50);

    internal static IconLayout Layout(int iconSize = 48, bool? hidden = false, bool available = true, params PixelPoint[] positions) => new(
        available, [], positions.Length, null, hidden, null, null, 1, iconSize, Cell, Origin, positions.Length == 0 ? Positions : positions, 0);

    internal static PixelRect Item(PixelPoint at, int dx, int dy, int width = 76, int height = 82)
    {
        int left = at.X + Origin.X + dx, top = at.Y + Origin.Y + dy;
        return new PixelRect(left, top, left + width, top + height);
    }

    [Fact]
    public void Calibration_measures_the_offset_of_this_desktop()
    {
        // 실측(100%, 48px 아이콘): 이름을 포함한 경계는 위치 점보다 왼쪽으로 14px, 아래로 3px 떨어져 시작한다.
        PixelRect[] bounds = [Item(Positions[2], -14, 3), Item(Positions[0], -14, 3), Item(Positions[1], -14, 3, height: 60)];

        Assert.Equal(new IconCalibration(-14, 3, 76, 82, 0), IconCalibration.Fit(Positions, Origin, bounds, Reach));
    }

    [Fact]
    public void An_inconsistent_measurement_is_not_trusted()
    {
        Assert.Equal(6, IconCalibration.Fit(Positions, Origin, [Item(Positions[0], -14, 3), Item(Positions[1], -14, 9), Item(Positions[2], -14, 3)], Reach)!.Value.Worst);
        Assert.Null(IconCalibration.Fit(Positions, Origin, [Item(Positions[0], -14, 3), Item(Positions[1], -14, 10), Item(Positions[2], -14, 3)], Reach));
    }

    [Fact]
    public void Items_that_match_no_position_are_ignored()
    {
        // 그룹 머리글이나 막 옮겨진 아이콘
        PixelRect far = new(900, 900, 976, 982);

        Assert.Equal(new IconCalibration(2, 1, 76, 82, 0), IconCalibration.Fit(Positions, Origin, [far, Item(Positions[1], 2, 1)], Reach));
        Assert.Null(IconCalibration.Fit(Positions, Origin, [far], Reach));
        Assert.Null(IconCalibration.Fit(Positions, Origin, [], Reach));
        Assert.Null(IconCalibration.Fit([], Origin, [far], Reach));
    }

    [Fact]
    public void A_calibrated_map_covers_the_label_and_a_small_margin()
    {
        IconMap map = IconMap.Build(Layout(), new IconCalibration(-14, 3, 76, 82, 0), 1)!;

        Assert.Equal(Item(Positions[0], -14, 3).Inflate(4), map.Rects[0]);
        Assert.True(map.Blocks(new PixelPoint(100, 55)));
        Assert.False(map.Blocks(new PixelPoint(95, 55)));
        Assert.False(map.Blocks(new PixelPoint(100, 142)));  // 두 줄 사이의 빈틈
        Assert.False(map.Blocks(new PixelPoint(500, 500)));
    }

    [Fact]
    public void Without_a_calibration_the_whole_cell_is_blocked()
    {
        IconMap guess = IconMap.Build(Layout(), null, 1)!;
        IconMap measured = IconMap.Build(Layout(), new IconCalibration(-14, 3, 76, 82, 0), 1)!;

        Assert.All(guess.Rects.Zip(measured.Rects), pair => Assert.True(pair.First.Contains(pair.Second)));
    }

    [Fact]
    public void Hidden_icons_leave_nothing_to_avoid_but_an_unreadable_desktop_is_unknown()
    {
        Assert.Same(IconMap.Empty, IconMap.Build(Layout(hidden: true), null, 1));
        Assert.False(IconMap.Empty.Blocks(new PixelPoint(0, 0)));
        Assert.Null(IconMap.Build(Layout(available: false), null, 1));
    }
}

public class IconTrackerTests
{
    private sealed class Source : IIconSource
    {
        public IconLayout Layout { get; set; } = IconMapTests.Layout();

        public Exception? Fails { get; set; }

        public Exception? BoundsFail { get; set; }

        public bool Answer { get; set; }

        public int BoundsReads { get; private set; }

        public int Asked { get; private set; }

        public IconLayout ReadLayout(nint listView) => Fails is null ? Layout : throw Fails;

        public IReadOnlyList<PixelRect> ReadBounds(nint listView)
        {
            BoundsReads++;
            return BoundsFail is null ? [.. Layout.Positions.Select(p => IconMapTests.Item(p, -14, 3))] : throw BoundsFail;
        }

        public bool IsIconAt(PixelPoint at)
        {
            Asked++;
            return Fails is null ? Answer : throw Fails;
        }
    }

    private static readonly PixelPoint OnIcon = new(110, 60), Open = new(800, 600);

    [Fact]
    public void Until_the_first_read_everything_counts_as_an_icon()
    {
        var tracker = new IconTracker(new Source());

        Assert.True(tracker.Blocks(Open)); // 아이콘의 클릭을 가로채지 않는 쪽
        Assert.True(tracker.Refresh(3, 1));
        Assert.True(tracker.Blocks(OnIcon));
        Assert.False(tracker.Blocks(Open));
    }

    [Fact]
    public void A_change_is_reported_only_when_the_map_differs()
    {
        var source = new Source();
        var tracker = new IconTracker(source);
        Assert.True(tracker.Refresh(3, 1));
        Assert.False(tracker.Refresh(3, 1));

        source.Layout = IconMapTests.Layout(positions: new PixelPoint(300, 300));

        Assert.True(tracker.Refresh(3, 1));
        Assert.False(tracker.Blocks(OnIcon));
    }

    [Fact]
    public void Bounds_are_measured_again_only_when_the_view_changes()
    {
        var source = new Source();
        var tracker = new IconTracker(source);
        tracker.Refresh(3, 1);
        tracker.Refresh(3, 1);
        Assert.Equal(1, source.BoundsReads);
        Assert.Equal(-14, tracker.Calibration!.Value.Dx);

        source.Layout = IconMapTests.Layout(iconSize: 96);
        tracker.Refresh(3, 1);
        tracker.Refresh(3, 1.5);
        Assert.Equal(3, source.BoundsReads);
    }

    /// <summary>PoC에서 실제로 난 오류: UI 핸들이 없는 요소를 조회하면 이 예외가 났다.</summary>
    [Fact]
    public void An_element_without_a_ui_handle_falls_back_to_the_generous_map()
    {
        var source = new Source { BoundsFail = new ArgumentNullException("pHandle", "SafeHandle cannot be null") };
        var tracker = new IconTracker(source);

        Assert.True(tracker.Refresh(3, 1));
        Assert.Null(tracker.Calibration);
        Assert.Equal(0, tracker.Failures);
        Assert.True(tracker.Blocks(OnIcon));

        source.BoundsFail = null;
        Assert.True(tracker.Refresh(3, 1));
        Assert.NotNull(tracker.Calibration);
    }

    /// <summary>첫 배포본에서 실제로 난 오류: UI Automation 어셈블리가 빠져 아이콘 스레드의 예외가 앱을 끝냈다.</summary>
    [Fact]
    public void A_missing_assembly_is_reported_once_and_never_escapes()
    {
        var missing = new FileNotFoundException("Could not load file or assembly 'UIAutomationClient'");
        var source = new Source { BoundsFail = missing };
        var reported = new List<Exception>();
        var tracker = new IconTracker(source, reported.Add);

        Assert.True(tracker.Refresh(3, 1));
        tracker.Refresh(3, 1);
        Assert.Equal(2, source.BoundsReads);
        Assert.Null(tracker.Calibration);
        Assert.True(tracker.Blocks(OnIcon));
        Assert.False(tracker.Blocks(Open)); // 위치는 읽었으므로 태양계는 계속 조작된다

        source.Fails = missing;
        Assert.False(tracker.Refresh(3, 1));
        Assert.True(tracker.Blocks(Open, ask: true));
        Assert.Same(missing, Assert.Single(reported));

        source.Fails = new COMException("RPC", unchecked((int)0x800706BA));
        tracker.Refresh(3, 1);
        Assert.Equal(2, reported.Count); // 원인이 다르면 따로 남긴다
    }

    [Fact]
    public void A_failed_read_keeps_the_old_map_and_then_asks_point_by_point()
    {
        var source = new Source();
        var tracker = new IconTracker(source);
        tracker.Refresh(3, 1);
        source.Fails = new COMException("RPC", unchecked((int)0x800706BA));

        for (int i = 1; i < IconTracker.MaxFailures; i++)
        {
            Assert.False(tracker.Refresh(3, 1));
            Assert.True(tracker.Blocks(OnIcon));
            Assert.False(tracker.Blocks(Open));
        }

        Assert.Equal(0, source.Asked);
        tracker.Refresh(3, 1);
        Assert.True(tracker.Blocks(Open)); // 물어봐도 답이 없으면 아이콘으로 본다
        source.Fails = null;
        Assert.False(tracker.Blocks(OnIcon)); // 이제는 지도 대신 물어본 답을 쓴다
        Assert.Equal(2, source.Asked);
    }

    [Fact]
    public void The_uia_guard_always_asks()
    {
        var source = new Source { Answer = true };
        var tracker = new IconTracker(source);
        tracker.Refresh(3, 1);

        Assert.True(tracker.Blocks(Open, ask: true));
    }

    /// <summary>바탕화면 대신 이 프로세스의 숨은 목록 창을 UI Automation으로 읽는다.</summary>
    [Fact]
    public void Bounds_are_read_from_a_real_list_window()
    {
        using var ready = new ManualResetEventSlim();
        nint handle = 0;
        ApplicationContext? context = null;
        var ui = new Thread(() =>
        {
            using var form = new Form { ShowInTaskbar = false };
            using var list = new ListView { Dock = DockStyle.Fill };
            list.Items.AddRange([new ListViewItem("a"), new ListViewItem("b")]);
            form.Controls.Add(list);
            _ = form.Handle;
            handle = list.Handle;
            context = new ApplicationContext();
            ready.Set();
            Application.Run(context);
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        try
        {
            Assert.Equal(2, new ShellIconSource().ReadBounds(handle).Count);
            Assert.Empty(new ShellIconSource().ReadBounds(0));
        }
        finally
        {
            context!.ExitThread();
            Assert.True(ui.Join(TimeSpan.FromSeconds(10)));
        }
    }

    [Fact]
    public async Task The_worker_reads_on_request_and_rests_while_paused()
    {
        var source = new Source();
        var changes = new System.Collections.Concurrent.ConcurrentQueue<int>();
        var tracker = new IconTracker(source);
        using var worker = new IconWorker(tracker, () => (3, 1.0), () => changes.Enqueue(1));

        worker.Request(TimeSpan.Zero);
        await OrcusSolarSystemWallpaperMachine.Tests.Eventually.Until(() => changes.Count == 1, "첫 지도");

        worker.Pause(true);
        source.Layout = IconMapTests.Layout(positions: new PixelPoint(300, 300));
        worker.Request(TimeSpan.Zero);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Single(changes);

        worker.Pause(false);
        await OrcusSolarSystemWallpaperMachine.Tests.Eventually.Until(() => changes.Count == 2, "재개한 뒤의 지도");
    }
}
