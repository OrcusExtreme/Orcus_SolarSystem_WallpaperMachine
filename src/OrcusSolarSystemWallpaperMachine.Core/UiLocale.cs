using System.Globalization;

namespace OrcusSolarSystemWallpaperMachine.Core;

/// <summary>화면과 트레이에 쓰는 말. 한국어와 영어만 있다.</summary>
public static class UiLocale
{
    public const string Korean = "ko", English = "en";

    /// <param name="setting">설정 <c>general.language</c>.</param>
    /// <param name="system"><c>auto</c>일 때 따를 Windows의 표시 언어.</param>
    public static string Resolve(string setting, CultureInfo system) =>
        setting is Korean or English ? setting : system.TwoLetterISOLanguageName == Korean ? Korean : English;
}
