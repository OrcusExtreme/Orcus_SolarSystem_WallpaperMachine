using Serilog;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.Core.Logging;

/// <summary>
/// 처리하지 못한 예외를 기록한다. 프로그램을 살려 두지는 않는다. 바로 끝나야 레이어 창이 사라지고 감시 프로그램이 다시 시작한다.
/// 메모리 덤프는 만들지 않는다. 메모리에는 거르지 않은 경로와 이름이 그대로 있기 때문이다.
/// </summary>
public static class CrashLog
{
    /// <returns>해제하면 더 기록하지 않는다.</returns>
    public static IDisposable Attach(ILogger log) => new Subscription(log);

    private sealed class Subscription : IDisposable
    {
        private readonly ILogger _log;

        public Subscription(ILogger log)
        {
            _log = log;
            AppDomain.CurrentDomain.UnhandledException += OnCrash;
            TaskScheduler.UnobservedTaskException += OnForgotten;
        }

        public void Dispose()
        {
            AppDomain.CurrentDomain.UnhandledException -= OnCrash;
            TaskScheduler.UnobservedTaskException -= OnForgotten;
        }

        private void OnCrash(object sender, UnhandledExceptionEventArgs e) => _log.Event(LogEventLevel.Fatal, "app.crash", e.ExceptionObject as Exception);

        /// <summary>기다리지 않은 작업의 실패. 프로그램은 계속 돌지만 아무도 모르게 지나가면 원인을 찾을 수 없다.</summary>
        private void OnForgotten(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            _log.Event(LogEventLevel.Error, "task.unobserved", e.Exception);
            e.SetObserved();
        }
    }
}
