using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Core;

namespace OrcusSolarSystemWallpaperMachine.Data.Catalog;

/// <summary>
/// 브라우저로 열어도 되는 주소의 검사(§9.4.3). 주소는 앱과 함께 배포한 자료에서만 오지만, 사용자 카탈로그가 섞일 수 있으므로
/// 열기 직전에 형식과 도메인을 다시 본다.
/// </summary>
public sealed class LinkAllowlist
{
    public const int MaxLength = 2048;

    private sealed record AllowlistFile(int SchemaVersion, string? Description, IReadOnlyList<string>? Hosts, IReadOnlyDictionary<string, string>? Links);

    private readonly IReadOnlyList<string> _hosts;

    /// <param name="hosts">허용하는 도메인. 하위 도메인도 허용한다.</param>
    /// <param name="links">이름으로 여는 고정 링크.</param>
    public LinkAllowlist(IReadOnlyList<string> hosts, IReadOnlyDictionary<string, string> links)
    {
        (_hosts, Links) = (hosts, links);
        if (links.FirstOrDefault(l => !Check(l.Value).IsOk) is { Key: { } bad })
            throw new InvalidDataException($"허용 목록 밖의 링크입니다: {bad}");
    }

    public IReadOnlyDictionary<string, string> Links { get; }

    /// <exception cref="InvalidDataException">앱과 함께 배포되는 파일이 잘못된 경우.</exception>
    public static LinkAllowlist Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<AllowlistFile>(File.ReadAllBytes(path), CatalogJson.Options) is
                { SchemaVersion: CatalogLoader.SchemaVersion, Hosts: { Count: > 0 } hosts, Links: { } links }
                ? new LinkAllowlist(hosts, links)
                : throw new InvalidDataException("링크 허용 목록의 버전이나 내용이 올바르지 않습니다.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("링크 허용 목록을 해석할 수 없습니다.", ex);
        }
    }

    /// <summary>브라우저에 넘길 주소를 만든다. <c>http</c>는 <c>https</c>로 올린다.</summary>
    public Result<Uri> Check(string? url)
    {
        if (string.IsNullOrEmpty(url) || url.Length > MaxLength)
            return Refuse("length");
        // 공백과 제어 문자는 ShellExecute에서 인수로 갈라질 수 있고, 역슬래시는 주소 해석기마다 호스트를 다르게 읽는다.
        if (url.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '\\' or '"' or '<' or '>'))
            return Refuse("characters");
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return Refuse("scheme");
        if (uri.UserInfo.Length > 0 || url.AsSpan(uri.Scheme.Length + 3).IndexOf('@') is >= 0 and var at && at < AuthorityLength(url, uri.Scheme.Length + 3))
            return Refuse("userinfo");
        if (!uri.IsDefaultPort)
            return Refuse("port");
        if (uri.HostNameType != UriHostNameType.Dns)
            return Refuse("host");
        string host = uri.IdnHost.ToLowerInvariant();
        if (!_hosts.Any(h => host == h || host.EndsWith('.' + h, StringComparison.Ordinal)))
            return Refuse("host");
        return new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri;
    }

    private static int AuthorityLength(string url, int start)
    {
        int end = url.AsSpan(start).IndexOfAny('/', '?', '#');
        return end < 0 ? url.Length - start : end;
    }

    private static Error Refuse(string code) => new($"link_{code}", "열 수 없는 주소입니다.");
}
