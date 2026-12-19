using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views.Markdown;

/// <summary>
/// 新版写作窗口（2026-12-05）：编辑器本体是 Typedown 的网页前端（<c>WebTools/typedown</c>，
/// MIT，版权归原作者），标题栏、命令栏、菜单与文件对话框全部原生。
///
/// <para>
/// 与 <see cref="MarkdownWindow"/> 并存，不替换旧窗口 —— 旧窗口是 RichEditBox 那套自研实现，
/// 这里出问题时用户仍有一条能用的路。入口在 Markdown 工具页的溢出菜单里。
/// </para>
///
/// <para>
/// ⚠️ 前端讲的消息协议见 <see cref="TypedownBridge"/>；本类只负责窗口、文件与导出，
/// 具体的 RPC 应答全在桥上，别在这儿另开一套解析。
/// </para>
/// </summary>
public sealed partial class TypedownWindow : Window
{
    /// <summary>本地目录映射出来的虚拟域名，和内置网页工具（csh.tools）分开，避免路径串味。</summary>
    private const string VirtualHost = "csh.typedown";

    private static TypedownWindow? _instance;

    private AppWindow? _appWindow;
    private WebView2? _web;
    private TypedownBridge? _bridge;

    private string? _filePath;

    /// <summary>编辑器还没起来之前先攒着，<see cref="OnEditorReady"/> 里再灌进去。</summary>
    private string? _pendingText;
    private string? _pendingPath;

    private bool _allowClose;
    private bool _exporting;
    private DispatcherQueueTimer? _statusTimer;
    private TypedownWindow()
    {
        InitializeComponent();
        Configure();
    }

    /// <summary>不带内容：开一个空白窗口。</summary>
    public static void Show() => ShowCore(null, null);

    /// <summary>带内容：从旧编辑器或右键菜单过来，把当前文本接住。</summary>
    public static void Show(string? text, string? path = null) => ShowCore(text, path);

