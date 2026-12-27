using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Ephemeris.Kepler;
using Polly;
using Polly.Retry;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

public sealed record HorizonsClientOptions
{
    public TimeSpan TotalTimeout { get; init; } = TimeSpan.FromSeconds(30);
    public int MaxRetries { get; init; } = 3;
    public TimeSpan RetryBaseDelay { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan RetryMaxDelay { get; init; } = TimeSpan.FromHours(6);
    public RequestLimits Limits { get; init; } = new();
}

/// <param name="RunId">감사 로그 run_id.</param>
/// <param name="RawBody">응답 원문. 픽스처 캡처 도구만 사용하며 UI로 보내지 않는다.</param>
public sealed record Fetched<T>(T Table, long RunId, string RawBody);

/// <summary>
/// Horizons API 호출. 재시도(일시 오류만) → 브레이커 → 레이트 제한 → HTTP → 파싱·검증 → 감사 기록 순서로 처리한다.
/// </summary>
public sealed class HorizonsClient : IDisposable
{
    private const string AllowedHost = "ssd.jpl.nasa.gov";

    private readonly HttpClient _http;
    private readonly IFetchAuditLog _audit;
    private readonly HorizonsClientOptions _options;
    private readonly TimeProvider _time;
    private readonly RequestGate _gate;
    private readonly ResiliencePipeline<Attempt> _retry;

    public HorizonsClient(HttpClient http, IFetchAuditLog audit, HorizonsClientOptions? options = null, TimeProvider? time = null)
    {
        _http = http;
        _audit = audit;
        _options = options ?? new HorizonsClientOptions();
        _time = time ?? TimeProvider.System;
        _gate = new RequestGate(audit, _time, _options.Limits);
        Breaker = new FetchCircuitBreaker(_time);
        _retry = new ResiliencePipelineBuilder<Attempt> { TimeProvider = _time }
            .AddRetry(new RetryStrategyOptions<Attempt>
            {
                MaxRetryAttempts = _options.MaxRetries,
                ShouldHandle = args => ValueTask.FromResult(args.Outcome.Result?.Error?.Class == HorizonsErrorClass.Transient),
                DelayGenerator = args => ValueTask.FromResult<TimeSpan?>(RetryDelay(args.AttemptNumber)),
            })
            .Build();
    }

    public FetchCircuitBreaker Breaker { get; }

