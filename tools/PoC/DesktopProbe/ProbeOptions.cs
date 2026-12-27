using System.Globalization;

namespace DesktopProbe;

internal enum ProbeCommand
{
    Layer,
    Input,
    Icons,
    Policy,
    Restore,
}

internal enum LayerContent
{
    Color,
    WebView,
}

internal enum InputBackend
{
    RawInput,
    LowLevelHook,
}

/// <param name="Seconds">자동 종료까지의 시간. 끝나면 ESC와 같은 경로로 복원한다.</param>
internal sealed record ProbeOptions(
    ProbeCommand Command, int Seconds, bool SendSplitMessage, bool Layered, bool LayeredFix, LayerContent Content, bool DefaultOcclusion, InputBackend Backend,
    bool ForceGc, bool ReapplyWallpaper)
{
    public const int MaxSeconds = 600;

    public const string Usage = """
        사용법: DesktopProbe <명령> --interactive [옵션]
        바탕화면이나 전역 입력을 실제로 건드리므로 --interactive 없이는 아무것도 하지 않는다.
        ESC, Ctrl+C, 창 닫기, 시간 만료 중 무엇으로 끝나도 원래 상태로 되돌린다.

          layer     아이콘 뒤에 시험 창을 넣는다(V-01~V-05, V-14, V-17)
            --content <color|webview>       시험 창 내용(기본 color)
            --send-052c                     배경이 분리되지 않았으면 Progman에 0x052C를 보낸다
            --no-layered                    Raised에서 WS_EX_LAYERED 없이 넣는다(V-02 비교)
            --layered-fix                   WS_EX_LAYERED를 부모에 넣은 뒤 적용한다. color에서는 기본 순서, 제거,
                                            고친 순서를 차례로 확인해 비교한다
            --default-occlusion             Chromium의 가림 판정을 끄지 않는다(V-05 비교)
          input     전역 마우스 이벤트를 세고 처리 시간을 잰다. 좌표는 남기지 않는다(V-06, V-07)
            --backend <rawinput|llhook>     기본 rawinput
            --force-gc                      측정 중 1초마다 전체 GC를 일으킨다
          icons     IFolderView 위치와 UI Automation 경계를 비교한다. 이름은 읽지 않는다(V-08, V-09)
          policy    전체 화면 신호와 절전 모드 상태가 바뀔 때마다 출력한다(V-13, V-18)
          restore   바탕화면을 다시 그린다(V-17)
            --reapply-wallpaper             현재 배경화면을 다시 적용한다

          공통
            --seconds <1..600>              자동 종료 시간(기본 30)
        """;

    /// <exception cref="FormatException">명령이나 옵션이 잘못됐거나 --interactive가 없다.</exception>
    public static ProbeOptions Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
            throw new FormatException("명령이 필요합니다.");
        ProbeCommand command = args[0] switch
        {
            "layer" => ProbeCommand.Layer,
            "input" => ProbeCommand.Input,
            "icons" => ProbeCommand.Icons,
            "policy" => ProbeCommand.Policy,
            "restore" => ProbeCommand.Restore,
            _ => throw new FormatException($"알 수 없는 명령: {args[0]}"),
        };

        bool interactive = false;
        var options = new ProbeOptions(command, 30, false, true, false, LayerContent.Color, false, InputBackend.RawInput, false, false);
        for (int i = 1; i < args.Count; i++)
        {
            string name = args[i];
            string Next() => ++i < args.Count ? args[i] : throw new FormatException($"{name}에 값이 필요합니다.");
            options = (command, name) switch
            {
                (_, "--interactive") => options,
                (_, "--seconds") => options with { Seconds = ParseSeconds(Next()) },
                (ProbeCommand.Layer, "--send-052c") => options with { SendSplitMessage = true },
                (ProbeCommand.Layer, "--no-layered") => options with { Layered = false },
                (ProbeCommand.Layer, "--layered-fix") => options with { LayeredFix = true },
                (ProbeCommand.Layer, "--default-occlusion") => options with { DefaultOcclusion = true },
                (ProbeCommand.Layer, "--content") => options with
                {
                    Content = Next() switch
                    {
                        "color" => LayerContent.Color,
                        "webview" => LayerContent.WebView,
                        _ => throw new FormatException("--content는 color 또는 webview여야 합니다."),
                    },
                },
                (ProbeCommand.Input, "--backend") => options with
                {
                    Backend = Next() switch
                    {
                        "rawinput" => InputBackend.RawInput,
                        "llhook" => InputBackend.LowLevelHook,
                        _ => throw new FormatException("--backend는 rawinput 또는 llhook이어야 합니다."),
                    },
                },
                (ProbeCommand.Input, "--force-gc") => options with { ForceGc = true },
                (ProbeCommand.Restore, "--reapply-wallpaper") => options with { ReapplyWallpaper = true },
                _ => throw new FormatException($"{args[0]} 명령이 모르는 옵션: {name}"),
            };
            interactive |= name == "--interactive";
        }

        if (options.LayeredFix && !options.Layered)
            throw new FormatException("--no-layered와 --layered-fix는 함께 쓸 수 없습니다.");
        return interactive ? options : throw new FormatException("실제 바탕화면이나 입력을 건드리는 명령입니다. 직접 실행하려면 --interactive를 붙이십시오.");
    }

    private static int ParseSeconds(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int seconds) && seconds is >= 1 and <= MaxSeconds
            ? seconds
            : throw new FormatException($"--seconds는 1에서 {MaxSeconds} 사이여야 합니다.");
}
