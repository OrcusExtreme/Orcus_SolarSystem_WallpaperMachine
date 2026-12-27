using System.Drawing;
using Microsoft.Web.WebView2.Core;
using OrcusSolarSystemWallpaperMachine.Ipc;

namespace OrcusSolarSystemWallpaperMachine.Host;

/// <summary>잠근 설정으로 화면을 여는 WebView2(계획서 §8.5). 앱이 배포한 파일 말고는 아무것도 열지 않는다.</summary>
internal static class UiWebView
{
    private const string Origin = "https://" + UiMessageParser.Host + "/";

    /// <summary>브라우저 프로세스 하나. 옵션이 다르면 데이터 폴더를 같이 쓸 수 없다.</summary>
    public static Task<CoreWebView2Environment> CreateEnvironmentAsync(string userDataDir, bool webGl)
    {
        // 다른 창에 가려졌다고 잘못 판단해 그리기를 멈추지 않게 한다. 최소화 처리는 창이 직접 한다.
        var options = new CoreWebView2EnvironmentOptions("--disable-features=CalculateNativeWinOcclusion" + (webGl ? "" : " --disable-webgl --disable-webgl2"))
        {
            AreBrowserExtensionsEnabled = false,
            IsCustomCrashReportingEnabled = true,
        };
        return CoreWebView2Environment.CreateAsync(null, userDataDir, options);
    }

    /// <param name="uiDir">화면 파일이 있는 폴더.</param>
    /// <param name="page">이 WebView가 열 수 있는 유일한 페이지(예: layer.html).</param>
    public static async Task<CoreWebView2Controller> CreateControllerAsync(CoreWebView2Environment environment, nint window, string uiDir, string page)
    {
        CoreWebView2Controller controller = await environment.CreateCoreWebView2ControllerAsync(window);
        controller.DefaultBackgroundColor = Color.FromArgb(255, 5, 6, 10);

        CoreWebView2 web = controller.CoreWebView2;
        CoreWebView2Settings settings = web.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreHostObjectsAllowed = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsPinchZoomEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsBuiltInErrorPageEnabled = false;
        settings.IsReputationCheckingRequired = false;

        // file://을 쓰지 않는다. Deny는 다른 오리진이 이 폴더를 읽지 못하게 한다.
        web.SetVirtualHostNameToFolderMapping(UiMessageParser.Host, uiDir, CoreWebView2HostResourceAccessKind.Deny);
        web.NavigationStarting += (_, e) => e.Cancel = e.Uri != Origin + page;
        web.FrameNavigationStarting += (_, e) => e.Cancel = true;
        web.NewWindowRequested += (_, e) => e.Handled = true;
        web.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        web.DownloadStarting += (_, e) => e.Cancel = true;
        web.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        web.WebResourceRequested += (_, e) =>
        {
            if (!e.Request.Uri.StartsWith(Origin, StringComparison.Ordinal))
                e.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
        };
        return controller;
    }

    public static void Open(CoreWebView2Controller controller, string page) => controller.CoreWebView2.Navigate(Origin + page);
}
