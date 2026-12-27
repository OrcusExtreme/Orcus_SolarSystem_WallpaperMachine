using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using Serilog.Core;
using Serilog.Events;

namespace OrcusSolarSystemWallpaperMachine.Core.Tests;

/// <summary>T-SEC-004의 단위 부분: 어떤 경로로 넘겨도 개인정보가 로그에 남지 않는다.</summary>
public sealed class LoggingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("orcussolarsystemwallpapermachine-log-").FullName;

    // 일부러 천체 id와 같은 사용자 이름을 쓴다.
    private static readonly PiiScrubber Scrubber = new(@"C:\Users\Pluto Kim", @"C:\Users\Pluto Kim\AppData\Local", "Pluto Kim", "DESK-7", @"E:\Hong Gildong\OrcusSolarSystemWallpaperMachine\");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData(@"C:\Users\Pluto Kim\AppData\Local\OrcusSolarSystemWallpaperMachine\data\app.db", @"%LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine\data\app.db")]
    [InlineData(@"c:\users\pluto kim\Desktop\a.txt", @"%USERPROFILE%\Desktop\a.txt")]
    [InlineData(@"C:\\Users\\Pluto Kim\\x", @"%USERPROFILE%\\x")]
    [InlineData("file:///C:/Users/Pluto Kim/x", "file:///%USERPROFILE%/x")]
    [InlineData(@"D:\Users\someone\x", @"%USERPROFILE%\x")]
    [InlineData("access denied for PLUTO KIM on DESK-7.", "access denied for <user> on <machine>.")]
    [InlineData(@"E:\Hong Gildong\OrcusSolarSystemWallpaperMachine\ui\layer.html", @"%APP%\ui\layer.html")]
    [InlineData(@"cannot open \\nas-hong\photos\2026\a.png", @"cannot open \\<share>\2026\a.png")]
    [InlineData("owner S-1-5-21-1004336348-1177238915-682003330-1001 denied", "owner <sid> denied")]
    [InlineData("system S-1-5-18", "system S-1-5-18")]
    [InlineData(@"D:\\data\\x and C:\\y\\z", @"D:\\data\\x and C:\\y\\z")]
    [InlineData("mail me@example.com now", "mail <email> now")]
    [InlineData("https://bob:secret@proxy.local:8080/", "https://<credentials>@proxy.local:8080/")]
    [InlineData("peer 192.168.0.12:443 closed", "peer <ip>:443 closed")]
    [InlineData("peer fe80::1ff:fe23:4567:890a closed", "peer <ip> closed")]
    [InlineData("at 12:34:56 version 10.0.26200.1 rows 365", "at 12:34:56 version 10.0.26200.1 rows 365")]
    [InlineData("한글 메시지는 그대로", "한글 메시지는 그대로")]
    public void Personal_data_is_replaced(string text, string expected) => Assert.Equal(expected, Scrubber.Scrub(text));

    [Fact]
    public void Similar_folder_names_are_not_mistaken_for_the_profile()
    {
        var scrubber = new PiiScrubber(@"D:\Home\Kim", @"D:\Home\Kim\AppData\Local", "Kim", "DESK-7");

        Assert.Equal(@"D:\Home\Kimchi\x", scrubber.Scrub(@"D:\Home\Kimchi\x"));
        Assert.Equal(@"%USERPROFILE%\x", scrubber.Scrub(@"D:\Home\Kim\x"));
    }

    [Fact]
    public void Body_ids_survive_when_the_user_has_the_same_name()
    {
        var scrubber = new PiiScrubber(@"C:\Users\pluto", @"C:\Users\pluto\AppData\Local", "pluto", "DESK-7");
        using (Logger log = LogSetup.Create(_dir, scrubber))
            log.Event(LogEventLevel.Information, "eph.fetch", ("bodyId", "pluto"), ("detail", "user pluto"));

        JsonElement line = Assert.Single(ReadLog());
        Assert.Equal("pluto", line.GetProperty("bodyId").GetString());
        Assert.Equal("user <user>", line.GetProperty("detail").GetString());
    }

    [Fact]
    public void Log_lines_have_the_common_fields_and_typed_values()
    {
        using (Logger log = LogSetup.Create(_dir, Scrubber))
        {
            log.Event(LogEventLevel.Warning, "eph.breaker", ("from", "Closed"), ("openMinutes", 7.5), ("rows", 12), ("ok", true), ("http", null), ("keys", new[] { "a", "b" }));
            log.Event(LogEventLevel.Debug, "too.detailed");
        }

        JsonElement line = Assert.Single(ReadLog());
        Assert.Equal("eph.breaker", line.GetProperty("evt").GetString());
        Assert.Equal("Warning", line.GetProperty("@l").GetString());
        Assert.Equal(8, line.GetProperty("sid").GetString()!.Length);
        Assert.Equal(TimeSpan.Zero, line.GetProperty("@t").GetDateTimeOffset().Offset);
        Assert.Equal((7.5, 12, true), (line.GetProperty("openMinutes").GetDouble(), line.GetProperty("rows").GetInt32(), line.GetProperty("ok").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, line.GetProperty("http").ValueKind);
        Assert.Equal(["a", "b"], line.GetProperty("keys").EnumerateArray().Select(e => e.GetString()));
        Assert.StartsWith("orcussolarsystemwallpapermachine-", Path.GetFileName(Assert.Single(Directory.GetFiles(_dir))), StringComparison.Ordinal);
    }

    /// <summary>현재 사용자의 실제 이름과 경로를 모든 필드 종류로 흘려보낸 뒤 파일을 검사한다.</summary>
    [Fact]
    public void Real_user_data_never_reaches_the_file()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string secret = Path.Combine(profile, "Documents", "비밀.txt");
        using (Logger log = LogSetup.Create(_dir, PiiScrubber.ForCurrentUser()))
        {
            log.Event(LogEventLevel.Error, "app.fail", new IOException($"{secret} 없음", new FileNotFoundException(null, secret)), ("path", secret));
            log.Event(LogEventLevel.Information, "app.start", ("args", new[] { "--seed", secret }), ("who", $"{Environment.UserName}@{Environment.MachineName}"));
            log.Event(LogEventLevel.Information, "db.recovery", ("uri", new Uri(secret)), ("nested", new Dictionary<string, string> { ["p"] = secret }));
            log.Information("열 수 없음: {Path}", secret);
        }

        string text = string.Concat(Directory.GetFiles(_dir).Select(File.ReadAllText));

        Assert.Equal(4, ReadLog().Count);
        Assert.Contains("%USERPROFILE%", text, StringComparison.Ordinal);
        foreach (string form in new[] { profile, profile.Replace(@"\", @"\\", StringComparison.Ordinal), profile.Replace('\\', '/') })
            Assert.DoesNotContain(form, text, StringComparison.OrdinalIgnoreCase);
        if (Environment.UserName.Length >= 3)
            Assert.DoesNotMatch($@"(?i)(?<!\w){System.Text.RegularExpressions.Regex.Escape(Environment.UserName)}(?!\w)", text);
    }

    [Fact]
    public void Old_files_are_removed_when_the_size_limit_is_reached()
    {
        string filler = new('x', 200_000);
        using (Logger log = LogSetup.Create(_dir, Scrubber))
        {
            for (int i = 0; i < 80; i++)
                log.Event(LogEventLevel.Information, "fill", ("n", i), ("data", filler));
        }

        FileInfo[] files = [.. Directory.GetFiles(_dir).Select(f => new FileInfo(f))];
        Assert.Equal(LogSetup.MaxFiles, files.Length);
        Assert.All(files, f => Assert.InRange(f.Length, 1, LogSetup.MaxFileBytes + filler.Length + 200));
        Assert.Equal(79, ReadLog().Max(l => l.GetProperty("n").GetInt32()));
    }

    private List<JsonElement> ReadLog() =>
        [.. Directory.GetFiles(_dir).Order().SelectMany(File.ReadLines).Select(l => JsonDocument.Parse(l).RootElement)];
}
