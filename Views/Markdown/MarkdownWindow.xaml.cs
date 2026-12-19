using System;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Pages.Tools;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views.Markdown;

/// <summary>
/// Markdown 写作的独立窗口：侧边栏点一下或右键 .md 文件直接进来，不必先打开主界面。
/// 页面本身仍是 <see cref="MarkdownToolPage"/>，主窗口里的那个入口照旧可用。
/// 2026-11-28 起标题显示当前文件与未保存标记，关闭前会问一句。
/// </summary>
public sealed partial class MarkdownWindow : Window
{
    private static MarkdownWindow? _instance;

    private AppWindow? _appWindow;
    private MarkdownToolPage? _page;
    private bool _allowClose;

    private MarkdownWindow()
    {
        InitializeComponent();
        Configure();
    }

    /// <summary>侧边栏调用：不带文件，直接开一个空白写作窗口。</summary>
    public static void Show() => ShowCore(null);

    /// <summary>右键菜单调用：打开并导入指定文件。</summary>
    public static void Show(string path) => ShowCore(path);

    private static void ShowCore(string? path)
    {
        try
        {
            _instance ??= new MarkdownWindow();
            _instance.Activate();

            if (!string.IsNullOrEmpty(path)) _instance.Load(path!);
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "打开 Markdown 窗口");
        }
    }

    public static void CloseForExit()
    {
        var window = _instance;
        _instance = null;
        try { window?.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MarkdownWindow", "Views/Markdown/MarkdownWindow.xaml.cs:58", __ex); }
    }

    private void Configure()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));

            ModernWindow.ApplyTitleBar(this, TitleBarHost, Root);
            ThemeHost.Apply(Root);
            BackdropHost.Apply(this, Root, App.Settings.Current.Backdrop);

            _page = new MarkdownToolPage(embedded: true);
            _page.DocumentStateChanged += UpdateTitle;
            HostRoot.Children.Add(_page);

            UpdateTitle();

            SizeToDefault();
            CenterOnScreen();

            _appWindow.Closing += OnClosing;

            Closed += (_, _) =>
            {
                if (_page is not null) _page.DocumentStateChanged -= UpdateTitle;
                _page?.CloseWebView();
                _page = null;
                _instance = null;
            };

            AppLog.Step("markdown", "Markdown 窗口已打开");
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "Markdown 窗口初始化");
        }
    }

    private void UpdateTitle()
    {
        var name = _page?.DocumentName ?? "未命名";
        var dirty = _page?.HasUnsavedChanges == true ? " •" : "";
        var title = $"{name}{dirty} — Markdown 工具";

        if (TitleText is not null) TitleText.Text = title;
        if (_appWindow is not null) _appWindow.Title = title;
    }

    /// <summary>有未保存内容时先拦下关闭，保存或放弃之后才真的关。</summary>
    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose || _page?.HasUnsavedChanges != true)
        {
            // 真正的关闭在 Closed 之前就会拆掉视觉树，计时器必须先停，
            // 否则 320ms 的着色回调会落到已经释放的 RichEdit 文档上。
            _page?.SuspendPainting();
            return;
        }

        args.Cancel = true;
        _ = ConfirmAndCloseAsync();
    }

    private async Task ConfirmAndCloseAsync()
    {
        if (_page is null) return;

        if (!await _page.ConfirmDiscardAsync())
        {
            _page.ResumePainting();
            return;
        }

        _page.SuspendPainting();
        _allowClose = true;
        Close();
    }

    // 按 DIP 定尺寸：默认 1080x780 DIP 保证分栏后两侧都有足够的写作宽度，
    // 直接给物理像素的话 125% 缩放下只剩 944 DIP，命令栏会把末尾按钮挤进 ⋯。
    private void SizeToDefault()
    {
        if (_appWindow is null) return;

        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var work = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary).WorkArea;

            var width = (int)Math.Min(1080 * scale, work.Width * 0.94);
            var height = (int)Math.Min(780 * scale, work.Height * 0.94);
            _appWindow.Resize(new SizeInt32(width, height));
        }
        catch
        {
            _appWindow.Resize(new SizeInt32(1180, 800));
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private void CenterOnScreen()
    {
        if (_appWindow is null) return;

        try
        {
            var area = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary);
            var work = area.WorkArea;
            var size = _appWindow.Size;

            _appWindow.Move(new PointInt32(
                work.X + Math.Max(0, (work.Width - size.Width) / 2),
                work.Y + Math.Max(0, (work.Height - size.Height) / 2)));
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MarkdownWindow", "Views/Markdown/MarkdownWindow.xaml.cs:178", __ex); }
    }

    private void Load(string path)
    {
        if (_page is null) return;
        _ = _page.OpenFileAsync(path);
    }
}