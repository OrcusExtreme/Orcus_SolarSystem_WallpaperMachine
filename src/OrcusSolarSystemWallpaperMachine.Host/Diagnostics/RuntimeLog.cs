using OrcusSolarSystemWallpaperMachine.Core.Events;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using OrcusSolarSystemWallpaperMachine.Data;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Settings;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Time;
using Serilog;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.Host.Diagnostics;

/// <summary>조회 감사 기록을 로그 파일에도 남긴다. 감사 표는 보존 기간이 지나면 지워지고 파일은 결함 보고에 첨부된다.</summary>
internal sealed class LoggedFetchAudit(IFetchAuditLog inner, ILogger log) : IFetchAuditLog
{
    public long Append(FetchAuditEntry entry)
    {
        log.Event(
            LogEventLevel.Information, "eph.fetch",
            ("bodyId", entry.BodyId), ("outcome", entry.Outcome), ("http", entry.HttpStatus), ("rows", entry.RowsParsed),
            ("ms", (long)(entry.FinishedUtc - entry.StartedUtc).TotalMilliseconds), ("attempt", entry.Attempt));
        if (entry.Outcome == "validation_error")
            log.Event(LogEventLevel.Warning, "eph.validation.fail", ("bodyId", entry.BodyId), ("check", entry.ErrorCode));
        return inner.Append(entry);
    }

    public int CountSentBetween(DateTimeOffset fromUtc, DateTimeOffset toUtc) => inner.CountSentBetween(fromUtc, toUtc);
}

/// <summary>이벤트 버스와 조립 결과를 이벤트 사전(§11.4.1)의 로그로 옮긴다.</summary>
internal static class RuntimeLog
{
    public static void Subscribe(ILogger log, IEventBus bus, FetchCircuitBreaker breaker)
    {
        breaker.Changed += (from, to, duration) => log.Event(
            LogEventLevel.Warning, "eph.breaker", ("from", from.ToString()), ("to", to.ToString()), ("openMinutes", duration.TotalMinutes));
        bus.Subscribe<ClockDiscontinuity>(e => log.Event(
            LogEventLevel.Information, "time.discontinuity", ("deltaSec", e.Delta.TotalSeconds), ("source", e.Source.ToString())));
        bus.Subscribe<RefreshRoundFailed>(e => log.Event(LogEventLevel.Error, "eph.refresh.fail", e.Exception));
    }

    public static void Startup(ILogger log, SystemDatabase db, IEnumerable<CatalogImportResult> core, IEnumerable<CatalogImportResult> user, SettingsService settings)
    {
        if (db.AppRecovered)
            log.Event(LogEventLevel.Warning, "db.recovery", ("db", "app"));
        if (db.CacheRecovered)
            log.Event(LogEventLevel.Warning, "db.recovery", ("db", "cache"), ("action", "recreated"));
        Imports("core", core);
        Imports("user", user);
        if (settings.Corrected.Count > 0)
            log.Event(LogEventLevel.Warning, "settings.corrected", ("keys", settings.Corrected));

        void Imports(string source, IEnumerable<CatalogImportResult> results)
        {
            foreach (CatalogImportResult r in results.Where(r => r.Status != CatalogImportStatus.Unchanged))
            {
                bool accepted = r.Status == CatalogImportStatus.Imported;
                log.Event(
                    accepted ? LogEventLevel.Information : LogEventLevel.Warning, "catalog.import",
                    ("source", source), ("file", r.File), ("accepted", accepted), ("reasons", r.Errors));
            }
        }
    }
}
