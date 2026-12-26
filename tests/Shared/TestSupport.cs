using SystemBG.CatalogBuilder;
using SystemBG.Ephemeris;
using SystemBG.Ephemeris.Horizons;
using SystemBG.Ephemeris.Kepler;

namespace SystemBG.Tests;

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
            if (File.Exists(Path.Combine(dir.FullName, "SystemBG.sln")))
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

    public List<TimeSpan> Delays { get; } = [];

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
            return _now;
    }

    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public void Advance(TimeSpan by)
    {
        lock (_gate)
            _now += by;
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime != Timeout.InfiniteTimeSpan)
        {
            lock (_gate)
            {
                _now += dueTime;
                Delays.Add(dueTime);
            }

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
