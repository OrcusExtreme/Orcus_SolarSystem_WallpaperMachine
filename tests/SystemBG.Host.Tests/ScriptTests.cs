using System.Diagnostics;
using SystemBG.Tests;

namespace SystemBG.Host.Tests;

/// <summary>배포·복구·제거 스크립트. 실제 레지스트리에는 쓰지 않고, 자료 폴더는 시험이 만든 것만 지운다.</summary>
public sealed class ScriptTests : IDisposable
{
    private static readonly string Portable = Repo.PathOf("scripts", "portable");

    private readonly string _dir = Directory.CreateTempSubdirectory("systembg-script-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static IEnumerable<string> Scripts() => new[] { "build", "scripts", "tools" }
        .SelectMany(d => Directory.EnumerateFiles(Repo.PathOf(d), "*.ps1", SearchOption.AllDirectories))
        .Where(p => !p.Contains(@"\bin\", StringComparison.Ordinal) && !p.Contains(@"\obj\", StringComparison.Ordinal));

    /// <summary>실행 파일 대신 받은 인자를 적어 두는 가짜 프로그램을 둔 포터블 폴더.</summary>
    private string FakeInstall()
    {
        string app = Path.Combine(_dir, "app", "SystemBG.App.cmd");
        Directory.CreateDirectory(Path.Combine(_dir, "app", "data", "logs"));
        Directory.CreateDirectory(Path.Combine(_dir, "local", "SystemBG"));
        File.WriteAllText(Path.Combine(_dir, "app", "portable.flag"), "");
        File.WriteAllText(Path.Combine(_dir, "app", "data", "logs", "a.log"), "x");
        File.WriteAllText(Path.Combine(_dir, "local", "SystemBG", "b.txt"), "x");
        File.WriteAllText(app, "@echo %*>>\"%~dp0calls.txt\"\r\n@exit /b 0\r\n");
        return app;
    }

    private string[] Calls() => File.Exists(Path.Combine(_dir, "app", "calls.txt")) ? File.ReadAllLines(Path.Combine(_dir, "app", "calls.txt")) : [];

    /// <summary>시험이 만든 폴더를 사용자 자료 폴더로 알게 한다.</summary>
    private async Task<(int Exit, string Output)> PowerShell(params string[] arguments)
    {
        var start = new ProcessStartInfo("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", .. arguments])
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        start.Environment["LOCALAPPDATA"] = Path.Combine(_dir, "local");
        using Process process = Process.Start(start)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken), error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        return (process.ExitCode, await output + await error);
    }

    [Fact]
    public async Task Every_script_parses_in_windows_powershell()
    {
        string[] scripts = [.. Scripts()];
        string list = string.Join(',', scripts.Select(s => $"'{s.Replace("'", "''", StringComparison.Ordinal)}'"));

        var (exit, output) = await PowerShell(
            "-Command", $"$bad = 0; foreach ($f in {list}) {{ $e = $null; [void][Management.Automation.Language.Parser]::ParseFile($f, [ref]$null, [ref]$e); if ($e) {{ $bad++; $f; $e | ForEach-Object Message }} }}; exit $bad");

        Assert.True(exit == 0, output);
        Assert.True(scripts.Length >= 6, $"{scripts.Length}개");
    }

    /// <summary>Windows PowerShell 5.1은 BOM이 없으면 한글을 시스템 코드 페이지로 읽어 문자열이 깨지거나 문법 오류가 난다.</summary>
    [Fact]
    public void Scripts_with_korean_text_have_a_bom()
    {
        string[] wrong = [.. Scripts().Where(p => File.ReadAllBytes(p) is var b && b.Any(x => x > 127) && b is not [0xEF, 0xBB, 0xBF, ..]).Select(p => Path.GetFileName(p))];

        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("Restore-Desktop")]
    [InlineData("Remove-SystemBG")]
    public void Launchers_call_the_script_next_to_them(string name)
    {
        string text = File.ReadAllText(Path.Combine(Portable, name + ".cmd"));

        Assert.Contains($"-File \"%~dp0{name}.ps1\" %*", text, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Portable, name + ".ps1")));
    }

    [Fact]
    public async Task What_if_only_describes()
    {
        string app = FakeInstall();

        var (exit, output) = await PowerShell("-File", Path.Combine(Portable, "Remove-SystemBG.ps1"), "-App", app, "-WhatIf", "-RemoveAutostart", "-RemoveData");

        Assert.True(exit == 0, output);
        Assert.Empty(Calls());
        Assert.True(File.Exists(Path.Combine(_dir, "app", "data", "logs", "a.log")));
        Assert.True(File.Exists(Path.Combine(_dir, "local", "SystemBG", "b.txt")));
    }

    [Fact]
    public async Task Removal_restores_first_and_keeps_data_unless_asked()
    {
        string app = FakeInstall(), script = Path.Combine(Portable, "Remove-SystemBG.ps1");

        var (exit, output) = await PowerShell("-File", script, "-App", app);

        Assert.True(exit == 0, output);
        Assert.Equal(["--restore"], Calls());
        Assert.True(Directory.Exists(Path.Combine(_dir, "app", "data")));
        // 아래에서 정말 지우므로, 실제 사용자 자료가 아니라 시험 폴더를 보고 있는지 먼저 확인한다.
        Assert.Contains(Path.Combine(_dir, "local", "SystemBG"), output, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\SystemBG", output, StringComparison.OrdinalIgnoreCase);

        (exit, output) = await PowerShell("-Command", $"& '{script}' -App '{app}' -RemoveData -Confirm:$false");

        Assert.True(exit == 0, output);
        Assert.False(Directory.Exists(Path.Combine(_dir, "app", "data")));
        Assert.False(Directory.Exists(Path.Combine(_dir, "local", "SystemBG")));
        Assert.True(File.Exists(app)); // 프로그램 폴더는 사용자가 지운다
    }

    /// <summary>실제 마우스 클릭을 보내는 스크립트라, 분명히 요청하지 않으면 아무것도 하지 않아야 한다.</summary>
    [Fact]
    public async Task The_click_script_does_nothing_without_the_switch()
    {
        var (exit, output) = await PowerShell("-File", Repo.PathOf("scripts", "measure-clicks.ps1"));

        Assert.True(exit == 2, output);
        Assert.Contains("-Interactive", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Restore_passes_the_wallpaper_option()
    {
        string app = FakeInstall();

        var (exit, output) = await PowerShell("-File", Path.Combine(Portable, "Restore-Desktop.ps1"), "-App", app, "-ReapplyWallpaper");

        Assert.True(exit == 0, output);
        Assert.Equal(["--restore --reapply-wallpaper"], Calls());
    }
}
