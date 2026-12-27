using System.Diagnostics;
using OrcusSolarSystemWallpaperMachine.Tests;

namespace OrcusSolarSystemWallpaperMachine.Host.Tests;

/// <summary>배포·복구·제거 스크립트. 실제 레지스트리에는 쓰지 않고, 자료 폴더는 시험이 만든 것만 지운다.</summary>
public sealed class ScriptTests : IDisposable
{
    private static readonly string Portable = Repo.PathOf("scripts", "portable");

    private readonly string _dir = Directory.CreateTempSubdirectory("orcussolarsystemwallpapermachine-script-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static IEnumerable<string> Scripts() => new[] { "build", "scripts", "tools" }
        .SelectMany(d => Directory.EnumerateFiles(Repo.PathOf(d), "*.ps1", SearchOption.AllDirectories))
        .Where(p => !p.Contains(@"\bin\", StringComparison.Ordinal) && !p.Contains(@"\obj\", StringComparison.Ordinal));

    private const string AwkwardFolder = "sp ace [1] & (x)";

    /// <summary>실행 파일 대신 받은 인자를 적어 두는 가짜 프로그램을 둔 포터블 폴더.</summary>
    private string FakeInstall(string folder = "app")
    {
        string app = Path.Combine(_dir, folder, "OrcusSolarSystemWallpaperMachine.App.cmd");
        Directory.CreateDirectory(Path.Combine(_dir, folder, "data", "logs"));
        Directory.CreateDirectory(Path.Combine(_dir, "local", "OrcusSolarSystemWallpaperMachine"));
        File.WriteAllText(Path.Combine(_dir, folder, "portable.flag"), "");
        File.WriteAllText(Path.Combine(_dir, folder, "data", "logs", "a.log"), "x");
        File.WriteAllText(Path.Combine(_dir, "local", "OrcusSolarSystemWallpaperMachine", "b.txt"), "x");
        File.WriteAllText(app, "@echo %*>>\"%~dp0calls.txt\"\r\n@exit /b 0\r\n");
        return app;
    }

    private string[] Calls(string folder = "app") =>
        Path.Combine(_dir, folder, "calls.txt") is var path && File.Exists(path) ? File.ReadAllLines(path) : [];

    private Task<(int Exit, string Output)> PowerShell(params string[] arguments) =>
        Run(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", .. arguments]));

    /// <summary>탐색기에서 두 번 누른 것처럼 .cmd를 실행한다. 끝의 pause는 입력이 없어 바로 지나간다.</summary>
    private Task<(int Exit, string Output)> Launcher(string path, string arguments) =>
        Run(new ProcessStartInfo("cmd.exe", $"/s /c \"\"{path}\" {arguments} <nul\""));

    /// <summary>시험이 만든 폴더를 사용자 자료 폴더로 알게 한다.</summary>
    private async Task<(int Exit, string Output)> Run(ProcessStartInfo start)
    {
        (start.UseShellExecute, start.CreateNoWindow, start.RedirectStandardOutput, start.RedirectStandardError) = (false, true, true, true);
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
    [InlineData("Remove-OrcusSolarSystemWallpaperMachine")]
    public void Launchers_call_the_script_next_to_them(string name)
    {
        string text = File.ReadAllText(Path.Combine(Portable, name + ".cmd"));

        Assert.Contains($"-File \"%~dp0{name}.ps1\" %*", text, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Portable, name + ".ps1")));
    }

    [Theory]
    [InlineData("Restore-Desktop")]
    [InlineData("Remove-OrcusSolarSystemWallpaperMachine")]
    public async Task Launchers_return_the_exit_code_of_the_script(string name)
    {
        File.Copy(Path.Combine(Portable, name + ".cmd"), Path.Combine(_dir, name + ".cmd"));
        File.WriteAllText(Path.Combine(_dir, name + ".ps1"), "exit 7"); // 진짜 스크립트가 실패하면 배경 그림을 다시 읽으므로 대신 둔다

        var (exit, output) = await Launcher(Path.Combine(_dir, name + ".cmd"), "");

        Assert.True(exit == 7, output);
    }

    /// <summary>PowerShell은 경로의 [ ]를 와일드카드로 읽는다. 내려받은 폴더의 이름에는 빈칸, 괄호, [ ]가 흔하다.</summary>
    [Fact]
    public async Task Launchers_work_in_a_folder_with_an_awkward_name()
    {
        string app = FakeInstall(AwkwardFolder), folder = Path.GetDirectoryName(app)!;
        foreach (string file in Directory.EnumerateFiles(Portable))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));

        var (exit, output) = await Launcher(Path.Combine(folder, "Restore-Desktop.cmd"), $"-App \"{app}\" -ReapplyWallpaper");

        Assert.True(exit == 0, output);
        Assert.Equal(["--restore --reapply-wallpaper"], Calls(AwkwardFolder));

        (exit, output) = await Launcher(Path.Combine(folder, "Remove-OrcusSolarSystemWallpaperMachine.cmd"), $"-App \"{app}\" -WhatIf -RemoveAutostart -RemoveData");

        Assert.True(exit == 0, output);
        Assert.Single(Calls(AwkwardFolder));
        Assert.Contains(Path.Combine(folder, "data"), output, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(folder, "data", "logs", "a.log")));
    }

