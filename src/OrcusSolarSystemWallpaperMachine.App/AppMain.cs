using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Microsoft.Web.WebView2.Core;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Desktop;
using OrcusSolarSystemWallpaperMachine.Desktop.Binding;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Host;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog.Core;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.App;

internal static class AppMain
{
    private const string Title = "Orcus SolarSystem WallpaperMachine";

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // UI 스레드의 예외를 대화 상자로 붙잡아 두지 않는다. 바로 끝나야 레이어가 사라지고 감시 프로그램이 다시 시작한다.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        if (AppOptions.Parse(args) is not { } options)
        {
            Tell(AppOptions.Usage, MessageBoxIcon.Warning);
            return 2;
        }

        AppPaths paths = options.OutDir is { } dir
            ? new AppPaths(Path.Combine(Path.GetFullPath(dir), "data"), AppContext.BaseDirectory)
            : AppPaths.Resolve(AppContext.BaseDirectory, options.Portable);
        AppText text = AppText.Of("auto"); // 설정을 읽지 않고도 동작해야 하므로 Windows의 표시 언어를 따른다
        return options.Command switch
        {
            AppCommand.Restore => Restore(paths, options.ReapplyWallpaper, text),
            AppCommand.Quit => Quit(text),
            _ => Run(paths, options, text),
        };
    }

    /// <summary>상주 프로그램이 없어도 동작한다. 여러 번 실행해도 결과가 같다.</summary>
    private static int Restore(AppPaths paths, bool reapplyWallpaper, AppText text)
    {
        using var instance = new AppInstance();
        RestoreReport report = new DesktopRestorer(new Win32DesktopShell(), new RunFiles(paths.RunDir), instance).Run(reapplyWallpaper);
        Tell(
            text[
                $"""
                실행 중이던 프로그램: {(report.WasRunning ? (report.Stopped ? "끝냄" : "끝내지 못함") : "없음")}
                비정상 종료 표시: {(report.HadLock ? "있어서 지움" : "없음")}
                바탕화면 다시 그리기: {(report.ShellFound ? "완료" : "바탕화면 창을 찾지 못함")}
                결과: {(report.Ok ? "복원 완료" : "복원하지 못함")}
                """,
                $"""
                Running program: {(report.WasRunning ? (report.Stopped ? "stopped" : "could not be stopped") : "none")}
                Leftover crash marker: {(report.HadLock ? "found and removed" : "none")}
                Desktop redraw: {(report.ShellFound ? "done" : "the desktop window was not found")}
                Result: {(report.Ok ? "restored" : "not restored")}
                """],
            report.Ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
        return report.Ok ? 0 : 1;
    }

    private static int Quit(AppText text)
    {
        using var instance = new AppInstance();
        bool running = instance.RequestQuit(), stopped = !running || instance.WaitForExit(DesktopRestorer.QuitTimeout);
        Tell(
            !running ? text["실행 중이 아닙니다.", "Not running."]
            : stopped ? text["끝냈습니다.", "Stopped."]
            : text["10초 안에 끝나지 않았습니다. --restore를 써 보십시오.", "It did not stop within 10 seconds. Try --restore."],
            MessageBoxIcon.Information);
        return stopped ? 0 : 1;
    }

    private static int Run(AppPaths paths, AppOptions options, AppText text)
    {
        bool selfTest = options.Command == AppCommand.SelfTest;
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        SynchronizationContext ui = SynchronizationContext.Current!;
        DesktopApp? app = null;
        // 자동 점검은 다른 이름을 써서 실제로 실행 중인 프로그램과 섞이지 않는다.
        using var instance = new AppInstance(selfTest ? $"OrcusSolarSystemWallpaperMachine.App.SelfTest.{Environment.ProcessId}" : "OrcusSolarSystemWallpaperMachine.App");
        if (!instance.TryClaim(() => ui.Post(_ => app?.Quit(), null), () => ui.Post(_ => app?.OpenSettings(), null)))
        {
            // 이미 실행 중이다. 사용자가 다시 실행한 것이면 찾고 있다는 뜻이므로 설정 창을 열어 준다.
            const int anyProcess = -1;
            DesktopNative.AllowSetForegroundWindow(anyProcess);
            if (!options.Autostart && !instance.RequestShow())
                Tell(text["이미 실행 중입니다. 알림 영역의 Orcus SolarSystem WallpaperMachine 아이콘을 확인하십시오.", "Already running. Look for the Orcus SolarSystem WallpaperMachine icon in the notification area."], MessageBoxIcon.Information);
            return 0;
        }

        try
        {
            CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Tell(
                text["WebView2 런타임이 필요합니다.\nhttps://developer.microsoft.com/microsoft-edge/webview2/ 에서 Evergreen 런타임을 설치하십시오.",
                    "The WebView2 runtime is required.\nInstall the Evergreen runtime from https://developer.microsoft.com/microsoft-edge/webview2/"], MessageBoxIcon.Warning);
            return 3;
        }

        using Logger log = LogSetup.Create(paths.LogDir, PiiScrubber.ForCurrentUser());
        using IDisposable crashes = CrashLog.Attach(log);
        string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";
        log.Event(
            LogEventLevel.Information, "app.start",
            ("version", version), ("osBuild", Environment.OSVersion.Version.Build), ("recovered", options.Recovered), ("safeMode", options.SafeMode), ("selfTest", selfTest));

        RunFiles files;
        EphemerisRuntime runtime;
        try
        {
            files = new RunFiles(paths.RunDir);
            runtime = new EphemerisRuntime(paths, seedDb: null, keplerOnly: false, log);
        }
        catch (Exception ex)
        {
            // 디스크가 가득 찼거나 파일이 빠졌다. 트레이가 뜨기 전이라 알리지 않으면 사용자는 아무 일도 없었다고 여긴다.
            log.Event(LogEventLevel.Fatal, "app.start.fail", ex);
            if (!selfTest && !options.Recovered)
                Tell(text[$"시작하지 못했습니다. 기록을 확인하십시오.\n{paths.LogDir}", $"Could not start. See the log.\n{paths.LogDir}"], MessageBoxIcon.Error);
            return 1;
        }

        try
        {
            UiSources sources = Sources(runtime, paths);
            if (selfTest)
                return SelfTest.Run(runtime, sources, paths, files, options, version, log);

            using var desktop = app = new DesktopApp(new WindowsDesktop(), runtime, sources, paths, files, options, version, log);
            using var tray = new TrayIcon(app, sources.Scale.Presets, paths.LogDir);
            app.Finished += Application.ExitThread;
            if (!options.Recovered && !options.NoGuardian && !app.InSafeMode)
                StartGuardian(options.Portable, log);
            app.Start();
            Application.Run();
            return 0;
        }
        finally
        {
            Task.Run(() => runtime.DisposeAsync().AsTask()).GetAwaiter().GetResult();
            log.Event(LogEventLevel.Information, "app.stop");
        }
    }

    private static void StartGuardian(bool portable, Logger log)
    {
        string[] arguments = ["--watch", Environment.ProcessId.ToString(CultureInfo.InvariantCulture), .. portable ? ["--portable"] : Array.Empty<string>()];
        try
        {
            using var guardian = Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "OrcusSolarSystemWallpaperMachine.Guardian.exe"), arguments) { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            log.Event(LogEventLevel.Error, "guardian.start.fail", ("error", ex.NativeErrorCode)); // 감시 없이도 동작한다. 잠금 파일이 남으면 다음 실행이 정리한다.
        }
    }

    private static UiSources Sources(EphemerisRuntime runtime, AppPaths paths) => new(
        runtime.Bodies, runtime.Details, runtime.Missions, runtime.Constellations,
        ScalePresetCatalog.Load(Path.Combine(paths.CatalogDir, "scale_presets.json")), runtime.Settings, runtime.Service,
        new SimClock(runtime.TimeScales, TimeProvider.System, runtime.Bus), runtime.TimeScales);

    /// <summary>명령줄에서 불렀으면 그 콘솔에, 아니면 대화 상자로 알린다.</summary>
    private static void Tell(string message, MessageBoxIcon icon)
    {
        const int parent = -1;
        // 창 프로그램은 콘솔에서 불려도 콘솔이 없다. 파이프나 파일로 돌렸으면 그쪽에 쓴다.
        if (DesktopNative.AttachConsole(parent) || Console.OpenStandardOutput() != Stream.Null)
        {
            Console.WriteLine(message); // 콘솔의 인코딩은 부른 쪽의 것이므로 바꾸지 않는다
        }
        else
        {
            MessageBox.Show(message, Title, MessageBoxButtons.OK, icon);
        }
    }
}
