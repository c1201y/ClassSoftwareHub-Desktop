using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views.Markdown;

/// <summary>
/// Markdown 演示播放：全屏只显示排版结果，供投影与教室大屏使用（2026-12-23 恢复旧版沉浸模式的用途）。
///
/// <para>
/// 页面由 Mica 前端的 <c>presentation.html</c> 承担：批注画笔、黑屏、激光笔、缩放、大纲与
/// 代码高亮都在页面内自理；宿主只负责全屏窗口、本地图片管道，以及收到页面
/// <c>presentation.exit</c>（Esc）后关闭窗口。
/// </para>
///
/// <para>
/// 演示内容由编辑器窗口向后端前端请求 <c>editor.presentationSnapshot</c> 得到，
/// 页面就绪（<c>presentation.ready</c>）后经 <c>presentation.load</c> 推入。
/// </para>
/// </summary>
public sealed partial class MicaPresentationWindow : Window
{
    private const string VirtualHost = "csh.mica";

    private static MicaPresentationWindow? _instance;

    private JsonElement _snapshot;
    private AppWindow? _appWindow;
    private WebView2? _web;
    private MicaBridge? _bridge;
    private bool _pageReady;

    private MicaPresentationWindow(JsonElement snapshot)
    {
        _snapshot = snapshot;
        InitializeComponent();
        Configure();
    }

    /// <summary>打开或复用演示窗口；已有窗口时直接换内容并重新激活。</summary>
    public static void Show(JsonElement snapshot)
    {
        try
        {
            if (_instance is { } existing)
            {
                existing._snapshot = snapshot;
                if (existing._pageReady) existing._bridge?.Send("presentation.load", snapshot);
                existing.Activate();
                return;
            }

            var window = new MicaPresentationWindow(snapshot);
            _instance = window;
            window.Activate();
            AppLog.Info("markdown", "演示播放已打开");
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "打开演示窗口失败");
        }
    }

    /// <summary>编辑器退出时一并关掉演示窗口。</summary>
    public static void CloseIfOpen()
    {
        var window = _instance;
        _instance = null;
        try { window?.Close(); }
        catch (Exception ex) { AppLog.Swallow("MicaPresentationWindow", "Views/Markdown/MicaPresentationWindow.xaml.cs", ex); }
    }

    private void Configure()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            _appWindow.Title = "Markdown 演示";
            _appWindow.SetPresenter(AppWindowPresenterKind.FullScreen);

            Closed += (_, _) =>
            {
                CloseWeb("窗口关闭");
                if (ReferenceEquals(_instance, this)) _instance = null;
                MicaEditorWindow.BringToFrontIfOpen();
            };

            _ = StartAsync();
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "初始化演示窗口");
            Close();
        }
    }

    private async Task StartAsync()
    {
        try
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "WebTools", "mica");
            if (!File.Exists(Path.Combine(folder, "presentation.html")))
            {
                AppLog.Warn("markdown", "演示页面资源缺失：" + folder);
                Close();
                return;
            }

            var web = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            web.DefaultBackgroundColor = Colors.Black;
            Root.Children.Add(web);
            LoadingPanel.Visibility = Visibility.Collapsed;
            _web = web;

            var environment = await App.WebRuntime.GetEnvironmentAsync();
            await web.EnsureCoreWebView2Async(environment);
            if (!ReferenceEquals(_web, web) || web.CoreWebView2 is null) return;

            var core = web.CoreWebView2;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost,
                folder,
                CoreWebView2HostResourceAccessKind.Allow);
            MicaImagePipe.Attach(core);

            _bridge = new MicaBridge(core);
            _bridge.PresentationReady += OnPresentationReady;
            _bridge.PresentationExitRequested += () => DispatcherQueue.TryEnqueue(Close);
            _bridge.PresentationError += message => DispatcherQueue.TryEnqueue(() => AppLog.Warn("markdown", "演示页面错误：" + message));

            core.WebMessageReceived += (_, args) =>
            {
                try
                {
                    var raw = args.WebMessageAsJson;
                    if (!string.IsNullOrEmpty(raw)) _bridge?.Handle(raw);
                }
                catch (Exception ex)
                {
                    AppLog.Warn("markdown", "演示消息接收失败：" + ex.Message);
                }
            };
            core.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess)
                {
                    AppLog.Warn("markdown", $"演示页面加载失败：{args.WebErrorStatus}");
                    DispatcherQueue.TryEnqueue(Close);
                    return;
                }
                web.Focus(FocusState.Programmatic);
            };
            core.ProcessFailed += (_, args) =>
                AppLog.Warn("markdown", $"演示内核异常：{args.ProcessFailedKind}｜Reason={args.Reason}｜ExitCode=0x{args.ExitCode:X}");

            core.Navigate($"https://{VirtualHost}/presentation.html");
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "初始化演示页面");
            DispatcherQueue.TryEnqueue(Close);
        }
    }

    private void OnPresentationReady()
    {
        _pageReady = true;
        _bridge?.Send("presentation.load", _snapshot);
    }

    private void CloseWeb(string reason)
    {
        var web = _web;
        _web = null;
        _bridge = null;

        if (web is null) return;

        try { Root.Children.Remove(web); }
        catch (Exception ex) { AppLog.Swallow("MicaPresentationWindow", "Views/Markdown/MicaPresentationWindow.xaml.cs", ex); }
        WebViewMemory.Close(web, $"Markdown 演示（{reason}）");
    }
}
