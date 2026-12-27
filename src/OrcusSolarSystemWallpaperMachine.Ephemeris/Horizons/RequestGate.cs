namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

public sealed record RequestLimits
{
    public TimeSpan MinInterval { get; init; } = TimeSpan.FromSeconds(1.5);
    public TimeSpan MaxJitter { get; init; } = TimeSpan.FromSeconds(0.5);
    public int PerMinute { get; init; } = 20;
    public int PerDay { get; init; } = 200;
}

/// <summary>
/// 네트워크 예의(NFR-11): 동시 1건, 최소 간격, 분·일 상한. 간격은 단조 시계로 재므로 시스템 시계를 바꿔도 막히거나 몰리지 않는다.
/// </summary>
public sealed class RequestGate(IFetchAuditLog audit, TimeProvider time, RequestLimits limits) : IDisposable
{
    private readonly SemaphoreSlim _single = new(1, 1);
    private readonly Queue<long> _lastMinute = new();
    private long? _last;

    /// <returns>요청이 끝날 때 해제할 임대. 일일 상한에 도달했으면 null.</returns>
    public async Task<IDisposable?> AcquireAsync(CancellationToken ct)
    {
        await _single.WaitAsync(ct);
        bool granted = false;
        try
        {
            DateTimeOffset now = time.GetUtcNow();
            if (audit.CountSentBetween(now - TimeSpan.FromDays(1), now) >= limits.PerDay)
                return null;

            TimeSpan wait = NextDelay();
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, ct);
            long sent = time.GetTimestamp();
            _last = sent;
            _lastMinute.Enqueue(sent);
            granted = true;
            return new Lease(_single);
        }
        finally
        {
            if (!granted)
                _single.Release();
        }
    }

    public void Dispose() => _single.Dispose();

    private TimeSpan NextDelay()
    {
        while (_lastMinute.TryPeek(out long oldest) && time.GetElapsedTime(oldest) >= TimeSpan.FromMinutes(1))
            _lastMinute.Dequeue();

        TimeSpan wait = TimeSpan.Zero;
        if (_last is { } last)
            wait = limits.MinInterval + limits.MaxJitter * Random.Shared.NextDouble() - time.GetElapsedTime(last);
        if (_lastMinute.Count >= limits.PerMinute)
        {
            TimeSpan untilSlot = TimeSpan.FromMinutes(1) - time.GetElapsedTime(_lastMinute.Peek());
            if (untilSlot > wait)
                wait = untilSlot;
        }

        return wait;
    }

    private sealed class Lease(SemaphoreSlim semaphore) : IDisposable
    {
        private SemaphoreSlim? _semaphore = semaphore;

        public void Dispose() => Interlocked.Exchange(ref _semaphore, null)?.Release();
    }
}
