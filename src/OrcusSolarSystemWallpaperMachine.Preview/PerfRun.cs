using System.Globalization;
using System.Text.Json;

namespace OrcusSolarSystemWallpaperMachine.Preview;

/// <summary>
/// 숨은 1920×1080 창에서 정해진 동작을 차례로 하면서 프레임 간격을 잰다(계획서 V-16).
/// GPU 사용률은 이 프로세스 밖에서 재야 하므로 단계별 시각을 남기고, tools/Measure-PreviewGpu.ps1이 맞춰 본다.
/// </summary>
internal static class PerfRun
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(75);
    private const int PhaseMs = 9000;

    private sealed record Phase(string Name, long StartUtcMs, long EndUtcMs, int DrawnFrames, double Fps, double P95Ms, double WorstMs, string Status);

    public static int Run(PreviewForm form, string outDir)
    {
        Directory.CreateDirectory(outDir);
        form.ClientSize = new Size(1920, 1080);
        var phases = new List<Phase>();
        string? failure = null;
        PageDriver.Run(() => RunAsync(new PageDriver(form, outDir), phases), Limit, reason => failure = reason);
        File.WriteAllText(Path.Combine(outDir, "perf.json"), JsonSerializer.Serialize(new { failure, phases }, PageDriver.Json));
        return failure is null ? 0 : 1;
    }

    private static async Task RunAsync(PageDriver page, List<Phase> phases)
    {
        await page.OpenAsync();
        // 가장 무거운 화면: 심우주의 모든 천체와 궤도선, 모든 위성
        await page.ClickAsync("#laws button:nth-child(2)");
        await page.ClickAsync("#presets button:nth-child(4)");
        await page.EvalAsync("(() => { const s = [...document.querySelectorAll('#layer-list select')].at(-1); s.value = 'always'; s.dispatchEvent(new Event('change')); })()");
        await Task.Delay(3000);

        phases.Add(await MeasureAsync(page, "유휴", animated: false, () => Task.Delay(PhaseMs)));

        (double X, double Y) saturn = page.Locate("saturn");
        phases.Add(await MeasureAsync(page, "호버(확대 구체)", animated: false, async () =>
        {
            for (int i = 0; i < PhaseMs / 90; i++)
            {
                // 토성 위에 잠시 머물다 빈 곳으로 나가기를 되풀이한다.
                await page.MouseAsync("mouseMoved", i % 12 < 9 ? (saturn.X + (i % 3), saturn.Y) : (5, 400));
                await Task.Delay(90);
            }
        }));
        await page.MouseAsync("mouseMoved", (5, 400));

        await page.ChooseAsync("speed", "1개월/초");
        await page.ClickAsync("#play");
        await Task.Delay(500);
        phases.Add(await MeasureAsync(page, "재생 1개월/초", animated: true, () => Task.Delay(PhaseMs)));
        await page.CaptureAsync("perf-play");

        // 큰 행성: 선형에서 토성을 화면 높이의 절반 넘게 확대하고 천천히 돌린다.
        await page.ClickAsync("#now");
        await page.ClickAsync("#laws button:nth-child(1)");
        await page.ClickAsync("#presets button:nth-child(2)");
        await page.ChooseAsync("body-size", "300%");
        await Task.Delay(1000);
        for (int i = 0; i < 40 && page.Find("saturn") is { } at; i++)
        {
            await page.MouseAsync("mouseWheel", at, deltaY: -120);
            if (i % 4 == 3)
                await Task.Delay(130); // 새 위치가 돌아온 뒤 이어서 확대한다
            if (await page.EvalAsync("orcussolarsystemwallpapermachine.status().zoom > 6") == "True")
                break;
        }

        await page.ChooseAsync("speed", "1시간/초");
        await page.ClickAsync("#play");
        await Task.Delay(700);
        phases.Add(await MeasureAsync(page, "큰 행성 재생 1시간/초", animated: true, () => Task.Delay(PhaseMs)));
        await page.CaptureAsync("perf-large");
    }

    /// <param name="animated">계속 그리는 단계만 프레임 간격을 잰다. 유휴에서 재면 측정 자체가 프레임을 만든다.</param>
    private static async Task<Phase> MeasureAsync(PageDriver page, string name, bool animated, Func<Task> work)
    {
        int before = int.Parse(await page.EvalAsync("orcussolarsystemwallpapermachine.status().frames"), CultureInfo.InvariantCulture);
        long start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (animated)
            await page.EvalAsync("(() => { const times = window.frameTimes = []; const tick = t => { times.push(t); if (window.frameTimes === times) requestAnimationFrame(tick); }; requestAnimationFrame(tick); })()");
        await work();
        long end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        double[] gaps = animated
            ? JsonSerializer.Deserialize<double[]>(await page.EvalAsync("(() => { const t = window.frameTimes; window.frameTimes = null; return JSON.stringify(t.slice(1).map((v, i) => v - t[i])); })()"))!
            : [];
        Array.Sort(gaps);
        string status = await page.EvalAsync("JSON.stringify(orcussolarsystemwallpapermachine.status())");
        int frames = JsonDocument.Parse(status).RootElement.GetProperty("frames").GetInt32() - before;
        return new Phase(
            name, start, end, frames, Math.Round(frames * 1000.0 / (end - start), 1),
            gaps.Length == 0 ? 0 : Math.Round(gaps[(int)(gaps.Length * 0.95)], 1), gaps.Length == 0 ? 0 : Math.Round(gaps[^1], 1), status);
    }
}