    [Fact]
    public async Task What_if_only_describes()
    {
        string app = FakeInstall();

        var (exit, output) = await PowerShell("-File", Path.Combine(Portable, "Remove-OrcusSolarSystemWallpaperMachine.ps1"), "-App", app, "-WhatIf", "-RemoveAutostart", "-RemoveData");

        Assert.True(exit == 0, output);
        Assert.Empty(Calls());
        Assert.True(File.Exists(Path.Combine(_dir, "app", "data", "logs", "a.log")));
        Assert.True(File.Exists(Path.Combine(_dir, "local", "OrcusSolarSystemWallpaperMachine", "b.txt")));
    }

    [Theory]
    [InlineData("app")]
    [InlineData(AwkwardFolder)]
    public async Task Removal_restores_first_and_keeps_data_unless_asked(string folder)
    {
        string app = FakeInstall(folder), script = Path.Combine(Portable, "Remove-OrcusSolarSystemWallpaperMachine.ps1");

        var (exit, output) = await PowerShell("-File", script, "-App", app);

        Assert.True(exit == 0, output);
        Assert.Equal(["--restore"], Calls(folder));
        Assert.True(Directory.Exists(Path.Combine(_dir, folder, "data")));
        // 아래에서 정말 지우므로, 실제 사용자 자료가 아니라 시험 폴더를 보고 있는지 먼저 확인한다.
        Assert.Contains(Path.Combine(_dir, "local", "OrcusSolarSystemWallpaperMachine"), output, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\OrcusSolarSystemWallpaperMachine", output, StringComparison.OrdinalIgnoreCase);

        (exit, output) = await PowerShell("-Command", $"& '{script}' -App '{app}' -RemoveData -Confirm:$false");

        Assert.True(exit == 0, output);
        Assert.False(Directory.Exists(Path.Combine(_dir, folder, "data")));
        Assert.False(Directory.Exists(Path.Combine(_dir, "local", "OrcusSolarSystemWallpaperMachine")));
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

    /// <summary>24시간을 재다가 프로그램이 끝나도 그때까지의 표본은 남아야 한다. 저장할 폴더도 스스로 만든다.</summary>
    [Fact]
    public async Task Samples_are_saved_as_they_are_taken()
    {
        string csv = Path.Combine(_dir, "new folder", "soak.csv");
        using Process target = Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-Command", "Start-Sleep 120"]) { UseShellExecute = false, CreateNoWindow = true })!;
        try
        {
            Task<(int Exit, string Output)> measuring = PowerShell(
                "-File", Repo.PathOf("scripts", "measure-app.ps1"), "-ProcessId", $"{target.Id}", "-Minutes", "2", "-IntervalSeconds", "1", "-Csv", csv);
            while (!measuring.IsCompleted && !(File.Exists(csv) && new FileInfo(csv).Length > 0))
                await Task.Delay(100, TestContext.Current.CancellationToken);
            target.Kill();

            var (exit, output) = await measuring;

            Assert.True(exit == 1, output);
            string[] lines = await File.ReadAllLinesAsync(csv, TestContext.Current.CancellationToken);
            Assert.StartsWith("\"Time\",\"Cpu\"", lines[0], StringComparison.Ordinal);
            Assert.True(lines.Length >= 2, string.Join('\n', lines));
        }
        finally
        {
            if (!target.HasExited)
                target.Kill();
        }
    }

    private static readonly string SetupName = $"OrcusSolarSystemWallpaperMachine-{typeof(Core.AppPaths).Assembly.GetName().Version!.ToString(3)}-win-x64-Setup";

    private string OutDir => Path.Combine(_dir, AwkwardFolder);

    /// <summary>쓰던 포터블 배포본. 포터블에만 쓰는 파일과 사용자 자료가 들어 있다.</summary>
    private string FakePackage()
    {
        string package = Path.Combine(_dir, "pack [2]");
        foreach (string file in new[]
        {
            "OrcusSolarSystemWallpaperMachine.Guardian.exe", "Restore-Desktop.cmd", @"ui\data\kept.json", @"seed\seed.db", // 넣을 파일. 안쪽의 data는 앱의 것이다
            "portable.flag", "README.txt", "Remove-OrcusSolarSystemWallpaperMachine.cmd", "Remove-OrcusSolarSystemWallpaperMachine.ps1", @"data\data\app.db", @"data\logs\a.log",
        })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(package, file))!);
            File.WriteAllText(Path.Combine(package, file), "x");
        }