    private static void ShowCore(string? text, string? path)
    {
        try
        {
            _instance ??= new TypedownWindow();
            _instance.Activate();
            _instance.Adopt(text, path);
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "打开新版写作窗口");
        }
    }

    public static void CloseForExit()
    {
        var window = _instance;
        _instance = null;
        try { window?.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TypedownWindow", "Views/Markdown/TypedownWindow.xaml.cs:86", __ex); }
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

            // 编辑器在网页里，主题得自己推过去。
            Root.ActualThemeChanged += (_, _) => _bridge?.PushTheme();

            SizeToDefault();
            CenterOnScreen();

            _appWindow.Closing += OnClosing;

            // 网页里接到的是文件路径，宿主负责打开 —— 与旧写作窗的手感一致。
            Root.AllowDrop = true;
            Root.DragOver += Root_DragOver;
            Root.Drop += Root_Drop;

            Closed += (_, _) =>
            {
                CloseWeb("窗口关闭");
                _instance = null;
            };

            _ = StartAsync();
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "新版写作窗口初始化");
        }
    }

    /// <summary>第一次打开时编辑器还没就绪，先把内容记下；已经就绪就直接灌。</summary>
    private void Adopt(string? text, string? path)
    {
        if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(path)) return;

        if (_bridge?.IsReady == true)
        {
            if (!string.IsNullOrEmpty(text))
            {
                _bridge.PushDocument(text!, path);
                _filePath = path;
            }
            else
            {
                _ = OpenPathAsync(path!);
            }

            UpdateTitle();
            return;
        }

        _pendingText = text;
        _pendingPath = path;
    }

    private async Task StartAsync()
    {
        try
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "WebTools", "typedown");
            if (!File.Exists(Path.Combine(folder, "index.html")))
            {
                AppLog.Warn("markdown", "新版编辑器资源缺失：" + folder);
                return;
            }

            var web = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                DefaultBackgroundColor = Colors.Transparent,
            };
            Host.Children.Add(web);
            _web = web;

            var environment = await App.WebRuntime.GetEnvironmentAsync();
            await web.EnsureCoreWebView2Async(environment);

            // 初始化期间窗口可能已经关了
            if (!ReferenceEquals(_web, web) || web.CoreWebView2 is null) return;

            var core = web.CoreWebView2;

            // ⚠️ 本地 html 不能用 file://（同源策略拦 fetch），统一映射成 https 虚拟主机。
            core.SetVirtualHostNameToFolderMapping(
                VirtualHost,
                folder,
                CoreWebView2HostResourceAccessKind.Allow);

            _bridge = new TypedownBridge(core, IsDarkNow);
            _bridge.BecameReady += OnEditorReady;
            _bridge.TextChanged += OnTextChanged;
            _bridge.OpenUriRequested += uri => _ = Windows.System.Launcher.LaunchUriAsync(new Uri(uri));
            _bridge.SaveRequested += () => _ = SaveAsync(false);

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += async (_, args) =>
            {
                if (!args.IsSuccess)
                {
                    AppLog.Warn("markdown", $"新版编辑器加载失败：{args.WebErrorStatus}");
                    return;
                }

                // Ctrl+S 在前端没有处理，注入一个监听转成宿主消息（2026-12-05）。
                try
                {
                    await core.ExecuteScriptAsync(@"
document.addEventListener('keydown', function (e) {
  if ((e.ctrlKey || e.metaKey) && (e.key === 's' || e.key === 'S')) {
    e.preventDefault();
    window.chrome.webview.postMessage(JSON.stringify({ type: 'message', name: 'SaveRequested', body: null }));
  }
}, true);");
                }
                catch (Exception ex)
                {
                    AppLog.Warn("markdown", "注入保存快捷键失败：" + ex.Message);
                }
            };
            core.ProcessFailed += (_, args) =>
                AppLog.Warn("markdown", $"编辑器内核异常：{args.ProcessFailedKind}");

            core.Navigate($"https://{VirtualHost}/index.html");
            AppLog.Step("markdown", "新版编辑器已导航");
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "初始化新版编辑器");
        }
    }

    private void OnEditorReady()
    {
        _bridge?.PushTheme();

        if (!string.IsNullOrEmpty(_pendingText))
        {
            _bridge?.PushDocument(_pendingText!, _pendingPath);
            _filePath = _pendingPath;
            _pendingText = null;
            _pendingPath = null;
        }
        else if (!string.IsNullOrEmpty(_pendingPath))
        {
            var path = _pendingPath;
            _pendingPath = null;
            _ = OpenPathAsync(path!);
        }

        UpdateTitle();
    }

    private void OnTextChanged()
    {
        UpdateTitle();

        // 行列统计走 300ms 节流：正文每次变更都会触发，逐字算没必要。
        if (_statusTimer is null)
        {
            _statusTimer = DispatcherQueue.CreateTimer();
            _statusTimer.Interval = TimeSpan.FromMilliseconds(300);
            _statusTimer.IsRepeating = false;
            _statusTimer.Tick += (_, _) => UpdateStatus();
        }

        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var raw = args.TryGetWebMessageAsString();
            if (!string.IsNullOrEmpty(raw)) _bridge?.Handle(raw);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "桥接消息解析失败：" + ex.Message);
        }
    }

    private bool IsDarkNow()
    {
        var theme = Root.ActualTheme;
        if (theme == ElementTheme.Dark) return true;
        if (theme == ElementTheme.Light) return false;
        return Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    // ── 文件 ────────────────────────────────────────────────────

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            };
            picker.FileTypeFilter.Add(".md");
            picker.FileTypeFilter.Add(".markdown");
            picker.FileTypeFilter.Add(".txt");
            WindowHandle.BindPicker(picker, Root);

            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            await OpenPathAsync(file.Path);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "选择文件失败：" + ex.Message);
        }
    }

    private async Task OpenPathAsync(string path)
    {
        if (_bridge is null) return;

        try
        {
            var text = await File.ReadAllTextAsync(path);
            _filePath = path;
            _bridge.PushDocument(text, path);
            UpdateTitle();
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "打开文件失败：" + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync(false);

    private async void SaveAs_Click(object sender, RoutedEventArgs e) => await SaveAsync(true);

    private async Task<bool> SaveAsync(bool saveAs)
    {
        if (_bridge is null) return false;

        var text = _bridge.Markdown;
        var target = _filePath;

        if (saveAs || string.IsNullOrEmpty(target))
        {
            try
            {
                var picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                    SuggestedFileName = string.IsNullOrEmpty(_filePath)
                        ? "未命名"
                        : Path.GetFileNameWithoutExtension(_filePath),
                };
                picker.FileTypeChoices.Add("Markdown 文档", new List<string> { ".md" });
                WindowHandle.BindPicker(picker, Root);

                var file = await picker.PickSaveFileAsync();
                if (file is null) return false;
                target = file.Path;
            }
            catch (Exception ex)
            {
                AppLog.Warn("markdown", "选择保存位置失败：" + ex.Message);
                return false;
            }
        }

        try
        {
            // 编辑器内部用 \n，存盘统一成 CRLF，别的编辑器打开才不会并成一行。
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
            await File.WriteAllTextAsync(target!, normalized);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "保存失败：" + ex.Message);
            return false;
        }

        _filePath = target;
        _bridge.ClearDirty();
        UpdateTitle();
        return true;
    }

    private async void OpenExternal_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_filePath) || !File.Exists(_filePath)) return;

        try
        {
            var file = await StorageFile.GetFileFromPathAsync(_filePath!);
            await Windows.System.Launcher.LaunchFileAsync(file);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "用默认程序打开失败：" + ex.Message);
        }
    }

    // ── 导出 ────────────────────────────────────────────────────

    private async void ExportHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge is null) return;

        try
        {
            var html = MarkdownExport.ToHtml(_bridge.Markdown, DocumentTitle);

            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = DocumentTitle,
            };
            picker.FileTypeChoices.Add("网页", new List<string> { ".html" });
            WindowHandle.BindPicker(picker, Root);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            await File.WriteAllTextAsync(file.Path, html);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "导出 HTML 失败：" + ex.Message);
        }
    }

    private async void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge is null || _exporting) return;
        _exporting = true;

        WebView2? renderer = null;
        try
        {
            var html = MarkdownExport.ToHtml(_bridge.Markdown, DocumentTitle);

            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = DocumentTitle,
            };
            picker.FileTypeChoices.Add("PDF 文档", new List<string> { ".pdf" });
            WindowHandle.BindPicker(picker, Root);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            PdfHost.Width = 820;
            PdfHost.Height = 1120;

            renderer = new WebView2 { Width = 820, Height = 1120, IsHitTestVisible = false };
            PdfHost.Children.Add(renderer);

            var environment = await App.WebRuntime.GetEnvironmentAsync();
            await renderer.EnsureCoreWebView2Async(environment);

            var loaded = new TaskCompletionSource();
            void OnNavigation(WebView2 _, CoreWebView2NavigationCompletedEventArgs args) => loaded.TrySetResult();

            renderer.NavigationCompleted += OnNavigation;
            renderer.NavigateToString(html);
            await loaded.Task;
            renderer.NavigationCompleted -= OnNavigation;

            var printed = renderer.CoreWebView2 is not null
                && await renderer.CoreWebView2.PrintToPdfAsync(file.Path, null);

            if (!printed) AppLog.Warn("markdown", "PDF 导出未完成");
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "导出 PDF 失败：" + ex.Message);
        }
        finally
        {
            if (renderer is not null)
            {
                try { PdfHost.Children.Remove(renderer); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TypedownWindow", "Views/Markdown/TypedownWindow.xaml.cs:481", __ex); }
                try { renderer.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TypedownWindow", "Views/Markdown/TypedownWindow.xaml.cs:482", __ex); }
            }

            PdfHost.Width = 0;
            PdfHost.Height = 0;
            _exporting = false;
        }
    }

    // ── 查找替换（浮层在宿主，匹配在编辑器） ────────────────────

    private void Find_Click(object sender, RoutedEventArgs e)
    {
        FindBar.Visibility = Visibility.Visible;
        FindBox.Focus(FocusState.Programmatic);
        FindBox.SelectAll();
        _bridge?.Send("SearchOpenChange", new { open = 1 });
    }

    private void FindClose_Click(object sender, RoutedEventArgs e)
    {
        FindBar.Visibility = Visibility.Collapsed;
        _bridge?.Send("SearchOpenChange", new { open = 0 });
        FocusEditor();
    }

    private void FindBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            StepSearch("next");
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Escape)
        {
            FindClose_Click(sender, e);
            e.Handled = true;
        }
    }

    private void FindNext_Click(object sender, RoutedEventArgs e) => StepSearch("next");

    private void FindPrev_Click(object sender, RoutedEventArgs e) => StepSearch("prev");

    private void StepSearch(string action)
    {
        if (_bridge is null) return;

        PushSearch();
        _bridge.Send("Find", new { action });
    }

    /// <summary>把查找词与选项推给编辑器。选项先固定为默认：区分大小写 / 整词 / 正则都不开。</summary>
    private void PushSearch()
    {
        _bridge?.Send("Search", new
        {
            value = FindBox.Text,
            opt = new
            {
                searchIsCaseSensitive = false,
                searchIsWholeWord = false,
                searchIsRegexp = false,
            },
        });
    }

    private void Replace_Click(object sender, RoutedEventArgs e) => DoReplace(true);

    private void ReplaceAll_Click(object sender, RoutedEventArgs e) => DoReplace(false);

    private void DoReplace(bool single)
    {
        if (_bridge is null || string.IsNullOrEmpty(FindBox.Text)) return;

        _bridge.Send("Replace", new
        {
            searchValue = FindBox.Text,
            value = ReplaceBox.Text,
            opt = new
            {
                isSingle = single,
                searchIsCaseSensitive = false,
                searchIsWholeWord = false,
                searchIsRegexp = false,
            },
        });
    }

    private void FocusEditor()
    {
        try
        {
            _web?.Focus(FocusState.Programmatic);
            _ = _web?.CoreWebView2?.ExecuteScriptAsync(
                "document.querySelector('.muya-editor')?.focus()");
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TypedownWindow", "Views/Markdown/TypedownWindow.xaml.cs:579", __ex); }
    }

    // ── 复制与导出文本 ──────────────────────────────────────────

    private void CopyPlain_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge is null) return;

        try
        {
            var package = new DataPackage();
            package.SetText(_bridge.Markdown);
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "复制纯文本失败：" + ex.Message);
        }
    }

    private async void ExportText_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge is null) return;

        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = DocumentTitle,
            };
            picker.FileTypeChoices.Add("纯文本", new List<string> { ".txt" });
            WindowHandle.BindPicker(picker, Root);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            await File.WriteAllTextAsync(file.Path, _bridge.Markdown);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "导出文本失败：" + ex.Message);
        }
    }

    // ── 视图模式（都由编辑器前端实现，宿主只发设置） ────────────

    private void SourceMode_Click(object sender, RoutedEventArgs e)
        => _bridge?.Send("SettingsChanged", new { sourceCode = SourceItem.IsChecked });

    private void FocusMode_Click(object sender, RoutedEventArgs e)
        => _bridge?.Send("SettingsChanged", new { focusMode = FocusItem.IsChecked });

    private void Typewriter_Click(object sender, RoutedEventArgs e)
        => _bridge?.Send("SettingsChanged", new { typewriter = TypewriterItem.IsChecked });

    private void FullScreen_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _appWindow?.SetPresenter(FullScreenItem.IsChecked
                ? AppWindowPresenterKind.FullScreen
                : AppWindowPresenterKind.Default);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "切换全屏失败：" + ex.Message);
        }
    }

    // ── 拖放打开 ────────────────────────────────────────────────

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "打开";
    }

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            var file = items.FirstOrDefault();
            if (file is not null && File.Exists(file.Path)) await OpenPathAsync(file.Path);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "拖放打开失败：" + ex.Message);
        }
    }

    // ── 窗口 ────────────────────────────────────────────────────

    private string DocumentTitle =>
        string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileNameWithoutExtension(_filePath);

    private void UpdateTitle()
    {
        var name = string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileName(_filePath);
        var dirty = _bridge?.IsDirty == true ? " •" : "";
        var title = $"{name}{dirty} — Markdown 文档";

        if (TitleText is not null) TitleText.Text = title;
        if (_appWindow is not null) _appWindow.Title = title;
        if (FileStatusText is not null)
        {
            FileStatusText.Text = name + (_bridge?.IsDirty == true ? " · 未保存" : "");
            ToolTipService.SetToolTip(FileStatusText, _filePath ?? "尚未保存到文件");
        }
    }

    private void UpdateStatus()
    {
        if (_bridge is null || StatusText is null) return;

        var text = _bridge.Markdown;
        var lines = text.Length == 0 ? 0 : text.Split('\n').Length;

        var chars = 0;
        foreach (var ch in text)
            if (!char.IsWhiteSpace(ch)) chars++;

        StatusText.Text = $"{lines} 行 · {chars} 字";
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose || _bridge?.IsDirty != true) return;

        args.Cancel = true;
        _ = ConfirmCloseAsync();
    }

    private async Task ConfirmCloseAsync()
    {
        var dialog = new ContentDialog
        {
            RequestedTheme = (Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            XamlRoot = Root.XamlRoot,
            Title = "尚未保存",
            Content = "文档有未保存的改动。",
            PrimaryButtonText = "保存",
            SecondaryButtonText = "不保存",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Primary,
        };

        var result = await dialog.ShowAsync();

        // 点「关闭」返回 None ＝ 撤销这次关闭，什么都不做。
        if (result == ContentDialogResult.None) return;

        if (result == ContentDialogResult.Primary && !await SaveAsync(false)) return;

        _allowClose = true;
        Close();
    }

    private void CloseWeb(string reason)
    {
        var web = _web;
        _web = null;
        _bridge = null;

        if (web is null) return;

        try { Host.Children.Remove(web); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TypedownWindow", "Views/Markdown/TypedownWindow.xaml.cs:751", __ex); }
        WebViewMemory.Close(web, $"新版编辑器（{reason}）");
    }

    // 按 DIP 定尺寸：默认 1080x780，与旧写作窗口一致。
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
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("TypedownWindow", "Views/Markdown/TypedownWindow.xaml.cs:793", __ex); }
    }
}
