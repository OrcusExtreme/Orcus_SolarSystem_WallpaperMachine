namespace OrcusSolarSystemWallpaperMachine.Host.Desktop;

internal readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;

    public int Height => Bottom - Top;

    public bool Contains(PixelRect other) =>
        Left <= other.Left && Top <= other.Top && Right >= other.Right && Bottom >= other.Bottom;

    public bool Contains(PixelPoint at) => at.X >= Left && at.X < Right && at.Y >= Top && at.Y < Bottom;

    public bool Intersects(PixelRect other) => Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

    public PixelRect Union(PixelRect other) =>
        new(Math.Min(Left, other.Left), Math.Min(Top, other.Top), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));

    public PixelRect Intersect(PixelRect other)
    {
        int left = Math.Max(Left, other.Left), top = Math.Max(Top, other.Top);
        return new(left, top, Math.Max(left, Math.Min(Right, other.Right)), Math.Max(top, Math.Min(Bottom, other.Bottom)));
    }

    /// <param name="by">음수면 줄인다.</param>
    public PixelRect Inflate(int by) => new(Left - by, Top - by, Right + by, Bottom + by);

    public PixelRect Offset(int dx, int dy) => new(Left + dx, Top + dy, Right + dx, Bottom + dy);
}

/// <summary>창 하나의 읽기 전용 스냅샷. 창 제목은 개인정보가 될 수 있어 읽지 않는다.</summary>
/// <param name="Children">Z-order 순서(위에서 아래)의 직계 자식.</param>
internal sealed record WindowNode(
    nint Handle, string Class, int ProcessId, uint Style, uint ExStyle, bool Visible, PixelRect Rect, IReadOnlyList<WindowNode> Children)
{
    public WindowNode? Child(string className) => Children.FirstOrDefault(c => c.Class == className);
}

internal enum DesktopTopologyKind
{
    NoShell,
    Raised,
    Legacy,
    Unsplit,
    Unknown,
}

/// <summary>바탕화면 창 계층의 판정 결과(계획서 §3.1, §3.2.2의 Detect).</summary>
/// <param name="Parent">레이어 창을 넣을 부모. 없으면 0.</param>
/// <param name="Wallpaper">배경을 그리는 WorkerW. Unsplit이면 0.</param>
internal sealed record DesktopTopology(DesktopTopologyKind Kind, nint Parent, nint DefView, nint ListView, nint Wallpaper)
{
    private const string DefViewClass = "SHELLDLL_DefView";
    private const string WorkerClass = "WorkerW";

    /// <param name="topLevel">Z-order 순서의 최상위 창.</param>
    public static DesktopTopology Classify(IReadOnlyList<WindowNode> topLevel, PixelRect virtualScreen)
    {
        WindowNode? progman = topLevel.FirstOrDefault(w => w.Class == "Progman");
        if (progman is null)
            return new(DesktopTopologyKind.NoShell, 0, 0, 0, 0);

        WindowNode? defView = progman.Child(DefViewClass);
        WindowNode? childWorker = progman.Child(WorkerClass);
        if (defView is not null && childWorker is not null)
            return new(DesktopTopologyKind.Raised, progman.Handle, defView.Handle, ListViewOf(defView), childWorker.Handle);

        WindowNode[] workers = [.. topLevel.Where(w => w.Class == WorkerClass)];
        int host = Array.FindIndex(workers, w => w.ProcessId == progman.ProcessId && w.Child(DefViewClass) is not null);
        if (host >= 0 && host + 1 < workers.Length)
        {
            WindowNode wallpaper = workers[host + 1];
            if (wallpaper.ProcessId == progman.ProcessId && wallpaper.Visible && wallpaper.Rect.Contains(virtualScreen))
            {
                WindowNode icons = workers[host].Child(DefViewClass)!;
                return new(DesktopTopologyKind.Legacy, wallpaper.Handle, icons.Handle, ListViewOf(icons), wallpaper.Handle);
            }
        }

        return defView is not null
            ? new(DesktopTopologyKind.Unsplit, progman.Handle, defView.Handle, ListViewOf(defView), 0)
            : new(DesktopTopologyKind.Unknown, 0, 0, 0, 0);
    }

    /// <summary>불변식 H4: 레이어가 아이콘(DefView)보다 아래, 정적 배경(WorkerW)보다 위에 있다.</summary>
    public bool IsLayerOrderValid(IReadOnlyList<WindowNode> parentChildren, nint layer)
    {
        int Index(nint handle)
        {
            for (int i = 0; i < parentChildren.Count; i++)
                if (parentChildren[i].Handle == handle)
                    return i;
            return -1;
        }

        int at = Index(layer);
        return at >= 0 && Kind switch
        {
            DesktopTopologyKind.Raised => Index(DefView) is >= 0 and var above && above < at && at < Index(Wallpaper),
            DesktopTopologyKind.Unsplit => Index(DefView) is >= 0 and var above && above < at,
            DesktopTopologyKind.Legacy => true,
            _ => false,
        };
    }

    /// <summary>복원 확인용. 핸들, 클래스, 스타일, 자식 순서가 모두 같은지 본다.</summary>
    public static bool SameHierarchy(IReadOnlyList<WindowNode> before, IReadOnlyList<WindowNode> after) =>
        before.Count == after.Count && before.Zip(after).All(pair =>
            pair.First.Handle == pair.Second.Handle && pair.First.Class == pair.Second.Class
            && pair.First.Style == pair.Second.Style && pair.First.ExStyle == pair.Second.ExStyle
            && SameHierarchy(pair.First.Children, pair.Second.Children));

    private static nint ListViewOf(WindowNode defView) => defView.Child("SysListView32")?.Handle ?? 0;
}
