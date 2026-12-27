using System.Text;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Parsing;

namespace OrcusSolarSystemWallpaperMachine.Core.Logging;

/// <summary>파일 로거 구성: <c>logs\orcussolarsystemwallpapermachine-YYYYMMDD.log</c>, 파일당 2MB, 최대 5개(§11.4.1, D-12).</summary>
public static class LogSetup
{
    public const long MaxFileBytes = 2 * 1024 * 1024;
    public const int MaxFiles = 5;

    public static Logger Create(string logDir, PiiScrubber scrubber, LogEventLevel level = LogEventLevel.Information) =>
        new LoggerConfiguration()
            .MinimumLevel.Is(level)
            .WriteTo.File(
                new ScrubbingClefFormatter(scrubber, sessionId: Guid.NewGuid().ToString("N")[..8]),
                Path.Combine(logDir, "orcussolarsystemwallpapermachine-.log"),
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                fileSizeLimitBytes: MaxFileBytes,
                retainedFileCountLimit: MaxFiles,
                encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
            .CreateLogger();
}

public static class LogEvents
{
    internal const string EventProperty = "evt";

    private static readonly MessageTemplate NoMessage = new("", []);

    /// <summary>이벤트 사전(§11.4.1)의 항목 하나를 기록한다. 창 제목·프로세스 이름·파일 이름은 필드로 넘기지 않는다.</summary>
    /// <param name="evt">예: <c>eph.fetch</c>.</param>
    public static void Event(
        this ILogger log, LogEventLevel level, string evt, Exception? exception, params ReadOnlySpan<(string Name, object? Value)> fields)
    {
        if (!log.IsEnabled(level))
            return;
        var properties = new List<LogEventProperty>(fields.Length + 1) { new(EventProperty, new ScalarValue(evt)) };
        foreach ((string name, object? value) in fields)
        {
            if (log.BindProperty(name, value, destructureObjects: false, out LogEventProperty? property))
                properties.Add(property);
        }

        log.Write(new LogEvent(DateTimeOffset.Now, level, exception, NoMessage, properties));
    }

    public static void Event(this ILogger log, LogEventLevel level, string evt, params ReadOnlySpan<(string Name, object? Value)> fields) =>
        log.Event(level, evt, null, fields);
}
