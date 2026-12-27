using System.Globalization;
using OrcusSolarSystemWallpaperMachine.Core;

namespace OrcusSolarSystemWallpaperMachine.App;

/// <summary>트레이, 알림, 창 제목에 쓰는 말. 화면 안의 문구는 <c>ui/js/core/i18n.js</c>에 있다.</summary>
internal readonly record struct AppText(bool English)
{
    /// <param name="setting">설정 <c>general.language</c>.</param>
    public static AppText Of(string setting) => new(UiLocale.Resolve(setting, CultureInfo.CurrentUICulture) == UiLocale.English);

    public string this[string korean, string english] => English ? english : korean;
}
