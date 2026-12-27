using System.Runtime.InteropServices;
using OrcusSolarSystemWallpaperMachine.Host.Desktop;

namespace DesktopProbe;

internal enum LayerVerdict
{
    Visible,
    SamplingError,
    Covered,
    NotComposed,
    NotPainted,
}

/// <param name="Screen">화면에서 읽은 색(COLORREF).</param>
/// <param name="Surface">시험 창 자신의 표면에서 읽은 색. 표면이 없으면 <see cref="LayerDiagnosis.InvalidColor"/>.</param>
/// <param name="Above">WindowFromPoint가 준 창의 클래스.</param>
/// <param name="Exposed">그 창이 바탕화면에 속한다. 거짓이면 다른 프로그램이 가린 지점이다.</param>
internal readonly record struct PixelSample(PixelPoint At, uint Screen, uint Surface, string Above, bool Exposed);

/// <summary>표식 색이 화면에 보이지 않는 이유를 가른다(V-01, V-02).</summary>
internal static class LayerDiagnosis
{
    public const uint InvalidColor = 0xFFFFFFFF;

    /// <summary>화면을 가로세로 5등분한 안쪽 교점 16곳.</summary>
    public static PixelPoint[] Grid(PixelRect r) =>
    [
        .. from y in Enumerable.Range(1, 4)
           from x in Enumerable.Range(1, 4)
           select new PixelPoint(r.Left + (r.Width * x / 5), r.Top + (r.Height * y / 5)),
    ];

    /// <param name="samplingOk">맨 위에 띄운 대조 점의 색을 화면에서 제대로 읽었다.</param>
    public static LayerVerdict Judge(IReadOnlyList<PixelSample> samples, uint expected, bool samplingOk)
    {
        int exposed = samples.Count(s => s.Exposed), visible = samples.Count(s => s.Exposed && s.Screen == expected);
        // 아이콘이 놓인 지점은 색이 다를 수 있어 과반으로 본다.
        if (visible * 2 > exposed)
            return LayerVerdict.Visible;
        if (!samplingOk)
            return LayerVerdict.SamplingError;
        if (exposed == 0)
            return LayerVerdict.Covered;
        return samples.Count(s => s.Surface == expected) * 2 > samples.Count ? LayerVerdict.NotComposed : LayerVerdict.NotPainted;
    }

    public static string Explain(LayerVerdict verdict) => verdict switch
    {
        LayerVerdict.Visible => "보임",
        LayerVerdict.SamplingError => "샘플링 오류(맨 위에 띄운 대조 점의 색도 읽지 못함)",
        LayerVerdict.Covered => "가림(모든 지점을 다른 프로그램이 덮음. 창을 최소화하고 다시 실행)",
        LayerVerdict.NotComposed => "합성 누락(시험 창 표면에는 색이 있고 가린 창도 없는데 화면에 나오지 않음)",
        _ => "표면 없음(시험 창에 색이 그려지지 않음. Raised에서 WS_EX_LAYERED가 없으면 이렇게 됨)",
    };

    public static string Hex(uint colorRef) =>
        colorRef == InvalidColor ? "없음" : $"#{colorRef & 0xFF:X2}{(colorRef >> 8) & 0xFF:X2}{(colorRef >> 16) & 0xFF:X2}";

    /// <summary>많이 나온 순서로 색 세 가지까지.</summary>
    public static string Colors(IEnumerable<uint> colors) =>
        string.Join(", ", colors.GroupBy(c => c).OrderByDescending(g => g.Count()).Take(3).Select(g => $"{Hex(g.Key)} {g.Count()}곳"));
}

/// <summary>창의 스타일과 표시 상태를 읽기만 한다. 제목은 읽지 않는다.</summary>
internal static class WindowReport
{
    private static readonly (uint Mask, string Name)[] Styles =
    [
        (0x80000000, "WS_POPUP"), (0x40000000, "WS_CHILD"), (0x20000000, "WS_MINIMIZE"), (0x10000000, "WS_VISIBLE"),
        (0x08000000, "WS_DISABLED"), (0x04000000, "WS_CLIPSIBLINGS"), (0x02000000, "WS_CLIPCHILDREN"),
    ];

    private static readonly (uint Mask, string Name)[] ExStyles =
    [
        (0x00000008, "WS_EX_TOPMOST"), (0x00000020, "WS_EX_TRANSPARENT"), (0x00000080, "WS_EX_TOOLWINDOW"), (0x00080000, "WS_EX_LAYERED"),
        (0x00200000, "WS_EX_NOREDIRECTIONBITMAP"), (0x02000000, "WS_EX_COMPOSITED"), (0x08000000, "WS_EX_NOACTIVATE"),
    ];

    public static string StyleNames(uint style) => Names(style, Styles);

    public static string ExStyleNames(uint exStyle) => Names(exStyle, ExStyles);

    public static string Describe(string label, nint window)
    {
        uint style = unchecked((uint)NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlStyle));
        uint exStyle = unchecked((uint)NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlExStyle));
        string layered = ProbeNative.GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags)
            ? $"alpha={alpha}, flags=0x{flags:X}"
            : "값 없음(설정하지 않았거나 UpdateLayeredWindow를 씀)";
        var placement = new ProbeNative.WindowPlacement { Length = Marshal.SizeOf<ProbeNative.WindowPlacement>() };
        NativeMethods.Rect at = default;
        string shown = "읽기 실패";
        if (ProbeNative.GetWindowPlacement(window, ref placement))
        {
            at = placement.Normal;
            shown = $"showCmd={placement.ShowCommand}, flags=0x{placement.Flags:X}, ({at.Left}, {at.Top})~({at.Right}, {at.Bottom})";
        }
        return $"""
            {label} 0x{window:X}
              스타일 0x{style:X8} {StyleNames(style)}
              확장 0x{exStyle:X8} {ExStyleNames(exStyle)}
              WS_EX_LAYERED {Has(exStyle, 0x00080000)}, WS_EX_NOREDIRECTIONBITMAP {Has(exStyle, 0x00200000)}, WS_CLIPSIBLINGS {Has(style, 0x04000000)}, IsWindowVisible {NativeMethods.IsWindowVisible(window)}
              SetLayeredWindowAttributes: {layered}
              GetWindowPlacement: {shown}
            """;
    }

    private static string Has(uint value, uint mask) => (value & mask) != 0 ? "있음" : "없음";

    private static string Names(uint value, (uint Mask, string Name)[] known) =>
        string.Join(" | ", known.Where(k => (value & k.Mask) != 0).Select(k => k.Name)) is { Length: > 0 } names ? names : "-";
}
