using System.Globalization;
using OrcusSolarSystemWallpaperMachine.Core.Threading;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Core.Tests;

public sealed class DebouncerTests : IDisposable
{
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero));
    private readonly Debouncer _debouncer;
    private int _runs;

    public DebouncerTests() => _debouncer = new Debouncer(TimeSpan.FromMilliseconds(500), () => _runs++, _time, TimeSpan.FromSeconds(2));

    public void Dispose() => _debouncer.Dispose();

    private void Wait(int ms) => _time.Advance(TimeSpan.FromMilliseconds(ms));

    [Fact]
    public void A_burst_runs_once_after_it_goes_quiet()
    {
        for (int i = 0; i < 3; i++)
        {
            _debouncer.Signal();
            Wait(400);
        }

        Assert.Equal((0, true), (_runs, _debouncer.IsPending));
        Wait(100);
        Assert.Equal((1, false), (_runs, _debouncer.IsPending));
        Wait(5000);
        Assert.Equal(1, _runs);
    }

    [Fact]
    public void Signals_that_never_stop_still_run()
    {
        for (int i = 0; i < 21; i++)
        {
            _debouncer.Signal();
            Wait(100);
        }

        Assert.Equal(1, _runs);
    }

    [Fact]
    public void Flush_runs_only_what_is_waiting()
    {
        _debouncer.Flush();
        Assert.Equal(0, _runs);

        _debouncer.Signal();
        _debouncer.Flush();
        Assert.Equal(1, _runs);
        Wait(1000);
        Assert.Equal(1, _runs);
    }

    [Fact]
    public void Cancelled_and_disposed_signals_are_dropped()
    {
        _debouncer.Signal();
        _debouncer.Cancel();
        Wait(1000);
        _debouncer.Signal();
        _debouncer.Dispose();
        _debouncer.Signal();
        _debouncer.Flush();
        Wait(1000);

        Assert.Equal(0, _runs);
    }
}

public class UiLocaleTests
{
    [Theory]
    [InlineData("auto", "ko-KR", "ko")]
    [InlineData("auto", "en-GB", "en")]
    [InlineData("auto", "ja-JP", "en")]
    [InlineData("en", "ko-KR", "en")]
    [InlineData("ko", "en-US", "ko")]
    public void The_setting_wins_and_auto_follows_windows(string setting, string system, string expected) =>
        Assert.Equal(expected, UiLocale.Resolve(setting, CultureInfo.GetCultureInfo(system)));
}
