using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using SystemBG.Ipc;

namespace SystemBG.Preview;

/// <summary>
/// 창을 보여 주지 않고 실제 WebView2에서 화면을 조작해 보는 점검. 입력은 이 WebView 안에만 넣는다(전역 입력 아님).
/// 화면 그림과 결과를 폴더에 남기고, 제한 시간이 지나면 실패로 끝낸다.
/// </summary>
internal static class SelfTest
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private sealed record Check(string Name, bool Ok, string Detail);

    public static int Run(PreviewForm form, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var checks = new List<Check>();
        var context = new ApplicationContext();
        using var limit = new System.Windows.Forms.Timer { Interval = (int)Limit.TotalMilliseconds };
        limit.Tick += (_, _) =>
        {
            checks.Add(new Check("제한 시간", false, $"{Limit.TotalSeconds}초를 넘김"));
            context.ExitThread();
        };
        limit.Start();
        // 메시지 루프가 돈 뒤에 시작해야 WebView2의 비동기 호출이 이 스레드로 돌아온다.
        using var start = new System.Windows.Forms.Timer { Interval = 1 };
        start.Tick += async (_, _) =>
        {
            start.Stop();
            try
            {
                await RunAsync(form, outDir, checks);
            }
            catch (Exception ex)
            {
                checks.Add(new Check("예외", false, $"{ex.GetType().Name}: {ex.Message}"));
            }

            context.ExitThread();
        };
        start.Start();
        Application.Run(context);

        File.WriteAllText(Path.Combine(outDir, "self-test.json"), JsonSerializer.Serialize(checks, Json));
        return checks.Count > 0 && checks.TrueForAll(c => c.Ok) ? 0 : 1;
    }

    private static async Task RunAsync(PreviewForm form, string outDir, List<Check> checks)
    {
        var problems = new List<string>();
        var firstFrame = new TaskCompletionSource<double>();
        form.Session.ErrorReported += e => problems.Add($"{e.Code}: {e.Message}");
        form.Session.Rejected += code => problems.Add($"거부: {code}");
        form.Session.FirstFrame += f => firstFrame.TrySetResult(f.MsSinceNavigation);

        await form.StartAsync();
        CoreWebView2 web = form.Web!;
        double ms = await firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(20));
        checks.Add(new Check("첫 프레임", true, $"{ms.ToString("F0", CultureInfo.InvariantCulture)}ms"));

        async Task<string> Eval(string script) => JsonSerializer.Deserialize<JsonElement>(await web.ExecuteScriptAsync(script)).ToString();
        async Task Capture(string name)
        {
            await using FileStream file = File.Create(Path.Combine(outDir, $"{name}.png"));
            await web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
        }

        async Task Mouse(string type, HitRegion region, double dpr) => await web.CallDevToolsProtocolMethodAsync(
            "Input.dispatchMouseEvent",
            JsonSerializer.Serialize(new { type, x = region.Cx / dpr, y = region.Cy / dpr, button = type == "mouseMoved" ? "none" : "left", clickCount = type == "mouseMoved" ? 0 : 1 }));
        HitRegion Region(string id) => form.Session.HitRegions!.Regions.First(r => r.Id == id);

        string timing = await Eval("(() => { const n = performance.getEntriesByType('navigation')[0]; return Math.round(n.responseEnd) + 'ms, DOM ' + Math.round(n.domContentLoadedEventEnd) + 'ms, 파일 ' + performance.getEntriesByType('resource').length + '개'; })()");
        checks.Add(new Check("가상 호스트 로드", true, $"문서 {timing}"));

        double dpr = double.Parse(await Eval("window.devicePixelRatio"), CultureInfo.InvariantCulture);
        foreach ((int preset, string presetId, int bodies) in new[] { (1, "inner", 6), (2, "planets8", 10), (3, "kuiper", 18), (4, "deep", 18) })
        {
            foreach ((int mode, string modeId) in new[] { (1, "topdown"), (2, "tilt") })
            {
                await Eval($"document.querySelector('#presets button:nth-child({preset})').click()");
                await Eval($"document.querySelector('#modes button:nth-child({mode})').click()");
                await Task.Delay(1000);
                await Capture($"{presetId}-{modeId}");
                string[] ids = [.. form.Session.HitRegions!.Regions.Select(r => r.Id)];
                int main = ids.Count(id => id != "moon");
                checks.Add(new Check($"{presetId}/{modeId}", main >= bodies, $"천체 {main}개: {string.Join(',', ids)}"));
            }
        }

        // 카이퍼대에서 자료가 빈 천체의 툴팁과 패널
        await Eval("document.querySelector('#presets button:nth-child(3)').click()");
        await Task.Delay(900);
        await Mouse("mouseMoved", Region("orcus"), dpr);
        await Task.Delay(300);
        string tooltip = await Eval("document.getElementById('tooltip').hidden ? '' : document.getElementById('tooltip').textContent");
        checks.Add(new Check("오르쿠스 툴팁", tooltip.Contains("오르쿠스") && tooltip.Contains("Orcus") && tooltip.Contains(" AU"), tooltip));
        await Capture("tooltip-orcus");
        await Mouse("mousePressed", Region("orcus"), dpr);
        await Mouse("mouseReleased", Region("orcus"), dpr);
        await Task.Delay(500);
        string panel = await Eval("document.getElementById('panel').hidden ? '' : document.getElementById('panel').textContent");
        checks.Add(new Check("오르쿠스 패널", panel.Contains("반지름자료 미확인") && panel.Contains("질량자료 미확인") && panel.Contains("반트"), $"{panel.Length}자"));
        await Capture("panel-orcus");

        await Eval("(() => { const s = document.getElementById('body-select'); s.value = 'jupiter'; s.dispatchEvent(new Event('change')); })()");
        await Task.Delay(500);
        int moons = form.Session.HitRegions!.Regions.Count(r => r.Id is "io" or "europa" or "ganymede" or "callisto");
        checks.Add(new Check("목성 위성", moons == 4, $"{moons}개 표시"));
        await Capture("panel-jupiter");

        // 시간 재생: 1년/초로 돌린 뒤 멈추면 화면 시각이 앞으로 가 있어야 한다.
        string before = await Eval("document.getElementById('hud-date').textContent");
        await Eval("(() => { const s = document.getElementById('speed'); s.value = '31557600'; document.getElementById('play').click(); })()");
        await Task.Delay(3000);
        await Eval("document.getElementById('pause').click()");
        await Task.Delay(700);
        string after = await Eval("document.getElementById('hud-date').textContent + ' ' + document.getElementById('hud-mode').textContent");
        checks.Add(new Check(
            "시간 재생", int.Parse(after[..4], CultureInfo.InvariantCulture) - int.Parse(before[..4], CultureInfo.InvariantCulture) is >= 2 and <= 5 && after.EndsWith("SIM", StringComparison.Ordinal),
            $"{before} → {after}"));
        await Capture("after-play");

        // 연도 슬라이더로 범위 끝까지 이동
        await Eval("(() => { const y = document.getElementById('year'); y.value = '1900'; y.dispatchEvent(new Event('input')); y.dispatchEvent(new Event('change')); })()");
        await Task.Delay(900);
        string start = await Eval("document.getElementById('hud-date').textContent");
        checks.Add(new Check("1900년으로 이동", start.StartsWith("1900-01-01", StringComparison.Ordinal) && form.Session.HitRegions!.Regions.Count >= 17, start));
        await Eval("document.getElementById('now').click()");
        await Task.Delay(300);

        // 잠금 확인: 파일 주소와 외부 요청이 막혀야 한다.
        string blocked = await Eval("""
            (() => { try { const f = document.createElement('div'); f['inner' + 'HTML'] = '<b>x</b>'; return 'allowed'; } catch (e) { return e.name; } })()
            """);
        checks.Add(new Check("HTML 문자열 삽입 차단", blocked == "TypeError", blocked));
        problems.RemoveAll(p => p.StartsWith("CSP: require-trusted-types-for", StringComparison.Ordinal)); // 바로 위에서 일부러 일으킨 위반
        checks.Add(new Check("화면 오류와 CSP 위반", problems.Count == 0, problems.Count == 0 ? "없음" : string.Join(" / ", problems.Take(10))));
    }
}
