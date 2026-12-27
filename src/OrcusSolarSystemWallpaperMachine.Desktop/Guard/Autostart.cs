using Microsoft.Win32;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Guard;

internal enum AutostartState
{
    Off,
    On,

    /// <summary>등록돼 있지만 사용자가 Windows의 시작 앱에서 껐다. 우리가 되돌리지 않는다.</summary>
    Blocked,

    /// <summary>다른 위치의 실행 파일이나 다른 옵션이 등록돼 있다.</summary>
    Moved,
}

/// <summary>현재 사용자의 시작 프로그램 목록. 시험과 자동 점검에서는 가짜로 바꾼다.</summary>
internal interface IRunKey
{
    string? Read(string name);

    void Write(string name, string command);

    void Delete(string name);

    /// <summary>Windows의 시작 앱에서 켜고 끈 기록. 없으면 null.</summary>
    byte[]? ReadApproval(string name);
}

/// <summary>
/// Windows를 시작할 때 실행하기(§9.5.7). 관리자 권한이 필요 없는 HKCU의 Run 값 하나만 쓴다.
/// 등록과 해제는 사용자가 설정을 바꿨을 때만 하고, 그 밖에는 읽기만 한다.
/// </summary>
internal sealed class Autostart(IRunKey key, string command)
{
    public const string Name = "OrcusSolarSystemWallpaperMachine";

    /// <param name="executable">상주 프로그램의 전체 경로.</param>
    public static string CommandFor(string executable, bool portable) => $"\"{executable}\" --autostart{(portable ? " --portable" : "")}";

    public AutostartState Read()
    {
        if (key.Read(Name) is not { } registered)
            return AutostartState.Off;
        // 첫 바이트가 홀수면 꺼진 것이다. 나머지는 끈 시각이다.
        if (key.ReadApproval(Name) is [var state, ..] && (state & 1) != 0)
            return AutostartState.Blocked;
        return string.Equals(registered, command, StringComparison.OrdinalIgnoreCase) ? AutostartState.On : AutostartState.Moved;
    }

    /// <summary>이미 원하는 상태면 아무것도 쓰지 않는다.</summary>
    public void Set(bool on)
    {
        string? registered = key.Read(Name);
        if (on && !string.Equals(registered, command, StringComparison.OrdinalIgnoreCase))
            key.Write(Name, command);
        else if (!on && registered is not null)
            key.Delete(Name);
    }
}

/// <summary>실제 레지스트리. <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>의 값 하나만 다룬다.</summary>
internal sealed class RegistryRunKey : IRunKey
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    public string? Read(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Run);
        return key?.GetValue(name) as string;
    }

    public void Write(string name, string command)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(Run);
        key.SetValue(name, command, RegistryValueKind.String);
    }

    public void Delete(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Run, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    public byte[]? ReadApproval(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Approved);
        return key?.GetValue(name) as byte[];
    }
}
