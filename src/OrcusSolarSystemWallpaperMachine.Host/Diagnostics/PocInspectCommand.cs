using System.Text;
using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;
using Serilog;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.Host.Diagnostics;

internal enum CheckStatus
{
    PASS_AUTO,
    FAIL_AUTO,
    PENDING_MANUAL,
    INFO,
}

internal sealed record PocCheck(string Id, CheckStatus Status, string Note);

/// <summary><c>--diag poc-inspect</c>: Phase 0 검증 항목 중 읽기만으로 확인되는 것을 출력한다.</summary>
internal static class PocInspectCommand
{
    public const int WebView2Missing = 3;

    /// <summary>24H2. 이 빌드부터 Raised 구조가 기본이다(계획서 §3.1.2).</summary>
    private const int RaisedBuild = 26100;
    private const uint NoRedirectionBitmap = 0x00200000; // WS_EX_NOREDIRECTIONBITMAP

    public static int Run(AppPaths paths, string? outFile, ILogger log)
    {
        DesktopSnapshot snapshot = DesktopInspector.Capture();
        string json = Serialize(snapshot, DateTimeOffset.UtcNow);
        Console.WriteLine(json);

        string file = Path.GetFullPath(outFile ?? Path.Combine(paths.Root, "diag", "poc-inspect.json"));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, json + "\n", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Console.Error.WriteLine($"저장: {file}");

        log.Event(
            LogEventLevel.Information, "poc.inspect",
            ("topology", snapshot.Topology.Kind.ToString()), ("icons", snapshot.Icons.Available), ("webview2", snapshot.WebView2.Version),
            ("errors", snapshot.Errors.Count));
        if (snapshot.WebView2.Version is not null)
            return 0;
        Console.Error.WriteLine("WebView2 런타임을 찾지 못했습니다. https://developer.microsoft.com/microsoft-edge/webview2/ 에서 Evergreen 런타임을 설치하십시오.");
        return WebView2Missing;
    }

    internal static string Serialize(DesktopSnapshot s, DateTimeOffset capturedAt) => JsonSerializer.Serialize(
        new
        {
            CapturedAt = capturedAt,
            s.Os,
            Desktop = new
            {
                Topology = s.Topology.Kind.ToString(),
                LayerParent = Hex(s.Topology.Parent),
                DefView = Hex(s.Topology.DefView),
                ListView = Hex(s.Topology.ListView),
                Wallpaper = Hex(s.Topology.Wallpaper),
                s.ProgmanDpi,
                Windows = s.ShellWindows.Select(Node),
            },
            s.Monitors,
            s.Taskbar,
            s.Icons,
            s.WebView2,
            s.Environment,
            Checks = Evaluate(s).Select(c => new { c.Id, Status = c.Status.ToString(), c.Note }),
            s.Errors,
        },
        DiagCommands.Json);

    /// <summary>읽기만으로 판정할 수 있는 항목. 합격 기준의 일부만 확인되면 PENDING_MANUAL로 남긴다.</summary>
    internal static IReadOnlyList<PocCheck> Evaluate(DesktopSnapshot s)
    {
        DesktopTopologyKind expected = s.Os.Build >= RaisedBuild ? DesktopTopologyKind.Raised : DesktopTopologyKind.Legacy;
        bool raisedStyle = s.ShellWindows.Any(w => w.Class == "Progman" && (w.ExStyle & NoRedirectionBitmap) != 0);
        PocCheck topology = s.Topology.Kind switch
        {
            DesktopTopologyKind.Raised or DesktopTopologyKind.Legacy when s.Topology.Kind == expected =>
                new("V-01", CheckStatus.PASS_AUTO, $"{s.Topology.Kind} 구조. 빌드 {s.Os.Build}의 예상과 일치"),
            DesktopTopologyKind.Raised or DesktopTopologyKind.Legacy =>
                new("V-01", CheckStatus.PASS_AUTO, $"{s.Topology.Kind} 구조. 빌드 {s.Os.Build}의 예상({expected})과 다르지만 지원하는 구조"),
            DesktopTopologyKind.Unsplit =>
                new("V-01", CheckStatus.PENDING_MANUAL, $"배경과 아이콘이 분리되기 전 상태{(raisedStyle ? "(Progman 스타일은 Raised 계열)" : "")}. 0x052C 전송 뒤의 구조는 수동으로 확인해야 함"),
            _ => new("V-01", CheckStatus.FAIL_AUTO, $"알려진 구조가 아님({s.Topology.Kind})"),
        };

        PocCheck dpi = s.ProgmanDpi is not { } p
            ? new("V-04", CheckStatus.FAIL_AUTO, "Progman의 DPI 컨텍스트를 읽지 못함")
            : p.PerMonitorV2
                ? new("V-04", CheckStatus.PENDING_MANUAL, "Progman은 PerMonitorV2. 혼합 DPI에서 레이어 경계 오차는 수동으로 확인해야 함")
                : new("V-04", CheckStatus.PENDING_MANUAL, $"Progman은 {p.Awareness}. SetThreadDpiHostingBehavior(MIXED) 대안이 필요함");

        PocCheck icons = s.Icons.Available
            ? new("V-08", CheckStatus.PENDING_MANUAL, $"IFolderView로 {s.Icons.Count}개 위치를 {s.Icons.ElapsedMs}ms에 읽음. UIA 경계와의 오차는 수동으로 확인해야 함")
            : new("V-08", CheckStatus.PENDING_MANUAL, $"IFolderView 조회 실패: {s.Icons.Steps[^1].Call} = {s.Icons.Steps[^1].HResult}");

        return [topology, dpi, icons];
    }

    private static object Node(WindowNode n) => new
    {
        Handle = Hex(n.Handle),
        n.Class,
        n.ProcessId,
        Style = $"0x{n.Style:X8}",
        ExStyle = $"0x{n.ExStyle:X8}",
        n.Visible,
        n.Rect,
        Children = n.Children.Select(Node),
    };

    private static string? Hex(nint handle) => handle == 0 ? null : $"0x{handle:X}";
}
