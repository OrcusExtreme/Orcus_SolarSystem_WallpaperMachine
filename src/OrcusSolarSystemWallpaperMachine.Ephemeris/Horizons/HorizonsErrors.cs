using System.Net;
using System.Net.Http;
using OrcusSolarSystemWallpaperMachine.Core;

namespace OrcusSolarSystemWallpaperMachine.Ephemeris.Horizons;

public enum HorizonsErrorClass
{
    /// <summary>타임아웃, 5xx 등. 재시도 대상.</summary>
    Transient,

    /// <summary>천체 지정 오류나 스팬 초과. 같은 요청을 반복해도 결과가 같다.</summary>
    Permanent,

    /// <summary>응답이 요청과 다르거나 형식이 깨짐. 수신분을 버린다.</summary>
    Validation,

    /// <summary>TLS·프록시 등 환경 문제. 천체와 무관하게 통신을 멈춘다.</summary>
    Global,

    /// <summary>브레이커나 일일 상한 때문에 요청을 보내지 않음.</summary>
    Skipped,
}

public sealed record HorizonsError(HorizonsErrorClass Class, string Code, string Message) : Error(Code, Message);

public static class HorizonsErrorClassifier
{
    private static readonly (string Text, HorizonsErrorClass Class, string Code)[] TextRules =
    [
        ("No matches found", HorizonsErrorClass.Permanent, "no_match"),
        ("Matching small-bodies", HorizonsErrorClass.Permanent, "ambiguous_target"),
        ("Multiple major-bodies match", HorizonsErrorClass.Permanent, "ambiguous_target"),
        ("No ephemeris for target", HorizonsErrorClass.Permanent, "out_of_span"),
        ("Cannot find central body", HorizonsErrorClass.Permanent, "bad_center"),
        ("temporarily unavailable", HorizonsErrorClass.Transient, "server_busy"),
        ("try again", HorizonsErrorClass.Transient, "server_busy"),
        ("too busy", HorizonsErrorClass.Transient, "server_busy"),
    ];

    /// <summary>천체력 표가 없는 본문을 분류한다.</summary>
    /// <param name="fallback">알려진 문구가 없을 때의 분류.</param>
    public static HorizonsError FromText(string text, HorizonsErrorClass fallback = HorizonsErrorClass.Validation)
    {
        foreach (var rule in TextRules)
        {
            if (text.Contains(rule.Text, StringComparison.OrdinalIgnoreCase))
                return new HorizonsError(rule.Class, rule.Code, Excerpt(text));
        }

        return new HorizonsError(fallback, "unexpected_text", Excerpt(text));
    }

    public static HorizonsError FromHttpStatus(int status, string body)
    {
        (HorizonsErrorClass cls, string code) = status switch
        {
            407 => (HorizonsErrorClass.Global, "proxy_auth_required"),
            408 or 429 or >= 500 => (HorizonsErrorClass.Transient, $"http_{status}"),
            >= 300 and < 400 => (HorizonsErrorClass.Validation, "redirect_refused"),
            _ => (HorizonsErrorClass.Permanent, $"http_{status}"),
        };
        return new HorizonsError(cls, code, Excerpt(body));
    }

    public static HorizonsError FromException(Exception ex) => ex switch
    {
        // 인증서 문제를 재시도나 검증 우회로 넘기지 않는다.
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } =>
            new HorizonsError(HorizonsErrorClass.Global, "tls_error", ex.Message),
        HttpRequestException { HttpRequestError: HttpRequestError.ProxyTunnelError } or
        HttpRequestException { StatusCode: HttpStatusCode.ProxyAuthenticationRequired } =>
            new HorizonsError(HorizonsErrorClass.Global, "proxy_error", ex.Message),
        OperationCanceledException => new HorizonsError(HorizonsErrorClass.Transient, "timeout", "응답 시간 초과"),
        _ => new HorizonsError(HorizonsErrorClass.Transient, "network_error", ex.Message),
    };

    /// <summary>감사 로그용 요약. 제어문자를 없애고 500자로 자른다.</summary>
    internal static string Excerpt(string text)
    {
        string flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w[0] != '*'));
        flat = string.Concat(flat.Where(c => !char.IsControl(c)));
        return flat.Length <= 500 ? flat : flat[..500];
    }
}
