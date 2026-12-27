namespace OrcusSolarSystemWallpaperMachine.Desktop.Guard;

internal enum GuardianVerdict
{
    /// <summary>사용자가 끝냈다. 감시도 끝낸다.</summary>
    Finished,
    Restart,

    /// <summary>짧은 시간에 여러 번 죽었다. 바탕화면에 결합하지 않고 트레이만 띄운다.</summary>
    RestartSafely,

    /// <summary>안전 모드에서도 죽었다. 더 시도하지 않는다.</summary>
    GiveUp,
}

/// <param name="Crashes">이번 것까지 포함한 최근 비정상 종료.</param>
internal sealed record GuardianDecision(GuardianVerdict Verdict, TimeSpan Delay, IReadOnlyList<DateTimeOffset> Crashes);

/// <summary>비정상 종료 뒤에 다시 시작할지 정한다(§3.7.3).</summary>
internal static class GuardianPolicy
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);
    public const int MaxCrashes = 3;

    /// <param name="clean">종료 코드가 0이고 결합 표시도 지워졌다.</param>
    public static GuardianDecision Decide(bool clean, bool safeMode, IReadOnlyList<DateTimeOffset> crashes, DateTimeOffset now)
    {
        if (clean)
            return new(GuardianVerdict.Finished, TimeSpan.Zero, crashes);
        // 시계가 뒤로 가서 미래가 된 기록은 버린다.
        DateTimeOffset[] recent = [.. crashes.Where(c => c <= now && now - c < Window), now];
        if (safeMode)
            return new(GuardianVerdict.GiveUp, TimeSpan.Zero, recent);
        return recent.Length >= MaxCrashes
            ? new(GuardianVerdict.RestartSafely, TimeSpan.FromSeconds(2), recent)
            : new(GuardianVerdict.Restart, TimeSpan.FromSeconds(2 * Math.Pow(2, recent.Length - 1)), recent);
    }
}

/// <summary>감시 대상의 실행. 시험에서는 가짜로 바꾼다.</summary>
internal interface IGuardedProcess
{
    /// <summary>끝날 때까지 기다린다.</summary>
    /// <returns>종료 코드. 알 수 없으면 null.</returns>
    int? WaitForExit(int pid);

    /// <returns>새 프로세스 번호. 시작하지 못하면 null.</returns>
    int? Restart();

    void Wait(TimeSpan time);
}

/// <summary>상주 프로그램이 죽으면 바탕화면을 되돌리고 다시 시작한다. 감시 대상을 끝내는 일은 하지 않는다.</summary>
internal sealed class GuardianLoop(IGuardedProcess target, RunFiles files, DesktopRestorer restorer, TimeProvider time)
{
    /// <summary>감시하던 프로세스가 끝나 할 일을 정했다(종료 코드, 결정). 기록용이다.</summary>
    public event Action<int?, GuardianDecision>? Decided;

    public GuardianVerdict Run(int pid)
    {
        while (true)
        {
            int? code = target.WaitForExit(pid);
            // 종료 코드를 모르면 결합 표시가 남았는지로 판단한다.
            bool clean = !files.HasLock && code is 0 or null;
            GuardianDecision decision = GuardianPolicy.Decide(clean, files.SafeMode, files.ReadCrashes(), time.GetUtcNow());
            Decided?.Invoke(code, decision);
            if (decision.Verdict == GuardianVerdict.Finished)
                return decision.Verdict;

            restorer.CleanUp();
            files.WriteCrashes(decision.Crashes);
            if (decision.Verdict == GuardianVerdict.GiveUp)
                return decision.Verdict;
            if (decision.Verdict == GuardianVerdict.RestartSafely)
                files.SetSafeMode(true);
            target.Wait(decision.Delay);
            if (target.Restart() is not { } next)
                return GuardianVerdict.GiveUp;
            pid = next;
        }
    }
}