    /// <summary>운영 설정의 HttpClient. OS 기본 인증서 검증을 그대로 쓰고 리다이렉트는 따라가지 않는다.</summary>
    public static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.GZip,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            SslOptions = { EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 },
        };
        var http = new HttpClient(handler)
        {
            // 전체 시간 제한은 요청마다 HorizonsClientOptions.TotalTimeout으로 건다.
            Timeout = Timeout.InfiniteTimeSpan,
            DefaultRequestVersion = HttpVersion.Version20,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
        string version = typeof(HorizonsClient).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"OrcusSolarSystemWallpaperMachine/{version} (Windows; desktop-wallpaper)");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return http;
    }

    public Task<Result<Fetched<HorizonsTable<VectorRow>>>> FetchVectorsAsync(
        string bodyId, HorizonsRequest request, CancellationToken ct = default) =>
        FetchAsync(bodyId, request, HorizonsVectorParser.Parse, ct);

    public Task<Result<Fetched<HorizonsTable<OrbitalElements>>>> FetchElementsAsync(
        string bodyId, HorizonsRequest request, CancellationToken ct = default) =>
        FetchAsync(bodyId, request, HorizonsElementsParser.Parse, ct);

    public void Dispose()
    {
        _gate.Dispose();
        _http.Dispose();
    }

    private async Task<Result<Fetched<HorizonsTable<TRow>>>> FetchAsync<TRow>(
        string bodyId,
        HorizonsRequest request,
        Func<string, HorizonsRequest, Result<HorizonsTable<TRow>>> parse,
        CancellationToken ct)
    {
        if (request.Uri.Scheme != Uri.UriSchemeHttps || request.Uri.Host != AllowedHost)
            throw new ArgumentException("허용되지 않은 호스트입니다.", nameof(request));

        HorizonsTable<TRow>? table = null;
        ParsedInfo ParseBody(string body)
        {
            Result<HorizonsTable<TRow>> parsed = parse(body, request);
            if (!parsed.IsOk)
                return new ParsedInfo((HorizonsError)parsed.Error);
            table = parsed.Value;
            return new ParsedInfo(null, table.ApiVersion, table.Rows.Count, table.PayloadSha256);
        }

        int attemptNumber = 0;
        Attempt last = await _retry.ExecuteAsync(
            async token => await SendOnceAsync(bodyId, request, ++attemptNumber, ParseBody, token), ct);
        return last.Error is { } error
            ? error
            : new Fetched<HorizonsTable<TRow>>(table!, last.RunId, last.Body!);
    }

    private async Task<Attempt> SendOnceAsync(
        string bodyId, HorizonsRequest request, int number, Func<string, ParsedInfo> parse, CancellationToken ct)
    {
        DateTimeOffset started = _time.GetUtcNow();
        string parameters = JsonSerializer.Serialize(request.Parameters.ToDictionary(p => p.Key, p => p.Value));

        Attempt Skip(string outcome, string code, string message)
        {
            long id = _audit.Append(new FetchAuditEntry(started, _time.GetUtcNow(), bodyId, request.Endpoint, parameters, number, outcome, ErrorCode: code));
            return new Attempt(null, new HorizonsError(HorizonsErrorClass.Skipped, code, message), id);
        }

        if (!Breaker.TryEnter())
            return Skip("skipped_breaker", "breaker_open", "연속 실패로 요청을 잠시 멈췄습니다.");

        bool reported = false;
        try
        {
            using IDisposable? lease = await _gate.AcquireAsync(ct);
            if (lease is null)
                return Skip("skipped_policy", "daily_limit", "일일 요청 상한에 도달했습니다.");

            started = _time.GetUtcNow();
            (string? body, long bytes, int? status, HorizonsError? error) = await SendHttpAsync(request.Uri, ct);
            ParsedInfo info = error is null ? parse(body!) : new ParsedInfo(error);
            error = info.Error;

            // 서버가 정상 응답했다면(지정 오류 포함) 통신은 건강한 것으로 본다.
            reported = true;
            if (error?.Class is HorizonsErrorClass.Transient or HorizonsErrorClass.Global)
                Breaker.OnFailure(error.Class == HorizonsErrorClass.Global);
            else
                Breaker.OnSuccess();

            long runId = _audit.Append(new FetchAuditEntry(
                started, _time.GetUtcNow(), bodyId, request.Endpoint, parameters, number, Outcome(error),
                status, error?.Code, error?.Message, info.ApiVersion, info.Rows, bytes, info.Sha256));
            return new Attempt(body, error, runId);
        }
        finally
        {
            if (!reported)
                Breaker.Abandon();
        }
    }

    private async Task<(string? Body, long Bytes, int? Status, HorizonsError? Error)> SendHttpAsync(Uri uri, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_options.TotalTimeout);
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            int status = (int)response.StatusCode;
            await using Stream stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > HorizonsResponse.MaxBytes)
                    return (null, buffer.Length, status, new HorizonsError(
                        HorizonsErrorClass.Validation, "response_too_large", "응답이 4MB를 넘습니다."));
            }

            string body = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            return response.StatusCode == HttpStatusCode.OK
                ? (body, buffer.Length, status, null)
                : (body, buffer.Length, status, HorizonsErrorClassifier.FromHttpStatus(status, body));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException ||
                                   (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return (null, 0, null, HorizonsErrorClassifier.FromException(ex));
        }
    }

    private TimeSpan RetryDelay(int retry)
    {
        double seconds = Math.Min(
            _options.RetryMaxDelay.TotalSeconds,
            _options.RetryBaseDelay.TotalSeconds * Math.Pow(2, retry));
        return TimeSpan.FromSeconds(seconds * (0.8 + 0.4 * Random.Shared.NextDouble()));
    }

    private static string Outcome(HorizonsError? error) => error?.Class switch
    {
        null => "ok",
        HorizonsErrorClass.Permanent => "permanent_error",
        HorizonsErrorClass.Validation => "validation_error",
        _ => "transient_error",
    };

    private sealed record Attempt(string? Body, HorizonsError? Error, long RunId);

    private readonly record struct ParsedInfo(HorizonsError? Error, string? ApiVersion = null, int? Rows = null, string? Sha256 = null);
}
