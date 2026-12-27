namespace OrcusSolarSystemWallpaperMachine.Desktop.Input;

/// <summary>전역 단축키 하나. 설정 <c>interaction.adjustHotkey</c>의 표기(예: ctrl+alt+z)를 Windows의 값으로 바꾼다.</summary>
/// <param name="Modifiers">MOD_* 조합.</param>
/// <param name="Key">가상 키 코드.</param>
internal readonly record struct Hotkey(uint Modifiers, uint Key)
{
    public const string None = "none";
    private const uint Alt = 0x1, Control = 0x2, Shift = 0x4, NoRepeat = 0x4000;

    /// <returns>쓰지 않음(none)이거나 해석할 수 없으면 null. 보조 키가 없는 단축키는 받지 않는다.</returns>
    public static Hotkey? Parse(string text)
    {
        uint modifiers = 0, key = 0;
        foreach (string part in text.Split('+'))
        {
            switch (part)
            {
                case "alt":
                    modifiers |= Alt;
                    break;
                case "ctrl":
                    modifiers |= Control;
                    break;
                case "shift":
                    modifiers |= Shift;
                    break;
                case [>= 'a' and <= 'z' or >= '0' and <= '9'] when key == 0:
                    key = char.ToUpperInvariant(part[0]);
                    break;
                case ['f', ..] when key == 0 && int.TryParse(part.AsSpan(1), out int number) && number is >= 1 and <= 12:
                    key = 0x70 + (uint)number - 1;
                    break;
                default:
                    return null;
            }
        }

        return modifiers != 0 && key != 0 ? new Hotkey(modifiers | NoRepeat, key) : null;
    }

    /// <summary>사람이 읽는 표기(예: Ctrl+Alt+Z).</summary>
    public static string Describe(string text) => string.Join('+', text.Split('+').Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
}
