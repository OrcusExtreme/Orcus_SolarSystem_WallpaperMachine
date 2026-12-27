using System.Runtime.CompilerServices;
using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Core.Logging;
using Serilog.Core;

namespace OrcusSolarSystemWallpaperMachine.Core.Tests;

public sealed class CrashLogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("orcussolarsystemwallpapermachine-crash-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Forgotten_task_failures_are_recorded_without_personal_data()
    {
        string secret = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "secret.txt");
        using (Logger log = LogSetup.Create(_dir, PiiScrubber.ForCurrentUser()))
        {
            using (CrashLog.Attach(log))
            {
                Forget(new FileNotFoundException("없음", secret));
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Forget(new InvalidOperationException("해제한 뒤"));
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        string line = Assert.Single(File.ReadLines(Assert.Single(Directory.GetFiles(_dir))));
        Assert.Equal("task.unobserved", JsonDocument.Parse(line).RootElement.GetProperty("evt").GetString());
        Assert.Contains(@"%USERPROFILE%\\secret.txt", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(5, long.MaxValue, new[] { "e", "d", "c", "b", "a" })]
    [InlineData(2, long.MaxValue, new[] { "e", "d" })]
    [InlineData(5, 250, new[] { "e", "d" })]
    [InlineData(5, 50, new string[0])]
    public void Only_recent_dumps_are_kept(int maxFiles, long maxBytes, string[] expected)
    {
        for (int i = 0; i < 5; i++)
        {
            string path = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, "reports")).FullName, $"{(char)('a' + i)}.dmp");
            File.WriteAllBytes(path, new byte[100]);
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 12, 1 + i, 0, 0, 0, DateTimeKind.Utc));
        }

        File.WriteAllText(Path.Combine(_dir, "settings.dat"), "");

        int deleted = DumpRetention.Prune(_dir, maxFiles, maxBytes);

        Assert.Equal(5 - expected.Length, deleted);
        Assert.Equal(expected.Order(), Directory.GetFiles(Path.Combine(_dir, "reports")).Select(Path.GetFileNameWithoutExtension).Order());
        Assert.True(File.Exists(Path.Combine(_dir, "settings.dat")));
        Assert.Equal(0, DumpRetention.Prune(Path.Combine(_dir, "none")));
    }

    [Fact]
    public void Dump_in_use_is_left_for_next_time()
    {
        string path = Path.Combine(_dir, "a.dmp");
        using FileStream busy = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

        Assert.Equal(0, DumpRetention.Prune(_dir, maxFiles: 0));
        Assert.True(File.Exists(path));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Forget(Exception ex) => _ = Task.FromException(ex);
}
