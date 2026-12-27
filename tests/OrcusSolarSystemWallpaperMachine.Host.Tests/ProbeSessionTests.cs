using DesktopProbe;

namespace OrcusSolarSystemWallpaperMachine.Host.Tests;

public class ProbeSessionTests
{
    /// <summary>예전에는 await 뒤가 다른 스레드에서 돌아 WebView2 화면이 오류 표시도 없이 나오지 않았다.</summary>
    [Fact]
    public void Work_awaited_during_start_resumes_on_the_message_loop_thread()
    {
        int loop = 0, resumed = 0;
        bool restored = false;
        var thread = new Thread(() =>
        {
            loop = Environment.CurrentManagedThreadId;
            using var session = new ProbeSession(10);
            async Task Start()
            {
                await Task.Run(() => { });
                resumed = Environment.CurrentManagedThreadId;
                session.RequestStop("확인 끝");
            }

            session.Run(() => _ = Start(), null, () => restored = true);
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(20)));
        Assert.Equal(loop, resumed);
        Assert.True(restored);
    }
}
