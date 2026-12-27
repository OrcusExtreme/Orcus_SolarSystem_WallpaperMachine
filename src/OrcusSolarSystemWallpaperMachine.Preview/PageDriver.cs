using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using OrcusSolarSystemWallpaperMachine.Ipc;

namespace OrcusSolarSystemWallpaperMachine.Preview;

/// <summary>
/// 창을 보여 주지 않고 실제 WebView2 화면을 조작한다(자동 점검, 성능 측정). 입력은 이 WebView 안에만 넣는다(전역 입력 아님).
/// </summary>
internal sealed class PageDriver(PreviewForm form, string outDir)
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private double _dpr = 1;

    private CoreWebView2 Web => form.Web!;

    /// <summary>메시지 루프 위에서 작업을 끝까지 실행한다. 제한 시간이 지나거나 예외가 나면 <paramref name="failed"/>를 부르고 끝낸다.</summary>
    public static void Run(Func<Task> work, TimeSpan limit, Action<string> failed)
    {
        var context = new ApplicationContext();
        using var timeout = new System.Windows.Forms.Timer { Interval = (int)limit.TotalMilliseconds };
        timeout.Tick += (_, _) =>
        {
            failed($"{limit.TotalSeconds}초를 넘김");
            context.ExitThread();
        };
        timeout.Start();
        // 메시지 루프가 돈 뒤에 시작해야 WebView2의 비동기 호출이 이 스레드로 돌아온다.
        using var start = new System.Windows.Forms.Timer { Interval = 1 };
        start.Tick += async (_, _) =>
        {
            start.Stop();
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                failed($"{ex.GetType().Name}: {ex.Message}");
            }

            context.ExitThread();
        };
        start.Start();
        Application.Run(context);
    }

    /// <summary>화면을 열고 첫 프레임까지 기다린다.</summary>
    /// <param name="opened">WebView가 생기고 페이지를 열기 직전에 한 번 부른다.</param>
    /// <returns>첫 프레임까지 걸린 시간 [ms].</returns>
    public async Task<double> OpenAsync(Func<CoreWebView2, Task>? opened = null)
    {
        var firstFrame = new TaskCompletionSource<double>();
        form.Session.FirstFrame += f => firstFrame.TrySetResult(f.MsSinceNavigation);
        await form.StartAsync(opened);
        double ms = await firstFrame.Task.WaitAsync(TimeSpan.FromSeconds(20));
        _dpr = double.Parse(await EvalAsync("window.devicePixelRatio"), CultureInfo.InvariantCulture);
        return ms;
    }

    public async Task<string> EvalAsync(string script) => JsonSerializer.Deserialize<JsonElement>(await Web.ExecuteScriptAsync(script)).ToString();

    public async Task CaptureAsync(string name)
    {
        await using FileStream file = File.Create(Path.Combine(outDir, $"{name}.png"));
        await Web.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, file);
    }

    public Task ClickAsync(string selector) => EvalAsync($"document.querySelector({JsonSerializer.Serialize(selector)}).click()");

    /// <summary>선택 상자의 항목을 보이는 글자로 고른다.</summary>
    public Task ChooseAsync(string id, string text) => EvalAsync(
        $"(() => {{ const s = document.getElementById('{id}'); s.value = [...s.options].find(o => o.textContent.startsWith({JsonSerializer.Serialize(text)})).value; s.dispatchEvent(new Event('change')); }})()");

    /// <summary>화면에 있는 천체의 위치 [CSS px]. 없으면 null.</summary>
    public (double X, double Y)? Find(string id) =>
        form.Session.HitRegions?.Regions.FirstOrDefault(r => r.Id == id) is { } region ? (region.Cx / _dpr, region.Cy / _dpr) : null;

    public (double X, double Y) Locate(string id) => Find(id) ?? throw new InvalidOperationException($"화면에 {id}가 없다.");

    /// <param name="type">CDP Input.dispatchMouseEvent의 mouseMoved, mousePressed, mouseReleased, mouseWheel.</param>
    /// <param name="held">누른 채 움직이는 중인가.</param>
    public Task MouseAsync(string type, (double X, double Y) at, double deltaY = 0, bool held = false)
    {
        bool button = held || type is "mousePressed" or "mouseReleased";
        return Web.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new
        {
            type, x = at.X, y = at.Y, button = button ? "left" : "none", buttons = held || type == "mousePressed" ? 1 : 0,
            clickCount = type is "mousePressed" or "mouseReleased" ? 1 : 0, deltaX = 0, deltaY,
        }));
    }

    public async Task ClickAtAsync((double X, double Y) at)
    {
        await MouseAsync("mousePressed", at);
        await MouseAsync("mouseReleased", at);
    }
}
