using System.Text.RegularExpressions;
using OrcusSolarSystemWallpaperMachine.Desktop.Guard;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Desktop.Tests;

/// <summary>설치 스크립트가 앱의 이름, 명령, 레지스트리 값과 어긋나지 않는지 글로만 살핀다. 설치하거나 컴파일하지 않는다.</summary>
public class InstallerTests
{
    private static readonly string Script = File.ReadAllText(Repo.PathOf("installer", "OrcusSolarSystemWallpaperMachine.iss"));

    /// <summary><c>#define</c>으로 정한 이름을 값으로 바꾼 스크립트.</summary>
    private static readonly string Expanded = Regex.Matches(Script, "^#define (\\w+) \"([^\"]+)\"", RegexOptions.Multiline)
        .Aggregate(Script, (text, define) => text.Replace($"{{#{define.Groups[1].Value}}}", define.Groups[2].Value, StringComparison.Ordinal));

    [Theory]
    [InlineData("AppId={{F9D7CE7F-EBC5-460C-A897-E451B001D543}")] // 바꾸면 앞선 판을 알아보지 못해 두 번 설치된다
    [InlineData("PrivilegesRequired=lowest")]
    [InlineData(@"DefaultDirName={autopf}\OrcusSolarSystemWallpaperMachine")]
    [InlineData("SetupArchitecture=x64")]
    [InlineData("ArchitecturesInstallIn64BitMode=x64os")]
    [InlineData("CloseApplications=yes")]
    public void Setup_keeps_its_promises(string line) => Assert.Contains(line, Script.Split('\n').Select(l => l.TrimEnd('\r')));

    /// <summary>한 글자라도 다르면 앱의 설정이 다른 위치에 등록된 것으로 읽는다.</summary>
    [Fact]
    public void Autostart_is_registered_as_the_app_does()
    {
        string entry = Assert.Single(Expanded.Split('\n'), l => l.StartsWith("Root: ", StringComparison.Ordinal));
        string command = Regex.Match(entry, "ValueData: \"((?:[^\"]|\"\")*)\"").Groups[1].Value.Replace("\"\"", "\"", StringComparison.Ordinal);

        Assert.Equal(Autostart.CommandFor(@"{app}\OrcusSolarSystemWallpaperMachine.App.exe", portable: false), command);
        Assert.Contains($"ValueName: \"{Autostart.Name}\"", entry, StringComparison.Ordinal);
        Assert.Contains(@"Root: HKCU; Subkey: ""Software\Microsoft\Windows\CurrentVersion\Run""", entry, StringComparison.Ordinal);
        Assert.Contains("Tasks: autostart", entry, StringComparison.Ordinal);
    }

    [Fact]
    public void Setup_waits_for_the_mutex_the_app_holds()
    {
        object? name = typeof(AppInstance).GetConstructors().Single().GetParameters().Single().DefaultValue;

        Assert.Contains($@"AppMutex = 'Local\{name}';", Script, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_message_exists_in_both_languages()
    {
        string[] Keys(string language) => [.. Regex.Matches(Script, $@"^{language}\.(\w+)=\S", RegexOptions.Multiline).Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal)];
        string[] used = [.. Regex.Matches(Script, @"CustomMessage\('(\w+)'\)|\{cm:(RestoreDesktop|AutostartTask)\}").Select(m => m.Groups[1].Value + m.Groups[2].Value).Distinct().Order(StringComparer.Ordinal)];

        Assert.Equal(Keys("ko"), Keys("en"));
        Assert.Equal(Keys("ko"), used);
    }

    /// <summary>파일을 지우기 전에 되돌린다. 순서가 바뀌면 되돌릴 프로그램이 없다.</summary>
    [Fact]
    public void Uninstall_restores_the_desktop_before_deleting_files()
    {
        string uninstall = Script[Script.IndexOf("procedure CurUninstallStepChanged", StringComparison.Ordinal)..];
        int step = uninstall.IndexOf("usUninstall", StringComparison.Ordinal), restore = uninstall.IndexOf("'--restore'", StringComparison.Ordinal), after = uninstall.IndexOf("usPostUninstall", StringComparison.Ordinal);

        Assert.InRange(restore, step, after);
        Assert.InRange(uninstall.IndexOf("RemoveUserData", StringComparison.Ordinal), after, uninstall.Length);
    }
}
