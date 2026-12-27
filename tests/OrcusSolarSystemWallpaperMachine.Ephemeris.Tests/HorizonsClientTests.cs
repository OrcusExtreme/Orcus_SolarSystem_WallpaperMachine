using System.Net;
using OrcusSolarSystemWallpaperMachine.CatalogBuilder;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Tests;

/// <summary>T-EPH-007(네트워크): 재시도, 브레이커, 레이트 제한, 일일 상한.</summary>
public sealed class HorizonsClientTests
{
    private static readonly HorizonsFixture Orcus = Repo.Fixture("grid_orcus");

    private readonly InstantTimeProvider _time = new(new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero));
    private readonly InMemoryFetchAuditLog _audit = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static HttpResponseMessage Ok() => new(HttpStatusCode.OK) { Content = new StringContent(Orcus.Body) };

    private static HttpResponseMessage Status(int code) => new((HttpStatusCode)code) { Content = new StringContent("busy") };

    private HorizonsClient Client(HttpMessageHandler handler, HorizonsClientOptions? options = null) =>
        new(new HttpClient(handler), _audit, options, _time);

    private static Task<Result<Fetched<HorizonsTable<VectorRow>>>> Fetch(HorizonsClient client) =>
        client.FetchVectorsAsync("orcus", Orcus.ToRequest(), Ct);

    [Fact]
    public async Task Transient_errors_are_retried_with_backoff()
    {
        using var handler = new StubHandler(n => n < 3 ? Status(503) : Ok());
        using HorizonsClient client = Client(handler);

        var result = await Fetch(client);

        Assert.True(result.IsOk);
        Assert.Equal(3, result.Value.RunId);
        Assert.Equal(["transient_error", "transient_error", "ok"], _audit.Entries.Select(e => e.Outcome));
        Assert.Equal([1, 2, 3], _audit.Entries.Select(e => e.Attempt));
        Assert.InRange(_time.Delays.First(d => d > TimeSpan.FromSeconds(3)).TotalSeconds, 24, 36);
        Assert.InRange(_time.Delays.Last(d => d > TimeSpan.FromSeconds(3)).TotalSeconds, 48, 72);
        Assert.Equal(Orcus.Grid!.Value.Count, _audit.Entries[^1].RowsParsed);
        Assert.Equal(64, _audit.Entries[^1].PayloadSha256!.Length);
    }

    [Fact]
    public async Task Permanent_and_validation_errors_are_not_retried()
    {
        using var handler = new StubHandler(n => n == 1
            ? Status(400)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Orcus.Body.Replace("AU-D", "KM-S", StringComparison.Ordinal)) });
        using HorizonsClient client = Client(handler);

        Assert.Equal(HorizonsErrorClass.Permanent, ((HorizonsError)(await Fetch(client)).Error!).Class);
        Assert.Equal(HorizonsErrorClass.Validation, ((HorizonsError)(await Fetch(client)).Error!).Class);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(BreakerState.Closed, client.Breaker.State);
    }

    [Fact]
    public async Task Breaker_opens_after_five_consecutive_failures_and_recovers_through_a_probe()
    {
        bool healthy = false;
        using var handler = new StubHandler(_ => healthy ? Ok() : Status(503));
        using HorizonsClient client = Client(handler);

        await Fetch(client); // 4회 실패
        Assert.Equal(BreakerState.Closed, client.Breaker.State);
        var second = await Fetch(client); // 5회째에 열림
        Assert.Equal("breaker_open", second.Error!.Code);
        Assert.Equal(BreakerState.Open, client.Breaker.State);
        Assert.Equal(5, handler.Requests.Count);

        await Fetch(client);
        Assert.Equal(5, handler.Requests.Count); // 열린 동안 네트워크를 쓰지 않는다
        Assert.Equal("skipped_breaker", _audit.Entries[^1].Outcome);

        healthy = true;
        _time.Advance(TimeSpan.FromMinutes(16));
        Assert.True((await Fetch(client)).IsOk);
        Assert.Equal(BreakerState.Closed, client.Breaker.State);
    }

    [Fact]
    public void Breaker_doubles_its_duration_up_to_six_hours_and_admits_one_probe()
    {
        var breaker = new FetchCircuitBreaker(_time);
        for (int i = 0; i < 5; i++)
        {
            Assert.True(breaker.TryEnter());
            breaker.OnFailure();
        }

        foreach (double minutes in new double[] { 15, 30, 60, 120, 240, 360, 360 })
        {
            _time.Advance(TimeSpan.FromMinutes(minutes - 0.1));
            Assert.False(breaker.TryEnter());
            _time.Advance(TimeSpan.FromMinutes(0.2));
            Assert.True(breaker.TryEnter());
            Assert.False(breaker.TryEnter());
            breaker.OnFailure();
        }
    }

    [Fact]
    public void Breaker_opens_when_most_recent_requests_failed()
    {
        var breaker = new FetchCircuitBreaker(_time);
        foreach (bool ok in new[] { false, false, true, false, false, true, false, false, true })
        {
            Assert.True(breaker.TryEnter());
            if (ok)
                breaker.OnSuccess();
            else
                breaker.OnFailure();
        }

        Assert.Equal(BreakerState.Closed, breaker.State); // 9건 중 6건 실패, 표본 부족
        breaker.OnFailure();
        Assert.Equal(BreakerState.Open, breaker.State);
    }

    [Fact]
    public async Task Tls_errors_stop_all_requests_without_retry()
    {
        using var handler = new StubHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException(HttpRequestError.SecureConnectionError, "bad certificate")));
        using HorizonsClient client = Client(handler);

        Assert.Equal("tls_error", (await Fetch(client)).Error!.Code);

        Assert.Single(handler.Requests);
        Assert.Equal(BreakerState.Open, client.Breaker.State);
        _time.Advance(TimeSpan.FromHours(5.9));
        Assert.False(client.Breaker.TryEnter());
    }

    [Fact]
    public async Task Requests_are_spaced_and_limited_per_minute()
    {
        var sent = new List<DateTimeOffset>();
        using var handler = new StubHandler(_ =>
        {
            sent.Add(_time.GetUtcNow());
            return Ok();
        });
        using HorizonsClient client = Client(handler);

        await Task.WhenAll(Enumerable.Range(0, 45).Select(_ => Fetch(client)));

        Assert.All(sent.Zip(sent.Skip(1)), p => Assert.InRange((p.Second - p.First).TotalSeconds, 1.5, 61));
        for (int i = 20; i < sent.Count; i++)
            Assert.True(sent[i] - sent[i - 20] >= TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Daily_limit_blocks_further_requests()
    {
        using var handler = new StubHandler(_ => Ok());
        using HorizonsClient client = Client(handler, new HorizonsClientOptions { Limits = new RequestLimits { PerDay = 3 } });

        for (int i = 0; i < 3; i++)
            Assert.True((await Fetch(client)).IsOk);
        Assert.Equal("daily_limit", (await Fetch(client)).Error!.Code);
        Assert.Equal(3, handler.Requests.Count);

        _time.Advance(TimeSpan.FromDays(1));
        Assert.True((await Fetch(client)).IsOk);
    }

    [Fact]
    public async Task Slow_responses_time_out()
    {
        using var handler = new StubHandler((_, _) => new TaskCompletionSource<HttpResponseMessage>().Task);
        using HorizonsClient client = Client(handler, new HorizonsClientOptions { TotalTimeout = TimeSpan.FromMilliseconds(30), MaxRetries = 1 });

        Assert.Equal("timeout", (await Fetch(client)).Error!.Code);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Oversized_body_is_cut_off()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[5 * 1024 * 1024]) });
        using HorizonsClient client = Client(handler);

        Assert.Equal("response_too_large", (await Fetch(client)).Error!.Code);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_reported_as_a_failure()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        using var handler = new StubHandler((_, _) =>
        {
            cancel.Cancel();
            return new TaskCompletionSource<HttpResponseMessage>().Task;
        });
        using HorizonsClient client = Client(handler);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.FetchVectorsAsync("orcus", Orcus.ToRequest(), cancel.Token));

        Assert.Empty(_audit.Entries);
        Assert.Equal(BreakerState.Closed, client.Breaker.State);
    }

    [Fact]
    public void Production_client_does_not_identify_the_user()
    {
        using HttpClient http = HorizonsClient.CreateHttpClient();

        string agent = http.DefaultRequestHeaders.UserAgent.ToString();
        Assert.StartsWith("OrcusSolarSystemWallpaperMachine/", agent, StringComparison.Ordinal);
        Assert.DoesNotContain("@", agent, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.UserName, agent, StringComparison.OrdinalIgnoreCase);
    }
}
