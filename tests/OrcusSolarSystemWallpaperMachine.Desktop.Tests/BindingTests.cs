using System.Windows.Forms;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using static OrcusSolarSystemWallpaperMachine.Desktop.Tests.FakeShell;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

public class LayerBinderTests
{
    private static (FakeShell Shell, LayerBinder Binder, DesktopTopology Bound) Attached(DesktopTopologyKind kind)
    {
        var shell = new FakeShell(kind);
        var binder = new LayerBinder(shell);
        DesktopTopology topology = binder.Prepare();
        Assert.Null(binder.Attach(Layer, topology, Area));
        return (shell, binder, topology);
    }

    [Fact]
    public void Raised_applies_the_layered_style_only_after_setparent()
    {
        (FakeShell shell, _, _) = Attached(DesktopTopologyKind.Raised);

        // V-01: 순서를 바꾸면 창에는 그려져도 화면에 나오지 않는다. 마지막에는 새 표면을 채우도록 다시 그린다.
        Assert.Equal(["MakeChild", "SetParent", "ApplyLayered", "Place", "Redraw"], shell.Calls);
        Assert.Equal([DefView, Layer, Wallpaper], shell.Order);
        Assert.Equal(Progman, shell.LayerParent);
    }

    [Fact]
    public void Legacy_goes_into_the_wallpaper_worker_without_layering()
    {
        (FakeShell shell, _, _) = Attached(DesktopTopologyKind.Legacy);

        Assert.Equal(["MakeChild", "SetParent", "Place", "Redraw"], shell.Calls);
        Assert.Equal(Wallpaper, shell.LayerParent);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void An_unsplit_desktop_is_asked_to_split_until_it_answers(int answersAt)
    {
        var shell = new FakeShell(DesktopTopologyKind.Unsplit) { SplitsAt = answersAt };

        Assert.Equal(DesktopTopologyKind.Raised, new LayerBinder(shell).Prepare().Kind);
        Assert.Equal(new (nint, nint)[] { (0xD, 1), (0xD, 0), (0, 0) }.Take(answersAt), shell.Splits);
    }

    [Fact]
    public void A_desktop_that_never_splits_still_hosts_the_layer_below_the_icons()
    {
        (FakeShell shell, _, DesktopTopology bound) = Attached(DesktopTopologyKind.Unsplit);

        Assert.Equal(DesktopTopologyKind.Unsplit, bound.Kind);
        Assert.Equal(3, shell.Splits.Count);
        Assert.Equal([DefView, Layer], shell.Order);
        Assert.Contains("ApplyLayered", shell.Calls);
    }

    [Theory]
    [InlineData((int)DesktopTopologyKind.Raised)]
    [InlineData((int)DesktopTopologyKind.Legacy)]
    [InlineData((int)DesktopTopologyKind.NoShell)]
    [InlineData((int)DesktopTopologyKind.Unknown)]
    public void Explorer_is_asked_nothing_unless_the_desktop_is_unsplit(int kind)
    {
        var shell = new FakeShell((DesktopTopologyKind)kind);

        DesktopTopology topology = new LayerBinder(shell).Prepare();

        Assert.Empty(shell.Splits);
        Assert.Equal((DesktopTopologyKind)kind is DesktopTopologyKind.Raised or DesktopTopologyKind.Legacy, LayerBinder.CanHost(topology));
    }

    [Theory]
    [InlineData("SetParent", "SetParent")]
    [InlineData("ApplyLayered", "SetLayeredWindowAttributes")]
    [InlineData("Place", "SetWindowPos")]
    [InlineData("Order", "verify:Order")] // 성공했다고 하지만 아이콘을 가린다
    public void The_failed_step_is_named(string fails, string expected)
    {
        var shell = new FakeShell(DesktopTopologyKind.Raised) { Fails = fails };

        Assert.Equal(expected, new LayerBinder(shell).Attach(Layer, shell.Detect(), Area));
    }

    [Theory]
    [InlineData((int)LayerFault.Missing, false)]
    [InlineData((int)LayerFault.Parent, false)]
    [InlineData((int)LayerFault.Order, true)]
    [InlineData((int)LayerFault.Bounds, true)]
    [InlineData((int)LayerFault.Layered, true)]
    public void Each_fault_is_found_and_repaired_in_place_when_possible(int value, bool repairable)
    {
        var fault = (LayerFault)value;
        (FakeShell shell, LayerBinder binder, DesktopTopology bound) = Attached(DesktopTopologyKind.Raised);
        Assert.Equal(LayerFault.None, binder.Inspect(Layer, bound, shell.Detect(), Area));

        shell.Disturb(fault);

        Assert.Equal(fault, binder.Inspect(Layer, bound, shell.Detect(), Area));
        Assert.Equal(repairable, binder.Repair(Layer, shell.Detect(), Area, fault));
        if (repairable)
            Assert.Equal(LayerFault.None, binder.Inspect(Layer, bound, shell.Detect(), Area));
    }

    [Fact]
    public void A_recreated_wallpaper_window_is_not_a_fault()
    {
        (FakeShell shell, LayerBinder binder, DesktopTopology bound) = Attached(DesktopTopologyKind.Raised);

        // 배경 그림을 바꾸면 WorkerW의 핸들이 달라질 수 있다. 부모와 순서는 그대로다.
        DesktopTopology now = shell.Detect() with { Wallpaper = Wallpaper };

        Assert.Equal(LayerFault.None, binder.Inspect(Layer, bound with { Wallpaper = 99 }, now, Area));
    }

    [Fact]
    public void Detach_takes_the_layer_out_and_redraws_the_wallpaper()
    {
        (FakeShell shell, LayerBinder binder, DesktopTopology bound) = Attached(DesktopTopologyKind.Raised);
        shell.Calls.Clear();

        binder.Detach(Layer, bound);

        Assert.Equal(["Hide", "SetParent", $"Redraw:{Progman}"], shell.Calls);
        Assert.Equal([DefView, Wallpaper], shell.Order);
    }

    [Fact]
    public void Detach_after_explorer_destroyed_the_layer_only_redraws()
    {
        (FakeShell shell, LayerBinder binder, DesktopTopology bound) = Attached(DesktopTopologyKind.Raised);
        shell.Disturb(LayerFault.Missing);
        shell.Calls.Clear();

        binder.Detach(Layer, bound);

        Assert.Equal([$"Redraw:{Progman}"], shell.Calls);
    }

    /// <summary>실제 Win32 호출을 이 시험이 만든 화면 밖의 창에 대고 확인한다. Explorer의 창은 쓰지 않는다.</summary>
    [Fact]
    public void The_win32_calls_work_on_windows_of_our_own()
    {
        Exception? failure = null;
        var ui = new Thread(() =>
        {
            try
            {
                BindToOwnWindows();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        Assert.True(ui.Join(TimeSpan.FromSeconds(20)));
        Assert.Null(failure);
    }

    private static void BindToOwnWindows()
    {
        const int x = -20000, y = -20000, w = 200, h = 120, visible = 0x10000000;
        const int popup = unchecked((int)DesktopNative.WsPopup), child = (int)DesktopNative.WsChild;
        const int quiet = (int)(DesktopNative.WsExNoActivate | DesktopNative.WsExToolWindow);
        NativeWindow parent = new(), icons = new(), wallpaper = new(), layer = new();
        try
        {
            parent.CreateHandle(new CreateParams { X = x, Y = y, Width = w, Height = h, Style = popup | visible, ExStyle = quiet });
            wallpaper.CreateHandle(new CreateParams { Width = w, Height = h, Style = child | visible, Parent = parent.Handle });
            icons.CreateHandle(new CreateParams { Width = w, Height = h, Style = child | visible, Parent = parent.Handle });
            var shell = new Win32DesktopShell();
            DesktopNative.SetWindowPos(wallpaper.Handle, icons.Handle, 0, 0, 0, 0, DesktopNative.SwpNoMove | DesktopNative.SwpNoSize | DesktopNative.SwpNoActivate);
            layer.CreateHandle(new CreateParams { Style = popup, ExStyle = quiet });

            var topology = new DesktopTopology(DesktopTopologyKind.Raised, parent.Handle, icons.Handle, 0, wallpaper.Handle);
            var bounds = new PixelRect(x + 10, y + 10, x + 110, y + 90);
            var binder = new LayerBinder(shell);

            Assert.Null(binder.Attach(layer.Handle, topology, bounds));
            Assert.Equal([icons.Handle, layer.Handle, wallpaper.Handle], shell.Children(parent.Handle).Select(c => c.Handle));
            WindowNode node = shell.Children(parent.Handle)[1];
            Assert.Equal(bounds, node.Rect);
            Assert.Equal(DesktopNative.WsChild | DesktopNative.WsDisabled, node.Style & (DesktopNative.WsChild | DesktopNative.WsDisabled | DesktopNative.WsPopup));
            Assert.Equal(DesktopNative.WsExLayered, node.ExStyle & DesktopNative.WsExLayered);

            // 다른 프로그램이 맨 위로 올리고 옮긴 상황
            DesktopNative.SetWindowPos(layer.Handle, 0, 0, 0, 50, 50, DesktopNative.SwpNoActivate);
            LayerFault fault = binder.Inspect(layer.Handle, topology, topology, bounds);
            Assert.Equal(LayerFault.Order | LayerFault.Bounds, fault);
            Assert.True(binder.Repair(layer.Handle, topology, bounds, fault));

            binder.Detach(layer.Handle, topology);
            Assert.Equal([icons.Handle, wallpaper.Handle], shell.Children(parent.Handle).Select(c => c.Handle));

            // 부모가 사라지면 자식도 함께 사라진다(Explorer 재시작).
            Assert.Null(binder.Attach(layer.Handle, topology, bounds));
            parent.DestroyHandle();
            Assert.Equal(LayerFault.Missing, binder.Inspect(layer.Handle, topology, topology, bounds));
        }
        finally
        {
            foreach (NativeWindow window in new[] { layer, icons, wallpaper, parent })
                window.DestroyHandle();
        }
    }
}

public class BindingMachineTests
{
    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    private static BindingMachine Bound()
    {
        var machine = new BindingMachine();
        Assert.Equal(BindingAction.Bind, machine.Start());
        machine.Succeeded();
        Assert.Equal(BindingState.Bound, machine.State);
        return machine;
    }

    [Fact]
    public void Failures_back_off_then_degrade_and_the_user_is_told_once()
    {
        var machine = new BindingMachine();
        machine.Start();
        double now = 0;
        foreach (double wait in new[] { 1.0, 2, 4, 8, 16 })
        {
            Assert.Equal(BindingAction.Drop, machine.Failed(false, At(now)));
            Assert.Equal(BindingAction.None, machine.Tick(At(now + wait - 0.1), true));
            Assert.Equal(BindingAction.Bind, machine.Tick(At(now + wait), true));
            now += wait;
        }

        Assert.Equal(BindingAction.Degrade, machine.Failed(false, At(now)));
        Assert.Equal(BindingAction.None, machine.Tick(At(now + 299), true));
        Assert.Equal(BindingAction.Bind, machine.Tick(At(now + 300), true));
        Assert.Equal(BindingAction.Drop, machine.Failed(false, At(now + 300)));
        Assert.Equal(BindingState.Degraded, machine.State);

        machine.Succeeded();
        Assert.Equal((BindingState.Bound, 0), (machine.State, machine.Failures));
    }

    [Fact]
    public void After_explorer_restarts_the_layer_returns_once_the_desktop_settles()
    {
        BindingMachine machine = Bound();

        Assert.Equal(BindingAction.Drop, machine.ShellLost());
        Assert.Equal(BindingAction.None, machine.Tick(At(1), shellReady: false));
        Assert.Equal(BindingAction.None, machine.Tick(At(2), shellReady: true));
        Assert.Equal(BindingAction.None, machine.TaskbarCreated(layersHealthy: false)); // 기다리는 중에 온 알림. 처음부터 다시 잰다.
        Assert.Equal(BindingAction.None, machine.Tick(At(3), shellReady: true));
        Assert.Equal(BindingAction.None, machine.Tick(At(4.4), shellReady: true));
        Assert.Equal(BindingAction.Bind, machine.Tick(At(4.5), shellReady: true));
    }

    [Fact]
    public void A_desktop_that_flickers_restarts_the_settling_time()
    {
        BindingMachine machine = Bound();
        machine.ShellLost();
        machine.Tick(At(0), shellReady: true);
        machine.Tick(At(1), shellReady: false);

        Assert.Equal(BindingAction.None, machine.Tick(At(2), shellReady: true));
        Assert.Equal(BindingAction.Bind, machine.Tick(At(3.5), shellReady: true));
    }

    [Fact]
    public void Taskbar_created_by_a_scale_change_leaves_a_healthy_layer_alone()
    {
        BindingMachine machine = Bound();

        Assert.Equal(BindingAction.None, machine.TaskbarCreated(layersHealthy: true));
        Assert.Equal(BindingState.Bound, machine.State);
        Assert.Equal(BindingAction.Drop, machine.TaskbarCreated(layersHealthy: false));
        Assert.Equal(BindingState.WaitingShell, machine.State);
    }

    [Fact]
    public void A_new_explorer_gets_a_fresh_start_after_degrading()
    {
        var machine = new BindingMachine();
        machine.Start();
        for (int i = 0; i < BindingMachine.MaxFailures; i++)
            machine.Failed(false, At(0));
        Assert.Equal(BindingState.Degraded, machine.State);

        Assert.Equal(BindingAction.None, machine.TaskbarCreated(layersHealthy: false));
        machine.Tick(At(10), true);
        Assert.Equal(BindingAction.Bind, machine.Tick(At(11.5), true));
        Assert.Equal(0, machine.Failures);
    }

    [Fact]
    public void A_missing_shell_is_waited_for_and_not_counted()
    {
        var machine = new BindingMachine();
        machine.Start();

        Assert.Equal(BindingAction.None, machine.Failed(shellMissing: true, At(0)));
        Assert.Equal((BindingState.WaitingShell, 0), (machine.State, machine.Failures));
    }

    [Fact]
    public void Repairs_stop_after_three_consecutive_tries()
    {
        BindingMachine machine = Bound();
        for (int i = 0; i < BindingMachine.MaxRepairs; i++)
            Assert.Equal(BindingAction.Repair, machine.Inspected(LayerFault.Order));
        Assert.Equal(BindingAction.Drop, machine.Inspected(LayerFault.Order));

        machine = Bound();
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(BindingAction.Repair, machine.Inspected(LayerFault.Bounds));
            Assert.Equal(BindingAction.None, machine.Inspected(LayerFault.None)); // 고친 것이 유지되면 다시 센다
        }
    }

    [Theory]
    [InlineData((int)LayerFault.Missing)]
    [InlineData((int)LayerFault.Parent)]
    [InlineData((int)(LayerFault.Parent | LayerFault.Order))]
    public void Faults_that_cannot_be_repaired_rebind(int fault)
    {
        BindingMachine machine = Bound();

        Assert.Equal(BindingAction.Drop, machine.Inspected((LayerFault)fault));
        Assert.Equal(BindingState.WaitingShell, machine.State);
    }

    [Fact]
    public void Giving_up_waits_five_minutes_unless_the_user_asks_again()
    {
        BindingMachine machine = Bound();

        Assert.Equal(BindingAction.Degrade, machine.GiveUp(At(100)));
        Assert.Equal(BindingState.Degraded, machine.State);
        Assert.Equal(BindingAction.None, machine.Tick(At(399), true));
        Assert.Equal(BindingAction.Bind, machine.Tick(At(400), true));

        machine.GiveUp(At(400));
        Assert.Equal(BindingAction.Bind, machine.Start()); // 사용자가 다시 붙이라고 했다
        Assert.Equal((BindingState.Backoff, 0), (machine.State, machine.Failures));
        Assert.Equal(BindingAction.Bind, machine.Tick(At(401), true)); // 시작을 미뤘더라도 5분을 기다리지 않는다

        machine.Stop();
        Assert.Equal(BindingAction.None, machine.GiveUp(At(500)));
    }

    [Fact]
    public void Nothing_happens_after_stop()
    {
        BindingMachine machine = Bound();
        machine.Stop();

        Assert.Equal(BindingAction.None, machine.Tick(At(1000), true));
        Assert.Equal(BindingAction.None, machine.ShellLost());
        Assert.Equal(BindingAction.None, machine.TaskbarCreated(false));
        Assert.Equal(BindingAction.None, machine.Failed(false, At(0)));
        Assert.Equal(BindingAction.None, machine.Inspected(LayerFault.Missing));
        machine.Succeeded();
        Assert.Equal(BindingState.Stopped, machine.State);
    }
}
