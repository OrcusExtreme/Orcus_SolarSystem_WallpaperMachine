using System.Windows;
using System.Windows.Forms;
using DesktopProbe;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace OrcusSolarSystemWallpaperMachine.Host.Tests;

public class IconProbeTests
{
    private static readonly PixelPoint Origin = new(100, 50);
    private static readonly PixelPoint[] Positions = [new(14, 2), new(14, 102), new(90, 2)];

    private static Rect Item(PixelPoint at, double dx, double dy) => new(at.X + Origin.X + dx, at.Y + Origin.Y + dy, 76, 80);

    /// <summary>바탕화면 대신 이 프로세스의 숨은 목록 창을 쓴다. 예전에는 여기서 "SafeHandle cannot be null (pHandle)"이 났다.</summary>
    [Fact]
    public void Item_bounds_are_read_from_a_real_list_window()
    {
        using var ready = new ManualResetEventSlim();
        nint handle = 0;
        ApplicationContext? context = null;
        var ui = new Thread(() =>
        {
            using var form = new Form { ShowInTaskbar = false };
            using var list = new ListView { Dock = DockStyle.Fill };
            list.Items.AddRange([new ListViewItem("a"), new ListViewItem("b"), new ListViewItem("c")]);
            form.Controls.Add(list);
            _ = form.Handle;
            handle = list.Handle;
            context = new ApplicationContext();
            ready.Set();
            System.Windows.Forms.Application.Run(context);
        }) { IsBackground = true };
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        Assert.True(ready.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        try
        {
            Assert.Equal(3, IconProbe.ReadItemBounds(handle).Count);
        }
        finally
        {
            context!.ExitThread();
            Assert.True(ui.Join(TimeSpan.FromSeconds(10)));
        }
    }

    [Fact]
    public void A_missing_list_window_is_rejected_before_calling_uia() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => IconProbe.ReadItemBounds(0));

    [Fact]
    public void A_common_offset_is_a_correction_not_an_error()
    {
        IconFit fit = IconProbe.Compare(Positions, Origin, [.. Positions.Select(p => Item(p, -7, 3))])!.Value;

        Assert.Equal(new IconFit(-7, 3, 0), fit);
    }

    [Fact]
    public void One_misplaced_icon_sets_the_worst_error()
    {
        Rect[] bounds = [Item(Positions[0], 1, 0), Item(Positions[1], 1, 9), Item(Positions[2], 1, 0)];

        Assert.Equal(new IconFit(1, 0, 9), IconProbe.Compare(Positions, Origin, bounds));
    }

    [Fact]
    public void Items_without_bounds_are_left_out()
    {
        Rect infinite = new(double.PositiveInfinity, 0, 10, 10);

        Assert.Equal(new IconFit(2, 2, 0), IconProbe.Compare(Positions, Origin, [Rect.Empty, infinite, Item(Positions[1], 2, 2)]));
        Assert.Null(IconProbe.Compare(Positions, Origin, [Rect.Empty, infinite]));
        Assert.Null(IconProbe.Compare(Positions, Origin, []));
        Assert.Null(IconProbe.Compare([], Origin, [Item(Positions[0], 0, 0)]));
    }
}
