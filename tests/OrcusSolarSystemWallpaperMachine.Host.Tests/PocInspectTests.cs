using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using OrcusSolarSystemWallpaperMachine.Host.Diagnostics;

namespace OrcusSolarSystemWallpaperMachine.Host.Tests;

public class PocInspectTests
{
    private static readonly PixelRect Screen = new(0, 0, 1920, 1080);

    private static DesktopSnapshot Snapshot(
        int build = 26200, DesktopTopologyKind kind = DesktopTopologyKind.Raised, bool perMonitorV2 = true, IconLayout? icons = null, uint progmanExStyle = 0) =>
        new(
            new OsInfo(build, 1, "25H2", "X64"),
            [new WindowNode(1, "Progman", 10, 0, progmanExStyle, true, Screen, [])],
            new DesktopTopology(kind, 1, 2, 3, 4), new ProgmanDpi("perMonitor", perMonitorV2, 96),
            [new MonitorSnapshot(@"\\.\DISPLAY1", true, Screen, Screen, 96, 96, 60, null)], null,
            icons ?? IconLayoutReader.Unavailable("CoCreateInstance(ShellWindows)", unchecked((int)0x80070005)),
            new WebViewRuntime(null, "0x80070002 ERROR_FILE_NOT_FOUND"), null, []);

    private static PocCheck Check(DesktopSnapshot snapshot, string id) => PocInspectCommand.Evaluate(snapshot).Single(c => c.Id == id);

    [Theory]
    [InlineData(26200, "Raised", "PASS_AUTO")]
    [InlineData(22631, "Legacy", "PASS_AUTO")]
    [InlineData(26200, "Legacy", "PASS_AUTO")]
    [InlineData(26200, "Unsplit", "PENDING_MANUAL")]
    [InlineData(26200, "Unknown", "FAIL_AUTO")]
    [InlineData(26200, "NoShell", "FAIL_AUTO")]
    public void Topology_check_passes_only_for_a_known_split_structure(int build, string kind, string expected) =>
        Assert.Equal(expected, Check(Snapshot(build, Enum.Parse<DesktopTopologyKind>(kind)), "V-01").Status.ToString());

    [Fact]
    public void Unsplit_raised_desktop_is_recognised_by_the_progman_style()
    {
        const uint noRedirectionBitmap = 0x00200000;

        Assert.Contains("Raised 계열", Check(Snapshot(kind: DesktopTopologyKind.Unsplit, progmanExStyle: noRedirectionBitmap), "V-01").Note);
        Assert.DoesNotContain("Raised 계열", Check(Snapshot(kind: DesktopTopologyKind.Unsplit), "V-01").Note);
    }

    [Fact]
    public void Partial_evidence_never_counts_as_a_pass()
    {
        var icons = new IconLayout(true, [new ComStep("x", "0x00000000 S_OK")], 1, null, null, null, null, 1, 48, null, null, [new PixelPoint(14, 2)], 40);
        DesktopSnapshot snapshot = Snapshot(icons: icons);

        Assert.Equal(CheckStatus.PENDING_MANUAL, Check(snapshot, "V-04").Status);
        Assert.Equal(CheckStatus.PENDING_MANUAL, Check(snapshot, "V-08").Status);
    }

    [Fact]
    public void Icon_failure_reports_the_failing_call_and_hresult()
    {
        string note = Check(Snapshot(), "V-08").Note;

        Assert.Contains("CoCreateInstance(ShellWindows)", note);
        Assert.Contains("0x80070005 E_ACCESSDENIED", note);
    }

    [Fact]
    public void Missing_values_are_serialized_as_null()
    {
        using JsonDocument json = JsonDocument.Parse(PocInspectCommand.Serialize(Snapshot(), DateTimeOffset.UnixEpoch));

        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("webView2").GetProperty("version").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("taskbar").ValueKind);
        Assert.Equal("0x1", json.RootElement.GetProperty("desktop").GetProperty("windows")[0].GetProperty("handle").GetString());
    }

    [Fact]
    public void Live_capture_never_throws_and_leaves_the_shell_untouched()
    {
        // 바탕화면이 없는 환경에서는 각 구역이 비거나 오류로 기록될 뿐이다.
        DesktopSnapshot first = DesktopInspector.Capture();
        DesktopSnapshot second = DesktopInspector.Capture();

        string json = PocInspectCommand.Serialize(first, DateTimeOffset.UnixEpoch);
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), json);
        Assert.NotEmpty(first.Icons.Steps);
        Assert.Equal(first.Topology, second.Topology);
    }

    /// <summary>제품 실행 파일에는 창·입력·설정을 바꾸는 호출이 없어야 한다. 이런 코드는 OrcusSolarSystemWallpaperMachine.Desktop과 tools/PoC에만 둔다.</summary>
    [Fact]
    public void Host_imports_no_state_changing_functions()
    {
        string[] forbidden =
        [
            "SetParent", "SetWindowPos", "SetWindowLong", "SendMessage", "PostMessage", "SystemParametersInfo", "SetWindowsHookEx",
            "RegisterRawInputDevices", "RedrawWindow", "SetForegroundWindow", "SendInput", "OpenProcess", "TerminateProcess",
        ];
        string[] imported =
        [
            .. typeof(DesktopInspector).Assembly.GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                .Select(m => m.GetCustomAttribute<DllImportAttribute>()?.EntryPoint)
                .OfType<string>(),
        ];

        Assert.Contains("EnumWindows", imported);
        Assert.DoesNotContain(imported, name => forbidden.Any(f => name.StartsWith(f, StringComparison.Ordinal)));
    }
}
