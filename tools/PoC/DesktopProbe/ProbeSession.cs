using System.Runtime.InteropServices;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

namespace DesktopProbe;

/// <summary>
/// 메시지 루프와 종료 처리. ESC, Ctrl+C, 콘솔 창 닫기, 로그오프, 시간 만료가 모두 같은 복원 경로를 지난다.
/// </summary>
internal sealed class ProbeSession : IDisposable
{
    /// <summary>콘솔 창을 닫으면 Windows가 약 5초 뒤 프로세스를 끝내므로 그 전에 복원을 마친다.</summary>
    private static readonly TimeSpan RestoreBudget = TimeSpan.FromSeconds(4);

    private readonly ManualResetEventSlim _stop = new(), _restored = new();
    private readonly List<PosixSignalRegistration> _signals = [];
    private readonly DateTime _deadline;
    private string _reason = "";

    public ProbeSession(int seconds)
    {
        _deadline = DateTime.UtcNow.AddSeconds(seconds);
        foreach (PosixSignal signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGHUP, PosixSignal.SIGTERM })
            _signals.Add(PosixSignalRegistration.Create(signal, context =>
            {
                context.Cancel = true;
                RequestStop(signal.ToString());
                _restored.Wait(RestoreBudget);
            }));
        Console.WriteLine($"ESC 또는 Ctrl+C로 끝냅니다. {seconds}초 뒤 자동으로 끝납니다.");
    }

    public void RequestStop(string reason)
    {
        if (_stop.IsSet)
            return;
        _reason = reason;
        _stop.Set();
    }

    /// <summary>종료 요청이 올 때까지 메시지를 처리하고, 어떤 경우에도 <paramref name="restore"/>를 한 번 실행한다.</summary>
    public void Run(Action start, Action? tick, Action restore)
    {
        // 메시지 루프 안의 예외도 대화 상자 없이 finally까지 올린다.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        // Application.Run 전에 시작한 await도 이 스레드로 돌아와야 한다. WebView2 개체는 만든 스레드에서만 쓸 수 있다.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        try
        {
            using var timer = new Timer { Interval = 50 };
            timer.Tick += (_, _) =>
            {
                while (!Console.IsInputRedirected && Console.KeyAvailable)
                    if (Console.ReadKey(intercept: true).Key == ConsoleKey.Escape)
                        RequestStop("ESC");
                if (DateTime.UtcNow >= _deadline)
                    RequestStop("시간 만료");
                if (_stop.IsSet)
                    Application.ExitThread();
                else
                    tick?.Invoke();
            };
            start();
            timer.Start();
            if (!_stop.IsSet)
                Application.Run();
            Console.WriteLine($"종료: {_reason}");
        }
        finally
        {
            try
            {
                restore();
            }
            finally
            {
                _restored.Set();
            }
        }
    }

    public void Dispose()
    {
        foreach (PosixSignalRegistration signal in _signals)
            signal.Dispose();
    }
}
