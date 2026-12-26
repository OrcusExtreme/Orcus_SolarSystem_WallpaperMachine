using System.Globalization;
using System.Text;
using SystemBG.Core;
using SystemBG.Host.Diagnostics;

const string usage = """
    사용법: SystemBG --diag ephem [옵션]
      --utc <ISO 8601>          조회 시각(기본: 현재)
      --source <auto|kepler>    kepler는 캐시와 시드를 무시하고 오프라인 폴백만 사용
      --refresh <id[,id...]>    지정한 천체만 Horizons에서 캐시를 받은 뒤 조회
      --seed <path>             시드 DB 경로
      --portable                실행 파일 옆 .\data를 데이터 폴더로 사용
    """;

Console.OutputEncoding = Encoding.UTF8;
string? diag = null, seed = null;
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
            case "--portable":
                portable = true;
                break;
            default:
                throw new FormatException($"알 수 없는 인자: {args[i]}");
        }
    }

    if (diag != "ephem")
        throw new FormatException("현재 단계에서는 --diag ephem만 지원합니다.");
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
return await DiagCommands.EphemAsync(AppPaths.Resolve(AppContext.BaseDirectory, portable), seed, utc, keplerOnly, refresh, cancel.Token);
