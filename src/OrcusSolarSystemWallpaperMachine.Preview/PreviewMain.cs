using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using OrcusSolarSystemWallpaperMachine.Host;
using OrcusSolarSystemWallpaperMachine.Ipc;
using Serilog.Core;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.Preview;

internal static class PreviewMain
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool portable = false, webGl = true, perf = false;
        string? outDir = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--portable")
                portable = true;
            else if (args[i] == "--no-webgl")
                webGl = false;
            else if (args[i] is "--self-test" or "--perf" && i + 1 < args.Length)
                (perf, outDir) = (args[i] == "--perf", Path.GetFullPath(args[++i]));
            else
                return Fail("사용법: OrcusSolarSystemWallpaperMachine.Preview [--portable] [--no-webgl] [--self-test <결과 폴더> | --perf <결과 폴더>]", outDir is not null, 2);
        }

        // 자동 실행은 사용자의 설정과 캐시를 건드리지 않도록 결과 폴더 안에 데이터를 둔다.
        AppPaths paths = outDir is null
            ? AppPaths.Resolve(AppContext.BaseDirectory, portable)
            : new AppPaths(Path.Combine(outDir, "data"), AppContext.BaseDirectory);
        using Logger log = LogSetup.Create(paths.LogDir, PiiScrubber.ForCurrentUser());
        using IDisposable crashes = CrashLog.Attach(log);

        try
        {
            CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return Fail(
                "WebView2 런타임이 필요합니다.\nhttps://developer.microsoft.com/microsoft-edge/webview2/ 에서 Evergreen 런타임을 설치하십시오.",
                outDir is not null, 3);
        }

        string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";
        log.Event(LogEventLevel.Information, "preview.start", ("version", version));
        var runtime = new EphemerisRuntime(paths, seedDb: null, keplerOnly: false, log);
        try
        {
            if (outDir is not null)
                runtime.Settings.Patch(new JsonObject { [SettingKeys.Language] = "ko" }); // 자동 실행은 한국어 문구를 확인한다
            using var form = new PreviewForm(paths, Sources(runtime, paths), version, webGl, log);
            if (outDir is not null)
                return perf ? PerfRun.Run(form, outDir) : SelfTest.Run(form, outDir, webGl);
            Application.Run(form);
            return 0;
        }
        finally
        {
            Task.Run(() => runtime.DisposeAsync().AsTask()).GetAwaiter().GetResult();
            log.Event(LogEventLevel.Information, "preview.stop");
        }
    }

    private static UiSources Sources(EphemerisRuntime runtime, AppPaths paths) => new(
        runtime.Bodies, runtime.Details, runtime.Missions, runtime.Constellations,
        ScalePresetCatalog.Load(Path.Combine(paths.CatalogDir, "scale_presets.json")), runtime.Settings, runtime.Service,
        new SimClock(runtime.TimeScales, TimeProvider.System), runtime.TimeScales);

    private static int Fail(string message, bool silent, int code)
    {
        if (silent)
            Console.Error.WriteLine(message);
        else
            MessageBox.Show(message, "Orcus SolarSystem WallpaperMachine 미리보기", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return code;
    }
}
