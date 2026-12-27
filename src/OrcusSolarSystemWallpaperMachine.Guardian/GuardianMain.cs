using System.Globalization;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using Serilog.Core;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.Guardian;

/// <summary><c>OrcusSolarSystemWallpaperMachine.Guardian --watch &lt;프로세스 번호&gt; [--portable]</c>. 상주 프로그램이 시작한다.</summary>
internal static class GuardianMain
{
    private static int Main(string[] args)
    {
        if (args is not ["--watch", var number, ..] || !int.TryParse(number, CultureInfo.InvariantCulture, out int pid) || pid <= 0)
            return 2;
        bool portable = args.Contains("--portable");
        AppPaths paths = AppPaths.Resolve(AppContext.BaseDirectory, portable);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            // 상주 프로그램이 파일을 쓰고 있으면 옆에 새 파일을 만들어 적는다.
            using Logger log = LogSetup.Create(paths.LogDir, PiiScrubber.ForCurrentUser());
            log.Event(LogEventLevel.Fatal, "guardian.fail", e.ExceptionObject as Exception);
        };
        var files = new RunFiles(paths.RunDir);
        string[] restart = portable ? ["--recovered", "--portable"] : ["--recovered"];
        var target = new WatchedProcess(Path.Combine(AppContext.BaseDirectory, "OrcusSolarSystemWallpaperMachine.App.exe"), restart);
        var loop = new GuardianLoop(target, files, new DesktopRestorer(new Win32DesktopShell(), files, new AppInstance()), TimeProvider.System);
        loop.Decided += (code, decision) =>
        {
            if (decision.Verdict == GuardianVerdict.Finished)
                return;
            // 상주 프로그램이 끝난 뒤에만 기록하므로 로그 파일을 두고 다투지 않는다.
            using Logger log = LogSetup.Create(paths.LogDir, PiiScrubber.ForCurrentUser());
            log.Event(
                LogEventLevel.Error, "guardian.crash",
                ("exitCode", code), ("verdict", decision.Verdict.ToString()), ("recent", decision.Crashes.Count), ("delaySec", decision.Delay.TotalSeconds));
        };
        return loop.Run(pid) == GuardianVerdict.Finished ? 0 : 1;
    }
}