        Directory.CreateDirectory(Path.Combine(package, "empty"));
        File.Copy(typeof(Core.AppPaths).Assembly.Location, Path.Combine(package, "OrcusSolarSystemWallpaperMachine.App.exe")); // 버전이 적힌 아무 실행 파일
        return package;
    }

    private Task<(int Exit, string Output)> BuildInstaller(params string[] arguments) =>
        PowerShell(["-File", Repo.PathOf("scripts", "build-installer.ps1"), "-OutDir", OutDir, .. arguments]);

    /// <summary>표시 파일이 섞이면 설치본이 포터블로 바뀌어 프로그램 폴더에 자료를 쓴다.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_installer_gets_no_portable_files(bool seed)
    {
        var (exit, output) = await BuildInstaller(["-PackageDir", FakePackage(), "-StageOnly", .. seed ? ["-IncludeSeed"] : Array.Empty<string>()]);

        Assert.True(exit == 0, output);
        string stage = Path.Combine(OutDir, SetupName + ".stage");
        string[] expected = ["OrcusSolarSystemWallpaperMachine.App.exe", "OrcusSolarSystemWallpaperMachine.Guardian.exe", "Restore-Desktop.cmd", .. seed ? [@"seed\seed.db"] : Array.Empty<string>(), @"ui\data\kept.json"];
        Assert.Equal(expected, Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(stage, p)).Order(StringComparer.OrdinalIgnoreCase));
        Assert.False(Directory.Exists(Path.Combine(stage, "data")));
        Assert.False(Directory.Exists(Path.Combine(stage, "empty")));
    }

    /// <summary>Inno Setup 대신 넣은 파일의 수만큼 적고 결과 파일을 만드는 가짜 컴파일러.</summary>
    private string FakeCompiler(string extra = "")
    {
        string compiler = Path.Combine(_dir, "iscc.cmd");
        string lines = string.Concat(Enumerable.Repeat("@echo    Compressing: x\r\n", 4));
        File.WriteAllText(compiler, $"@if \"%~1\"==\"--version\" (echo 7.0.0& exit /b 0)\r\n{lines}{extra}@echo x>\"%~dp0{AwkwardFolder}\\{SetupName}.exe\"\r\n@exit /b 0\r\n");
        return compiler;
    }

    [Fact]
    public async Task The_installer_hash_replaces_the_old_one()
    {
        string sums = Path.Combine(OutDir, "SHA256SUMS.txt");
        Directory.CreateDirectory(OutDir);
        File.WriteAllLines(sums, ["00  other.zip", $"11  {SetupName}.exe"]);

        var (exit, output) = await BuildInstaller("-PackageDir", FakePackage(), "-Iscc", FakeCompiler());

        Assert.True(exit == 0, output);
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(OutDir, SetupName + ".exe"))));
        Assert.Equal(["00  other.zip", $"{hash}  {SetupName}.exe"], File.ReadAllLines(sums));
        Assert.False(Directory.Exists(Path.Combine(OutDir, SetupName + ".stage")));
    }

    /// <summary>ISCC는 경고를 표준 오류로만 보내고 종료 코드 0으로 끝난다.</summary>
    [Fact]
    public async Task A_compiler_warning_fails_the_installer()
    {
        var (exit, output) = await BuildInstaller("-PackageDir", FakePackage(), "-Iscc", FakeCompiler("@echo Warning: deprecated 1>&2\r\n"));

        Assert.True(exit == 1, output);
        Assert.Contains("Warning: deprecated", output, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(OutDir, "SHA256SUMS.txt")));
    }

    [Fact]
    public async Task The_installer_needs_a_package_first()
    {
        var (exit, output) = await BuildInstaller();

        Assert.True(exit == 1, output);
        Assert.Contains("publish-portable.ps1", output, StringComparison.Ordinal);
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
