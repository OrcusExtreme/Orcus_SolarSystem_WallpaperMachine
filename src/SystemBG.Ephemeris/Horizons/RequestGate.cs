namespace SystemBG.Ephemeris.Horizons;

public sealed record RequestLimits
{
    public TimeSpan MinInterval { get; init; } = TimeSpan.FromSeconds(1.5);
    public TimeSpan MaxJitter { get; init; } = TimeSpan.FromSeconds(0.5);
    public int PerMinute { get; init; } = 20;
    public int PerDay { get; init; } = 200;
}

/// <summary>네트워크 예의(NFR-11): 동시 1건, 최소 간격, 분·일 상한.</summary>
public sealed class RequestGate(IFetchAuditLog audit, TimeProvider time, RequestLimits limits) : IDisposable
{
    private readonly SemaphoreSlim _single = new(1, 1);
    private readonly Queue<DateTimeOffset> _lastMinute = new();
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    /// <returns>요청이 끝날 때 해제할 임대. 일일 상한에 도달했으면 null.</returns>
    public async Task<IDisposable?> AcquireAsync(CancellationToken ct)
    {
        await _single.WaitAsync(ct);
        bool granted = false;
        try
        {
            if (audit.CountSentSince(time.GetUtcNow() - TimeSpan.FromDays(1)) >= limits.PerDay)
                return null;

            TimeSpan wait = NextDelay(time.GetUtcNow());
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, ct);
            _last = time.GetUtcNow();
            _lastMinute.Enqueue(_last);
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

    private TimeSpan NextDelay(DateTimeOffset now)
    {
        while (_lastMinute.TryPeek(out DateTimeOffset oldest) && now - oldest >= TimeSpan.FromMinutes(1))
            _lastMinute.Dequeue();

        TimeSpan wait = TimeSpan.Zero;
        if (_last != DateTimeOffset.MinValue)
            wait = _last + limits.MinInterval + limits.MaxJitter * Random.Shared.NextDouble() - now;
        if (_lastMinute.Count >= limits.PerMinute)
        {
            TimeSpan untilSlot = _lastMinute.Peek() + TimeSpan.FromMinutes(1) - now;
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
