using System.Globalization;
using System.Reflection;
using System.Text;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Host.Diagnostics;
using Serilog.Core;
using Serilog.Events;

const string usage = """
    사용법: OrcusSolarSystemWallpaperMachine --diag <ephem|status|poc-inspect> [옵션]
      ephem   전 천체의 위치
        --utc <ISO 8601>          조회 시각(기본: 현재)
        --source <auto|kepler>    kepler는 캐시와 시드를 무시하고 오프라인 폴백만 사용
        --refresh <id[,id...]>    지정한 천체만 Horizons에서 캐시를 받은 뒤 조회
      status  설정, 네트워크, 갱신 대기열, 보존 정책의 상태(요청을 보내지 않음)
      poc-inspect  바탕화면 창 계층, 모니터, 아이콘 배치, WebView2 버전(읽기 전용)
        --out <path>              저장할 파일(기본: 데이터 폴더의 diag\poc-inspect.json)
      공통
        --seed <path>             시드 DB 경로
        --portable                실행 파일 옆 .\data를 데이터 폴더로 사용
    """;

Console.OutputEncoding = Encoding.UTF8;
string? diag = null, seed = null, outFile = null;
DateTimeOffset utc = DateTimeOffset.UtcNow;
bool keplerOnly = false, portable = false;
string[] refresh = [];

try
{
    for (int i = 0; i < args.Length; i++)
    {
        string Next() => ++i < args.Length ? args[i] : throw new FormatException($"{args[i - 1]}에 값이 필요합니다.");
        switch (args[i])
        {
            case "--diag":
                diag = Next();
                break;
            case "--utc":
                utc = DateTimeOffset.Parse(Next(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
                break;
            case "--source":
                keplerOnly = Next() switch
                {
                    "auto" => false,
                    "kepler" => true,
                    _ => throw new FormatException("--source는 auto 또는 kepler여야 합니다."),
                };
                break;
            case "--refresh":
                refresh = Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                break;
            case "--seed":
                seed = Next();
                break;
            case "--out":
                outFile = Next();
                break;
            case "--portable":
                portable = true;
                break;
            default:
                throw new FormatException($"알 수 없는 인자: {args[i]}");
        }
    }

    if (diag is not ("ephem" or "status" or "poc-inspect"))
        throw new FormatException("현재 단계에서는 --diag ephem, status, poc-inspect만 지원합니다.");
}
catch (FormatException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine(usage);
    return 2;
}

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancel.Cancel();
};

AppPaths paths = AppPaths.Resolve(AppContext.BaseDirectory, portable);
using Logger log = LogSetup.Create(paths.LogDir, PiiScrubber.ForCurrentUser());
log.Event(
    LogEventLevel.Information, "app.start",
    ("version", Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion),
    ("osBuild", Environment.OSVersion.Version.Build), ("args", args));
int exitCode = 1;
try
{
    exitCode = diag switch
    {
        "ephem" => await DiagCommands.EphemAsync(paths, seed, utc, keplerOnly, refresh, log, cancel.Token),
        "status" => await DiagCommands.StatusAsync(paths, seed, log),
        _ => PocInspectCommand.Run(paths, outFile, log),
    };
    return exitCode;
}
catch (Exception ex)
{
    log.Event(LogEventLevel.Error, "app.fail", ex);
    throw;
}
finally
{
    log.Event(LogEventLevel.Information, "app.stop", ("exitCode", exitCode));
}
