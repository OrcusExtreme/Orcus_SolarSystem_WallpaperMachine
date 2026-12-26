using System.Text;
using System.Windows.Forms;

namespace DesktopProbe;

internal static class ProbeMain
{
    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        ProbeOptions options;
        try
        {
            options = ProbeOptions.Parse(args);
        }
        catch (FormatException ex)
        {
            Console.Error.WriteLine(ex.Message);
            Console.Error.WriteLine(ProbeOptions.Usage);
            return 2;
        }

        // ESC를 받을 수 없는 환경(스크립트, CI, 자동화 도구)에서는 시작하지 않는다.
        if (Console.IsInputRedirected || !Environment.UserInteractive)
        {
            Console.Error.WriteLine("키 입력을 받을 수 있는 터미널에서 직접 실행하십시오.");
            return 3;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        try
        {
            switch (options.Command)
            {
                case ProbeCommand.Layer:
                    var layer = new LayerProbe(options);
                    layer.Run();
                    return layer.ExitCode;
                case ProbeCommand.Input:
                    new InputProbe(options).Run();
                    return 0;
                case ProbeCommand.Icons:
                    return IconProbe.Run();
                case ProbeCommand.Policy:
                    PolicyProbe.Run(options.Seconds);
                    return 0;
                default:
                    return DesktopRestore.Run(options.ReapplyWallpaper);
            }
        }
        catch (Exception ex)
        {
            // 복원은 각 명령의 finally에서 이미 끝났다.
            Console.Error.WriteLine($"실패: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }
}
