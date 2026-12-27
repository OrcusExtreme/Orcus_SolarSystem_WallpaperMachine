using System.Globalization;
using System.Text.Json;
using OrcusSolarSystemWallpaperMachine.Ipc;

namespace OrcusSolarSystemWallpaperMachine.Preview;

/// <summary>숨은 창에서 화면을 조작해 보는 점검. 화면 그림과 결과를 폴더에 남기고, 제한 시간이 지나면 실패로 끝낸다.</summary>
internal static class SelfTest
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <summary>일부러 읽지 못하게 막아 대체 무늬로 바뀌는지 보는 지도.</summary>
    private const string BlockedMap = "neptune.jpg";

    private sealed record Check(string Name, bool Ok, string Detail);

    /// <param name="webGl">false면 2D 대체 화면을 기대한다.</param>
    public static int Run(PreviewForm form, string outDir, bool webGl)
    {
        Directory.CreateDirectory(outDir);
        var checks = new List<Check>();
        PageDriver.Run(() => RunAsync(form, new PageDriver(form, outDir), webGl, checks), Limit, reason => checks.Add(new Check("실행", false, reason)));
        File.WriteAllText(Path.Combine(outDir, "self-test.json"), JsonSerializer.Serialize(checks, PageDriver.Json));
        return checks.Count > 0 && checks.TrueForAll(c => c.Ok) ? 0 : 1;
    }

    private static async Task RunAsync(PreviewForm form, PageDriver page, bool webGl, List<Check> checks)
    {
        void Add(string name, bool ok, string detail) => checks.Add(new Check(name, ok, detail));
        var problems = new List<string>();
        form.Session.ErrorReported += e => problems.Add($"{e.Code}: {e.Message}");
        form.Session.Rejected += code => problems.Add($"거부: {code}");

        double ms = await page.OpenAsync(async web =>
        {
            await web.CallDevToolsProtocolMethodAsync("Network.enable", "{}");
            await web.CallDevToolsProtocolMethodAsync("Network.setBlockedURLs", JsonSerializer.Serialize(new { urls = new[] { "*" + BlockedMap } }));
        });
        Add("첫 프레임", true, $"{ms.ToString("F0", CultureInfo.InvariantCulture)}ms");
        string timing = await page.EvalAsync("(() => { const n = performance.getEntriesByType('navigation')[0]; return Math.round(n.responseEnd) + 'ms, DOM ' + Math.round(n.domContentLoadedEventEnd) + 'ms, 파일 ' + performance.getEntriesByType('resource').length + '개'; })()");
        Add("가상 호스트 로드", true, $"문서 {timing}");

        await CheckLinearViewAsync(page, webGl, Add);
        await CheckCameraAsync(page, Add);
        await CheckLoupeAsync(page, webGl, Add);
        await CheckPresetsAsync(form, page, Add);
        await CheckPanelsAsync(form, page, Add);
        await CheckTimeAsync(form, page, Add);

        if (webGl)
        {
            JsonElement textures = JsonDocument.Parse(await page.EvalAsync("JSON.stringify(orcussolarsystemwallpapermachine.status().textures)")).RootElement;
            string failed = string.Join(',', textures.GetProperty("failed").EnumerateArray().Select(f => f.GetString()));
            int procedural = textures.GetProperty("procedural").GetInt32();
            Add("표면 지도와 대체 무늬", failed == BlockedMap && procedural > 0 && textures.GetProperty("loaded").GetInt32() >= 10, textures.GetRawText());
            await CheckMapFilesAsync(page, Add);
        }

        // 잠금 확인: 파일 주소와 외부 요청이 막혀야 한다.
        string blocked = await page.EvalAsync("""
            (() => { try { const f = document.createElement('div'); f['inner' + 'HTML'] = '<b>x</b>'; return 'allowed'; } catch (e) { return e.name; } })()
            """);
        Add("HTML 문자열 삽입 차단", blocked == "TypeError", blocked);
        problems.RemoveAll(p => p.StartsWith("CSP: require-trusted-types-for", StringComparison.Ordinal)); // 바로 위에서 일부러 일으킨 위반
        Add("화면 오류와 CSP 위반", problems.Count == 0, problems.Count == 0 ? "없음" : string.Join(" / ", problems.Take(10)));
    }

    /// <summary>화면에 나오지 않은 지도까지 포함해, 배포한 그림이 모두 이 페이지의 보안 정책 아래에서 읽히는지 본다.</summary>
    private static async Task CheckMapFilesAsync(PageDriver page, Action<string, bool, string> add)
    {
        string[] files = [.. new DirectoryInfo(Path.Combine(AppContext.BaseDirectory, "ui", "textures")).GetFiles().Select(f => f.Name).Where(n => n != BlockedMap)];
        await page.EvalAsync($$"""
            (() => {
              window.mapResults = [];
              for (const name of {{JsonSerializer.Serialize(files)}}) {
                const image = new Image();
                image.src = `textures/${name}`;
                image.decode().then(() => mapResults.push(`${name} ${image.width}`), () => mapResults.push(`${name} 0`));
              }
            })()
            """);
        string[] results = [];
        for (int i = 0; i < 20 && results.Length < files.Length; i++)
        {
            await Task.Delay(100);
            results = JsonSerializer.Deserialize<string[]>(await page.EvalAsync("JSON.stringify(mapResults)"))!;
        }

        string[] broken = [.. results.Where(r => r.EndsWith(" 0", StringComparison.Ordinal))];
        add("배포한 지도 읽기", files.Length >= 19 && results.Length == files.Length && broken.Length == 0, broken.Length == 0 ? $"{results.Length}/{files.Length}개" : string.Join(' ', broken));
    }

    /// <summary>기본 화면: 8행성 실제 선형, 상호 비율 크기.</summary>
    private static async Task CheckLinearViewAsync(PageDriver page, bool webGl, Action<string, bool, string> add)
    {
        // 같은 폴더로 다시 실행하면 지난 설정이 남아 있으므로 기본값을 눌러 맞춘다.
        await page.ClickAsync("#laws button:nth-child(1)");
        await page.ClickAsync("#modes button:nth-child(1)");
        await page.ClickAsync("#presets button:nth-child(2)");
        await Task.Delay(900);
        string renderer = await page.EvalAsync("orcussolarsystemwallpapermachine.status().renderer");
        add("그리는 방식", renderer == (webGl ? "webgl2" : "canvas2d"), renderer);
        string hud = await page.EvalAsync("document.getElementById('hud-distance').textContent + ' / ' + document.getElementById('hud-size').textContent");
        add("HUD 축척 문구", hud.Contains("실제 선형 · 1 AU = ") && hud.Contains("상호 비율 유지"), hud);
        await page.CaptureAsync("linear-planets8");

        (double X, double Y) sun = page.Locate("sun"), earth = page.Locate("earth"), neptune = page.Locate("neptune");
        double ratio = Distance(sun, neptune) / Distance(sun, earth);
        add("거리 비율", ratio is > 28.5 and < 31.5, $"해왕성/지구 {ratio.ToString("F2", CultureInfo.InvariantCulture)}배"); // 29.8~30.3AU ÷ 0.983~1.017AU, 화면 위치는 0.1px로 반올림

        // 태양 곁에 몰린 내행성은 목록에서 고른다.
        await page.ClickAtAsync(earth);
        await Task.Delay(200);
        string picker = await page.EvalAsync("document.getElementById('panel').hidden ? '' : document.getElementById('panel').textContent");
        add("겹친 내행성 목록", picker.StartsWith("겹친 천체", StringComparison.Ordinal) && picker.Contains("지구") && picker.Contains("금성"), picker);
        await page.CaptureAsync("linear-picker");
        await page.ClickAsync("#panel header button");

        await page.ClickAsync("#layer-list label:nth-child(7) input");
        await Task.Delay(300);
        await page.CaptureAsync("linear-true-sun");
        await page.ClickAsync("#layer-list label:nth-child(7) input");

        await page.ChooseAsync("body-size", "실제 1×");
        await Task.Delay(300);
        string exact = await page.EvalAsync("document.getElementById('hud-size').textContent");
        add("실제 1배 점 모드", exact.Contains("실제 1×"), exact);
        await page.CaptureAsync("linear-exact");
        await page.ChooseAsync("body-size", "100%");
        await Task.Delay(200);
    }

    private static async Task CheckCameraAsync(PageDriver page, Action<string, bool, string> add)
    {
        (double X, double Y) before = page.Locate("jupiter"), cursor = (Math.Round(before.X), Math.Round(before.Y)); // 마우스 좌표는 정수다
        for (int i = 0; i < 12; i++)
            await page.MouseAsync("mouseWheel", cursor, deltaY: -120);
        await Task.Delay(300);
        (double X, double Y) after = page.Locate("jupiter");
        double zoom = await ZoomAsync(page);
        // 커서 밑의 점은 그대로이고 커서에서 떨어진 만큼만 배율대로 벌어진다. 위치는 0.1px로 반올림돼 온다.
        double drift = Distance(after, (cursor.X + ((before.X - cursor.X) * zoom), cursor.Y + ((before.Y - cursor.Y) * zoom)));
        add("휠 확대", zoom > 5 && drift < 0.1 * zoom, $"{zoom.ToString("F1", CultureInfo.InvariantCulture)}배, 계산과 어긋남 {drift.ToString("F2", CultureInfo.InvariantCulture)}px");
        await page.CaptureAsync("linear-zoom-jupiter");

        // 천체 위에서 시작해 끌어도 선택되지 않아야 한다.
        (double X, double Y) target = (after.X - 160, after.Y + 90);
        await page.MouseAsync("mousePressed", after);
        for (int i = 1; i <= 8; i++)
            await page.MouseAsync("mouseMoved", (after.X - (20 * i), after.Y + (11.25 * i)), held: true);
        await page.MouseAsync("mouseReleased", target);
        await Task.Delay(300);
        double miss = Distance(page.Locate("jupiter"), target);
        bool closed = await page.EvalAsync("document.getElementById('panel').hidden") == "True";
        add("끌어서 이동", miss < 1.5 && closed, $"어긋남 {miss.ToString("F2", CultureInfo.InvariantCulture)}px, 패널 {(closed ? "닫힘" : "열림")}");

        await page.ClickAsync("#zoom-fit");
        await Task.Delay(900);
        add("맞춤", await ZoomAsync(page) == 1 && Distance(page.Locate("jupiter"), before) < 1.5, $"{await ZoomAsync(page)}배");

        await page.ClickAsync("#laws + button");
        await Task.Delay(900);
        string inner = await page.EvalAsync("document.getElementById('hud-distance').textContent + ' ' + document.querySelector('#presets button').getAttribute('aria-pressed')");
        add("내태양계 선형", inner.Contains("실제 선형") && inner.EndsWith("true", StringComparison.Ordinal) && page.Find("jupiter") is null, inner);
        await page.CaptureAsync("linear-inner");
    }

    /// <summary>확대 구체. 토성은 작아 선형 8행성에서, 나머지는 각자 보이는 화면에서 본다.</summary>
    private static async Task CheckLoupeAsync(PageDriver page, bool webGl, Action<string, bool, string> add)
    {
        foreach ((int preset, string id) in new[] { (1, "earth"), (1, "moon"), (1, "mars"), (2, "jupiter"), (2, "saturn"), (2, "uranus"), (2, "neptune"), (3, "pluto"), (3, "orcus") })
        {
            await page.ClickAsync($"#presets button:nth-child({preset})");
            await page.MouseAsync("mouseMoved", (3, 300));
            await Task.Delay(750);
            await page.MouseAsync("mouseMoved", page.Locate(id));
            await Task.Delay(webGl ? 550 : 250);
            // 확대 그림이 비었거나 한 가지 색이면 색의 수가 적다.
            string found = await page.EvalAsync("""
                (() => {
                  const c = document.querySelector('#tooltip:not([hidden]) .loupe');
                  if (!c) return '0';
                  const d = c.getContext('2d').getImageData(0, 0, c.width, c.height).data, colors = new Set();
                  for (let i = 0; i < d.length; i += 4) if (d[i + 3] > 200) colors.add(d[i] << 16 | d[i + 1] << 8 | d[i + 2]);
                  return colors.size + ' ' + document.querySelector('#tooltip strong').textContent + ' · ' + document.querySelector('#tooltip .caption').textContent;
                })()
                """);
            add($"확대 구체 {id}", int.Parse(found.Split(' ')[0], CultureInfo.InvariantCulture) > 100, $"색 {found}");
            await page.CaptureAsync($"loupe-{id}");
        }

        await page.MouseAsync("mouseMoved", (3, 300));
    }

    private static async Task CheckPresetsAsync(PreviewForm form, PageDriver page, Action<string, bool, string> add)
    {
        await page.ClickAsync("#laws button:nth-child(2)");
        foreach ((int preset, string presetId, int bodies) in new[] { (1, "inner", 6), (2, "planets8", 10), (3, "kuiper", 18), (4, "deep", 18) })
        {
            foreach ((int mode, string modeId) in new[] { (1, "topdown"), (2, "tilt") })
            {
                await page.ClickAsync($"#presets button:nth-child({preset})");
                await page.ClickAsync($"#modes button:nth-child({mode})");
                await Task.Delay(850);
                await page.CaptureAsync($"{presetId}-{modeId}");
                string[] ids = [.. form.Session.HitRegions!.Regions.Select(r => r.Id)];
                int main = ids.Count(id => id != "moon");
                add($"가독성 압축 {presetId}/{modeId}", main >= bodies, $"천체 {main}개: {string.Join(',', ids)}");
            }
        }
    }

    private static async Task CheckPanelsAsync(PreviewForm form, PageDriver page, Action<string, bool, string> add)
    {
        // 카이퍼대에서 자료가 빈 천체의 툴팁과 패널
        await page.ClickAsync("#presets button:nth-child(3)");
        await Task.Delay(850);
        await page.MouseAsync("mouseMoved", page.Locate("orcus"));
        await Task.Delay(300);
        string tooltip = await page.EvalAsync("document.getElementById('tooltip').hidden ? '' : document.getElementById('tooltip').textContent");
        add("오르쿠스 툴팁", tooltip.Contains("오르쿠스") && tooltip.Contains("Orcus") && tooltip.Contains(" AU") && tooltip.Contains("크기 자료 미확인"), tooltip);
        await page.ClickAtAsync(page.Locate("orcus"));
        await Task.Delay(400);
        string panel = await page.EvalAsync("document.getElementById('panel').hidden ? '' : document.getElementById('panel').textContent");
        add("오르쿠스 패널", panel.Contains("반지름자료 미확인") && panel.Contains("질량자료 미확인") && panel.Contains("반트"), $"{panel.Length}자");
        await page.CaptureAsync("panel-orcus");

        await page.ChooseAsync("body-select", "목성");
        await Task.Delay(400);
        int moons = form.Session.HitRegions!.Regions.Count(r => r.Id is "io" or "europa" or "ganymede" or "callisto");
        add("목성 위성", moons == 4, $"{moons}개 표시");
        await page.CaptureAsync("panel-jupiter");
    }

    private static async Task CheckTimeAsync(PreviewForm form, PageDriver page, Action<string, bool, string> add)
    {
        // 시간 재생: 1년/초로 돌린 뒤 멈추면 화면 시각이 앞으로 가 있어야 한다.
        string before = await page.EvalAsync("document.getElementById('hud-date').textContent");
        await page.ChooseAsync("speed", "1년/초");
        await page.ClickAsync("#play");
        await Task.Delay(3000);
        await page.ClickAsync("#pause");
        await Task.Delay(700);
        string after = await page.EvalAsync("document.getElementById('hud-date').textContent + ' ' + document.getElementById('hud-mode').textContent");
        add(
            "시간 재생", int.Parse(after[..4], CultureInfo.InvariantCulture) - int.Parse(before[..4], CultureInfo.InvariantCulture) is >= 2 and <= 5 && after.EndsWith("SIM", StringComparison.Ordinal),
            $"{before} → {after}");
        await page.CaptureAsync("after-play");

        // 연도 슬라이더로 범위 끝까지 이동
        await page.EvalAsync("(() => { const y = document.getElementById('year'); y.value = '1900'; y.dispatchEvent(new Event('input')); y.dispatchEvent(new Event('change')); })()");
        await Task.Delay(900);
        string start = await page.EvalAsync("document.getElementById('hud-date').textContent");
        add("1900년으로 이동", start.StartsWith("1900-01-01", StringComparison.Ordinal) && form.Session.HitRegions!.Regions.Count >= 17, start);
        await page.ClickAsync("#now");
        await Task.Delay(300);
    }

    private static async Task<double> ZoomAsync(PageDriver page) =>
        Math.Round(double.Parse(await page.EvalAsync("orcussolarsystemwallpapermachine.status().zoom"), CultureInfo.InvariantCulture), 9);

    private static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt(((a.X - b.X) * (a.X - b.X)) + ((a.Y - b.Y) * (a.Y - b.Y)));
}
