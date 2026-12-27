using System.Diagnostics;
using OrcusSolarSystemWallpaperMachine.CatalogBuilder;
using OrcusSolarSystemWallpaperMachine.Ephemeris;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;

namespace OrcusSolarSystemWallpaperMachine.Tests;

/// <summary>저장소의 픽스처와 카탈로그 위치.</summary>
internal static class Repo
{
    public static string Root { get; } = FindRoot();

    public static string PathOf(params string[] parts) => Path.Combine([Root, .. parts]);

    public static HorizonsFixture Fixture(string name) =>
        HorizonsFixture.Load(PathOf("tests", "fixtures", "horizons", name + ".json"));

    public static HorizonsTable<VectorRow> Vectors(string name)
    {
        HorizonsFixture fixture = Fixture(name);
        return HorizonsVectorParser.Parse(fixture.Body, fixture.ToRequest()).Value;
    }

    public static HorizonsTable<OrbitalElements> Elements(string name)
    {
        HorizonsFixture fixture = Fixture(name);
        return HorizonsElementsParser.Parse(fixture.Body, fixture.ToRequest()).Value;
    }

    public static SampleSegment GridSegment(string bodyId, string center)
    {
        HorizonsFixture fixture = Fixture("grid_" + bodyId);
        return HorizonsVectorParser.Parse(fixture.Body, fixture.ToRequest()).Value.ToSegment(bodyId, center, fixture.Grid!.Value);
    }

    private static string FindRoot()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OrcusSolarSystemWallpaperMachine.sln")))
                return dir.FullName;
        }

        throw new DirectoryNotFoundException("저장소 루트를 찾을 수 없습니다.");
    }
}

internal static class Geometry
{
    public static double Distance(StateVector a, StateVector b) => (a - b).Radius;

    /// <summary>두 위치 벡터 사이의 각 [도].</summary>
    public static double AngleDeg(StateVector a, StateVector b)
    {
        double cx = a.Y * b.Z - a.Z * b.Y, cy = a.Z * b.X - a.X * b.Z, cz = a.X * b.Y - a.Y * b.X;
        return Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), a.X * b.X + a.Y * b.Y + a.Z * b.Z) / AstroConstants.DegToRad;
    }

    /// <summary>황경 차 [도], 0~180.</summary>
    public static double LongitudeErrorDeg(StateVector a, StateVector b) =>
        Math.Abs(Math.IEEERemainder(Math.Atan2(a.Y, a.X) - Math.Atan2(b.Y, b.X), 2 * Math.PI)) / AstroConstants.DegToRad;
}

/// <summary>대기를 즉시 끝내고 그만큼 시각을 앞당기는 시계. 재시도·레이트 제한을 실제로 기다리지 않고 검증한다.</summary>
internal sealed class InstantTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly Lock _gate = new();
    private DateTimeOffset _now = start;
    private long _elapsed;

    public List<TimeSpan> Delays { get; } = [];

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
            return _now;
    }

    public override long GetTimestamp()
    {
        lock (_gate)
            return _elapsed;
    }

    public void Advance(TimeSpan by)
    {
        lock (_gate)
        {
            _now += by;
            _elapsed += by.Ticks;
        }
    }

    /// <summary>시스템 시각만 바꾼다. 실제로 흐른 시간은 그대로다.</summary>
    public void ShiftWallClock(TimeSpan by)
    {
        lock (_gate)
            _now += by;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime != Timeout.InfiniteTimeSpan)
        {
            Advance(dueTime);
            lock (_gate)
                Delays.Add(dueTime);

            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }

        return new NoopTimer();
    }

    private sealed class NoopTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>
/// 벽시계와 단조 시계를 따로 움직이는 시계. 타이머는 단조 시계로 울린다.
/// 단조 시계는 0에서 시작하므로 0을 "아직 없음"으로 쓰는 코드가 있으면 드러난다.
/// </summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly Lock _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = start;
    private long _elapsed;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <summary>가장 먼저 울릴 타이머까지 남은 시간. 타이머가 없으면 null.</summary>
    public TimeSpan? NextTimer
    {
        get
        {
            lock (_gate)
                return _timers.Count == 0 ? null : TimeSpan.FromTicks(_timers.Min(t => t.DueAt) - _elapsed);
        }
    }

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
            return _now;
    }

    public override long GetTimestamp()
    {
        lock (_gate)
            return _elapsed;
    }

    /// <summary>시스템 시각만 바꾼다. 실제로 흐른 시간은 그대로다.</summary>
    public void ShiftWallClock(TimeSpan by)
    {
        lock (_gate)
            _now += by;
    }

    public void Advance(TimeSpan by)
    {
        ManualTimer[] due;
        lock (_gate)
        {
            _now += by;
            _elapsed += by.Ticks;
            due = [.. _timers.Where(t => t.DueAt <= _elapsed)];
            _timers.RemoveAll(due.Contains);
        }

        foreach (ManualTimer timer in due)
            timer.Fire();
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, () => callback(state));
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class ManualTimer(ManualTimeProvider owner, Action fire) : ITimer
    {
        public long DueAt { get; private set; }

        public void Fire() => fire();

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._gate)
            {
                owner._timers.Remove(this);
                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    DueAt = owner._elapsed + dueTime.Ticks;
                    owner._timers.Add(this);
                }
            }

            return true;
        }

        public void Dispose() => Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class FakeNetwork : INetworkStatus
{
    public bool IsOnline { get; set; } = true;

    public bool? IsMetered { get; set; } = false;
}

internal static class Eventually
{
    /// <summary>다른 스레드에서 이어지는 작업이 조건을 만족할 때까지 기다린다.</summary>
    public static async Task Until(Func<bool> condition, string what)
    {
        long start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(5))
        {
            if (condition())
                return;
            await Task.Delay(5);
        }

        throw new TimeoutException(what);
    }
}

internal sealed class StubHandler(Func<HttpRequestMessage, int, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public StubHandler(Func<int, HttpResponseMessage> respond)
        : this((_, n) => Task.FromResult(respond(n)))
    {
    }

    public List<Uri> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request.RequestUri!);
        return respond(request, Requests.Count).WaitAsync(cancellationToken);
    }
}
