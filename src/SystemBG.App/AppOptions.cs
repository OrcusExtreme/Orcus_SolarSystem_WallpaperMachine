namespace SystemBG.App;

internal enum AppCommand
{
    /// <summary>바탕화면에 상주한다.</summary>
    Run,

    /// <summary>실행 중이면 끝내고 바탕화면을 되돌린다.</summary>
    Restore,
    Quit,

    /// <summary>화면 밖에 만든 가짜 바탕화면에서 스스로 점검한다.</summary>
    SelfTest,
}

/// <param name="Recovered">감시 프로그램이 비정상 종료 뒤에 다시 시작했다.</param>
/// <param name="SafeMode">바탕화면과 입력을 건드리지 않고 트레이만 띄운다.</param>
/// <param name="ReapplyWallpaper">복원할 때 등록된 배경 그림도 다시 읽게 한다.</param>
/// <param name="Autostart">Windows를 시작할 때 실행됐다. 이미 실행 중이면 조용히 끝낸다.</param>
/// <param name="ShowSettings">설정 창을 연다. 이미 실행 중이면 그쪽에서 연다.</param>
internal sealed record AppOptions(
    AppCommand Command, bool Portable = false, bool Recovered = false, bool SafeMode = false, bool NoInput = false, bool NoGuardian = false,
    bool NoWebGl = false, bool ReapplyWallpaper = false, string? OutDir = null, bool Autostart = false, bool ShowSettings = false)
{
    public const string Usage = """
        사용법: SystemBG.App [옵션]
          (없음)                바탕화면에 태양계를 띄우고 트레이에 상주(이미 실행 중이면 설정 창을 엶)
            --settings          설정 창도 함께 엶
            --autostart         Windows 시작 프로그램으로 등록할 때 쓰는 표시(이미 실행 중이면 아무것도 하지 않음)
            --no-input          마우스와 단축키를 쓰지 않고 화면만 표시
            --no-guardian       감시 프로그램 없이 실행
            --no-webgl          2D로 그림
            --safe-mode         바탕화면에 결합하지 않고 트레이만 표시
          --restore             실행 중이면 끝내고 바탕화면을 원래대로 되돌림
            --reapply-wallpaper 등록된 배경 그림도 다시 읽음
          --quit                실행 중인 프로그램을 끝냄
          --self-test <폴더>    화면 밖의 가짜 바탕화면에서 점검(실제 바탕화면과 입력은 쓰지 않음)
          공통
            --portable          실행 파일 옆 .\data를 데이터 폴더로 사용
        """;

    /// <returns>알 수 없는 인자가 있거나 함께 쓸 수 없으면 null.</returns>
    public static AppOptions? Parse(IReadOnlyList<string> args)
    {
        var options = new AppOptions(AppCommand.Run);
        AppCommand? command = null;
        for (int i = 0; i < args.Count; i++)
        {
            AppCommand? named = args[i] switch { "--restore" => AppCommand.Restore, "--quit" => AppCommand.Quit, "--self-test" => AppCommand.SelfTest, _ => null };
            if (named is not null)
            {
                if (command is not null)
                    return null;
                command = named;
                if (named == AppCommand.SelfTest)
                {
                    if (++i >= args.Count || args[i].StartsWith("--", StringComparison.Ordinal))
                        return null;
                    options = options with { OutDir = args[i] };
                }

                continue;
            }

            AppOptions? next = args[i] switch
            {
                "--portable" => options with { Portable = true },
                "--autostart" => options with { Autostart = true },
                "--settings" => options with { ShowSettings = true },
                "--recovered" => options with { Recovered = true },
                "--safe-mode" => options with { SafeMode = true },
                "--no-input" => options with { NoInput = true },
                "--no-guardian" => options with { NoGuardian = true },
                "--no-webgl" => options with { NoWebGl = true },
                "--reapply-wallpaper" => options with { ReapplyWallpaper = true },
                _ => null,
            };
            if (next is null)
                return null;
            options = next;
        }

        return options.ReapplyWallpaper && command != AppCommand.Restore ? null : options with { Command = command ?? AppCommand.Run };
    }
}
