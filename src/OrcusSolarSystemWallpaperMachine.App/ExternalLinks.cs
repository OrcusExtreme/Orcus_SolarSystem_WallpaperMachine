using OrcusSolarSystemWallpaperMachine.Core;
using OrcusSolarSystemWallpaperMachine.Data.Catalog;
using OrcusSolarSystemWallpaperMachine.Data.Repositories;

namespace OrcusSolarSystemWallpaperMachine.App;

internal enum LinkResult
{
    Opened,

    /// <summary>방금 열었다. 잇따라 누른 것은 버린다.</summary>
    Ignored,

    /// <summary>없는 이름이거나 허용 목록 밖의 주소다.</summary>
    Rejected,

    /// <summary>주소는 괜찮지만 브라우저를 열지 못했다.</summary>
    Failed,
}

/// <summary>
/// 외부 링크 열기(§9.4.3). 화면은 이름만 보내고, 주소는 배포한 자료에서 찾아 허용 목록으로 다시 검사한 것만 연다.
/// </summary>
/// <param name="missionLink">임무 링크의 이름에 해당하는 주소.</param>
/// <param name="open">검사를 통과한 https 주소를 기본 브라우저로 연다.</param>
internal sealed class ExternalLinks(LinkAllowlist allowlist, Func<string, string?> missionLink, Func<Uri, bool> open, TimeProvider time)
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    private long? _openedAt;

    public LinkResult Open(string linkId)
    {
        string? address = linkId.StartsWith(MissionLinks.Prefix, StringComparison.Ordinal) ? missionLink(linkId) : allowlist.Links.GetValueOrDefault(linkId);
        Result<Uri> target = allowlist.Check(address);
        if (!target.IsOk)
            return LinkResult.Rejected;
        if (_openedAt is { } last && time.GetElapsedTime(last) < Interval)
            return LinkResult.Ignored;
        _openedAt = time.GetTimestamp();
        return open(target.Value) ? LinkResult.Opened : LinkResult.Failed;
    }
}
