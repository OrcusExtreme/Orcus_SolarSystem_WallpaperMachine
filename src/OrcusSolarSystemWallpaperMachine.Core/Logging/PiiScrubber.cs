using System.Net;
using System.Text.RegularExpressions;

namespace OrcusSolarSystemWallpaperMachine.Core.Logging;

/// <summary>로그 문자열에서 개인정보를 지운다(§8.5.6): 설치·프로필 경로, 사용자·컴퓨터 이름, 공유 폴더, 계정 식별자(SID), IP, 이메일, URL 자격 증명.</summary>
public sealed partial class PiiScrubber
{
    // 이보다 짧은 이름을 단어 단위로 지우면 일반 문장이 망가진다. 경로 안의 이름은 길이와 관계없이 지워진다.
    private const int MinNameLength = 3;

    private readonly (Regex Pattern, string Replacement)[] _paths;
    private readonly (Regex Pattern, string Replacement)[] _names;

    /// <param name="installDir">프로그램 폴더. 포터블은 사용자가 이름을 붙인 폴더에 둘 수 있다.</param>
    public PiiScrubber(string userProfile, string localAppData, string userName, string machineName, string installDir = "")
    {
        // 안쪽 폴더를 먼저 치환한다.
        _paths = [.. PathRule(installDir, "%APP%"), .. PathRule(localAppData, "%LOCALAPPDATA%"), .. PathRule(userProfile, "%USERPROFILE%")];
        _names = [.. NameRule(userName, "<user>"), .. NameRule(machineName, "<machine>")];
    }

    public static PiiScrubber ForCurrentUser() => new(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.UserName,
        Environment.MachineName,
        AppContext.BaseDirectory);

    /// <param name="keepNames">
    /// 카탈로그 id처럼 앱이 정한 식별자면 true. 사용자 이름이 "pluto"인 PC에서 천체 id까지 지워지는 것을 막는다.
    /// 경로·주소 규칙은 그대로 적용한다.
    /// </param>
    public string Scrub(string text, bool keepNames = false)
    {
        foreach ((Regex pattern, string replacement) in _paths)
            text = pattern.Replace(text, replacement);
        text = AnyProfile().Replace(text, "%USERPROFILE%");
        text = Share().Replace(text, @"\\<share>");
        text = AccountId().Replace(text, "<sid>");
        text = Credentials().Replace(text, "://<credentials>@");
        text = Email().Replace(text, "<email>");
        text = Address().Replace(text, m => IsAddress(m.Value) ? "<ip>" : m.Value);
        if (keepNames)
            return text;
        foreach ((Regex pattern, string replacement) in _names)
            text = pattern.Replace(text, replacement);
        return text;
    }

    private static IEnumerable<(Regex, string)> PathRule(string path, string token)
    {
        string[] parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1)
        {
            // JSON 문자열 안의 이중 역슬래시와 file:// URI의 슬래시도 같은 경로로 본다.
            string pattern = string.Join(@"[\\/]+", parts.Select(Regex.Escape)) + @"(?![^\\/\s""'<>|:;,)\]])";
            yield return (new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), token);
        }
    }

    private static IEnumerable<(Regex, string)> NameRule(string name, string token)
    {
        if (name.Length >= MinNameLength)
            yield return (new Regex($@"(?<!\w){Regex.Escape(name)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), token);
    }

    // "12:34:56" 같은 시각은 IPv6이 아니다.
    private static bool IsAddress(string text) =>
        IPAddress.TryParse(text, out _) && (text.Contains('.') || text.Contains("::") || text.Count(c => c == ':') == 7);

    [GeneratedRegex(@"[a-z]:[\\/]+users[\\/]+[^\\/""'<>|\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AnyProfile();

    /// <summary>\\서버\공유. JSON에서 역슬래시가 겹친 일반 경로와 구분하려고 앞뒤를 본다.</summary>
    [GeneratedRegex(@"(?<![\\\w:%])\\\\[\w.$-]+\\[^\\/\s""'<>|:;,]+", RegexOptions.CultureInvariant)]
    private static partial Regex Share();

    [GeneratedRegex(@"\bS-1-5-21(-\d+)+", RegexOptions.CultureInvariant)]
    private static partial Regex AccountId();

    [GeneratedRegex(@"://[^/\s@]+@", RegexOptions.CultureInvariant)]
    private static partial Regex Credentials();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<![\w.:])(\d{1,3}(\.\d{1,3}){3}|[0-9a-f:]*:[0-9a-f:]*:[0-9a-f:]*)(?![\w.])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
