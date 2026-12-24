using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.Json;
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
/// Markdown 编辑器（2026-12-22 起为唯一入口）：编辑器前端是 Mica 的 Milkdown 方案
/// （<c>WebTools/mica</c>，MIT，版权归 limiaowu/Mica 原作者），标题栏、命令栏、
/// 查找条、文件对话框与导出仍走原生。
///
/// <para>
/// 提供所见即所得、源码模式、表格/公式/图片、大纲与导出；Markdown 工具导航、侧边栏、
/// 托盘与文件关联都直接打开本窗口。旧版工作台 / Typedown / RichEditBox 写作窗已摘除。
/// </para>
///
/// <para>
/// ⛔ 消息协议见 <see cref="MicaBridge"/>：JSON-RPC 2.0，一律用 JSON 对象收发。
/// </para>
/// </summary>
public sealed partial class MicaEditorWindow : Window
{
    /// <summary>本地目录映射出来的虚拟域名；和 Typedown、网页工具分开。</summary>
    private const string VirtualHost = "csh.mica";

    private const string MissingWebViewMessage = "本功能依赖 Webview 实现，当前计算机缺少相关组件，故无法使用该功能";

    private static MicaEditorWindow? _instance;
    private static bool _missingDialogOpen;

    private AppWindow? _appWindow;
    private WebView2? _web;
    private MicaBridge? _bridge;

    /// <summary>用户认识的文档路径；未保存草稿时为 null。</summary>
    private string? _filePath;

    /// <summary>交给编辑器前端的路径（已保存文件为真实路径，草稿为临时路径），用于匹配 note.save。</summary>
    private string? _editorPath;
    private bool _isDraft;
    private string _session = "";

    private string? _pendingText;
    private string? _pendingPath;
    private bool _webReady;

    private string _latestBody = "";
    private bool _dirty;
    private bool _allowClose;
    private bool _exporting;

    private MicaStats? _stats;
    private double _zoom = 1.0;
    private readonly List<MicaOutlineItem> _outline = new();
    private int _activeHeading;
    private int _configPushToken;
    private bool _isFullscreen;

    private MicaEditorWindow()
    {
        InitializeComponent();
        Configure();
    }

    /// <summary>不带内容：开一个空白窗口。</summary>
    public static void Show() => ShowCore(null, null, null);

    /// <summary>带内容：从工作台或旧工具页过来，把当前文本接住。</summary>
    public static void Show(string? text, string? path = null, FrameworkElement? owner = null) => ShowCore(text, path, owner);

    private static void ShowCore(string? text, string? path, FrameworkElement? owner)
    {
        try
        {
            if (!IsWebViewAvailable())
            {
                _ = ShowMissingWebViewAsync(owner);
                return;
            }

            var folder = Path.Combine(AppContext.BaseDirectory, "WebTools", "mica");
            if (!File.Exists(Path.Combine(folder, "index.html")))
            {
                AppLog.Warn("markdown", "Mica 编辑器资源缺失：" + folder);
                _ = ShowInfoAsync(owner, "编辑器资源缺失", "未找到 Markdown 编辑器资源，请重新安装应用。");
                return;
            }

            _instance ??= new MicaEditorWindow();
            _instance.Activate();
            _instance.Adopt(text, path);
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "打开 Mica 编辑器窗口");
        }
    }

    public static void CloseForExit()
    {
        var window = _instance;
        _instance = null;
        MicaPresentationWindow.CloseIfOpen();
        try { window?.Close(); } catch (Exception __ex) { AppLog.Swallow("MicaEditorWindow", "Views/Markdown/MicaEditorWindow.xaml.cs", __ex); }
    }

    private static bool IsWebViewAvailable()
    {
#if DEBUG
        if (Environment.GetEnvironmentVariable("CSH_SIMULATE_NO_WEBVIEW2") == "1") return false;
#endif
        return WebViewRuntimeService.IsRuntimeInstalled();
    }

    private static async Task ShowMissingWebViewAsync(FrameworkElement? owner)
    {
        if (_missingDialogOpen) return;
        _missingDialogOpen = true;
        try
        {
            var host = owner ?? (App.MainWindow?.Content as FrameworkElement);
            var root = owner?.XamlRoot ?? (App.MainWindow?.Content as FrameworkElement)?.XamlRoot;
            if (root is null) return;

            var dialog = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = host?.ActualTheme ?? ElementTheme.Default,
                Title = "无法使用该功能",
                Content = MissingWebViewMessage,
                CloseButtonText = "关闭",
                DefaultButton = ContentDialogButton.Close,
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "提示缺少 WebView2 失败：" + ex.Message);
        }
        finally
        {
            _missingDialogOpen = false;
        }
    }

    private static async Task ShowInfoAsync(FrameworkElement? owner, string title, string message)
    {
        try
        {
            var host = owner ?? (App.MainWindow?.Content as FrameworkElement);
            var root = owner?.XamlRoot ?? (App.MainWindow?.Content as FrameworkElement)?.XamlRoot;
            if (root is null) return;

            var dialog = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = host?.ActualTheme ?? ElementTheme.Default,
                Title = title,
                Content = message,
                CloseButtonText = "关闭",
                DefaultButton = ContentDialogButton.Close,
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "打开提示框失败：" + ex.Message);
        }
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

            Root.ActualThemeChanged += (_, _) => PushTheme();

            SizeToDefault();
            CenterOnScreen();

            _appWindow.Closing += OnClosing;

            Root.AllowDrop = true;
            Root.DragOver += Root_DragOver;
            Root.Drop += Root_Drop;

            Closed += (_, _) =>
            {
                MicaPresentationWindow.CloseIfOpen();
                CloseWeb("窗口关闭");
                _instance = null;
            };

            UpdateTitle();
            AppLog.Step("markdown", "Mica 编辑器窗口已初始化");
            _ = StartAsync();
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "初始化 Mica 编辑器窗口");
        }
    }

    /// <summary>第一次打开时编辑器还没就绪，先把内容记下；已经就绪就直接载入。</summary>
    private void Adopt(string? text, string? path)
    {
        if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(path)) return;

        if (_webReady && _bridge is not null)
        {
            _ = LoadDocumentAsync(text, path);
            return;
        }

        _pendingText = text;
        _pendingPath = path;
    }

    private async Task StartAsync()
    {
        try
        {
            AppLog.Step("markdown", "Mica 开始初始化 WebView2");
            var folder = Path.Combine(AppContext.BaseDirectory, "WebTools", "mica");
            if (!File.Exists(Path.Combine(folder, "index.html")))
            {
                AppLog.Warn("markdown", "Mica 编辑器资源缺失：" + folder);
                ShowNotice("编辑器资源缺失，请重新安装应用。");
                return;
            }

            var web = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            web.DefaultBackgroundColor = Colors.Transparent;
            Host.Children.Add(web);
            LoadingPanel.Visibility = Visibility.Collapsed;
            _web = web;

            AppLog.Step("markdown", "Mica 取 WebView2 运行环境");
            var environment = await App.WebRuntime.GetEnvironmentAsync();
            AppLog.Step("markdown", "Mica 初始化 WebView2 控件");
            await web.EnsureCoreWebView2Async(environment);
            AppLog.Step("markdown", "Mica WebView2 控件已就绪");

            if (!ReferenceEquals(_web, web) || web.CoreWebView2 is null) return;

            var core = web.CoreWebView2;

            // 编辑器快捷键由前端接管后经 host.shortcut 转发，浏览器的快捷键要关掉，免得被它吞掉。
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            core.SetVirtualHostNameToFolderMapping(
                VirtualHost,
                folder,
                CoreWebView2HostResourceAccessKind.Allow);

            // 本地图片由宿主读盘喂回（https://img.mica.local/img?p=…），编辑器与演示窗口共用。
            MicaImagePipe.Attach(core);

            _bridge = new MicaBridge(core);
            _bridge.SaveNoteRequested = SaveFromEditorAsync;
            _bridge.SaveImageRequested = SaveImageAsync;
            _bridge.BodyChanged += OnBodyChanged;
            _bridge.StatsUpdated += OnStatsUpdated;
            _bridge.OutlineUpdated += OnOutlineUpdated;
            _bridge.ActiveHeadingChanged += OnActiveHeadingChanged;
            _bridge.SearchStatusChanged += OnSearchStatusChanged;
            _bridge.ZoomChanged += OnZoomChanged;
            _bridge.LoadFinished += OnLoadFinished;
            _bridge.ExternalUrlRequested += OpenExternalUri;
            _bridge.LocalLinkRequested += OpenLocalLink;
            _bridge.ShortcutRequested += RunShortcut;

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.ProcessFailed += (_, args) =>
                AppLog.Warn("markdown", $"Mica 编辑器内核异常：{args.ProcessFailedKind}｜Reason={args.Reason}｜ExitCode=0x{args.ExitCode:X}｜Module={args.FailureSourceModulePath}｜{args.ProcessDescription}");

            core.Navigate($"https://{VirtualHost}/index.html");
            AppLog.Step("markdown", "Mica 编辑器已导航");
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "初始化 Mica 编辑器");
            if (!IsWebViewAvailable())
                ShowNotice(MissingWebViewMessage);
            else
                ShowNotice("编辑器初始化失败：" + ex.Message);
        }
    }

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        try
        {
            var raw = args.WebMessageAsJson;
            if (!string.IsNullOrEmpty(raw)) _bridge?.Handle(raw);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "Mica 消息接收失败：" + ex.Message);
        }
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (!args.IsSuccess)
        {
            AppLog.Warn("markdown", $"Mica 编辑器加载失败：{args.WebErrorStatus}");
            ShowNotice("编辑器加载失败：" + args.WebErrorStatus);
            return;
        }

        _webReady = true;
        LoadingRing.IsActive = false;
        LoadingPanel.Visibility = Visibility.Collapsed;

        PushTheme();
        PushConfig();
        _bridge?.ZoomConfig(_zoom, true);

        if (_pendingText is not null || _pendingPath is not null)
        {
            var text = _pendingText;
            var path = _pendingPath;
            _pendingText = null;
            _pendingPath = null;
            _ = LoadDocumentAsync(text, path);
        }
        else if (_editorPath is null)
        {
            _ = LoadDocumentAsync(null, null);
        }
    }

    private void PushTheme()
    {
        if (_bridge is null) return;

        var dark = IsDarkNow();
        var vars = new Dictionary<string, string>();
        try
        {
            var ui = new Windows.UI.ViewManagement.UISettings();
            var accent = ui.GetColorValue(dark
                ? Windows.UI.ViewManagement.UIColorType.AccentLight1
                : Windows.UI.ViewManagement.UIColorType.Accent);
            vars["--mica-accent"] = $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}";
        }
        catch
        {
            // 取不到强调色时让前端 CSS 走默认主题色
        }

        _bridge.PushTheme(vars, dark);
    }

    private void PushConfig()
    {
        if (_bridge is null) return;

        var settings = App.Settings.Current;
        var family = string.IsNullOrWhiteSpace(settings.MarkdownEditorFont)
            ? "'Segoe UI Variable', 'Microsoft YaHei UI', 'Microsoft YaHei', sans-serif"
            : $"'{settings.MarkdownEditorFont.Replace("'", "")}', sans-serif";
        var size = settings.MarkdownEditorFontSize > 0 ? settings.MarkdownEditorFontSize : 15;
        var hostWidth = Host.ActualWidth > 0 ? Host.ActualWidth : 920;
        var editorWidth = (int)Math.Round(Math.Clamp(hostWidth - 96, 760, 1400));

        _bridge.PushConfig(new
        {
            autoSelectionMenu = false,
            fontFamily = family,
            fontSize = size,
            lineWidth = editorWidth,
            // 关闭定时自动落盘：保存由用户按 Ctrl+S / 点保存触发；正文变化另有 note.changed 同步脏标。
            autoSaveMs = 3600000,
            showLineNumbers = false,
            sourceLineNumberMode = "sparse",
            firstLineIndent = false,
            imageDeleteConfirm = false,
            galleryDeleteConfirm = false,
            blockDeleteConfirm = new
            {
                codeBlock = false,
                mathBlock = false,
                table = false,
                htmlBlock = false,
                detailsBlock = false,
                horizontalRule = false,
            },
        });
    }

    private bool IsDarkNow()
    {
        var theme = Root.ActualTheme;
        if (theme == ElementTheme.Dark) return true;
        if (theme == ElementTheme.Light) return false;
        return Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    // ── 文档载入 ───────────────────────────────────────────────

    private async Task LoadDocumentAsync(string? text, string? path)
    {
        try
        {
            if (_bridge is null) return;

            string editorPath;
            string? realPath = null;
            string body;

            if (!string.IsNullOrEmpty(path))
            {
                realPath = Path.GetFullPath(path!);
                editorPath = realPath;
                body = File.Exists(realPath)
                    ? await File.ReadAllTextAsync(realPath)
                    : (text ?? "");
            }
            else
            {
                var draftDir = Path.Combine(SettingsStore.Dir, "MarkdownDraft");
                Directory.CreateDirectory(draftDir);
                editorPath = Path.Combine(draftDir, $"未命名-{Guid.NewGuid():N}.md");
                body = text ?? "";
            }

            _filePath = realPath;
            _editorPath = editorPath;
            _isDraft = realPath is null;
            _latestBody = body;
            _dirty = false;
            _stats = null;
            _outline.Clear();
            _session = Guid.NewGuid().ToString("N");

            UpdateTitle();
            UpdateStatusText();
            _bridge.LoadDocument(editorPath, body, _session);
            Root.AllowDrop = true;
            AppLog.Step("markdown", $"Mica 载入文档：{editorPath}");
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "打开文档失败：" + ex.Message);
            ShowNotice("打开文档失败：" + ex.Message);
        }
    }

    private void OnLoadFinished(string session, bool success)
    {
        if (session != _session) return;

        if (!success)
        {
            ShowNotice("文档加载失败，可尝试重新打开文件。");
            return;
        }

        _bridge?.FocusEditor(_editorPath ?? "");
        UpdateTitle();
    }

    // ── 正文变化、统计、大纲 ────────────────────────────────────

    private void OnBodyChanged(string relPath, string body)
    {
        if (!SamePath(relPath, _editorPath ?? "")) return;

        _latestBody = body;
        if (!_dirty)
        {
            _dirty = true;
            UpdateTitle();
        }
    }

    private void OnStatsUpdated(MicaStats stats)
    {
        _stats = stats;
        UpdateStatusText();
    }

    private void OnOutlineUpdated(IReadOnlyList<MicaOutlineItem> items)
    {
        _outline.Clear();
        _outline.AddRange(items);

        OutlineList.Items.Clear();
        for (var i = 0; i < _outline.Count; i++)
        {
            var item = _outline[i];
            var text = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(item.Text) ? "（无标题）" : item.Text,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                Margin = new Thickness(Math.Clamp(item.Level - 1, 0, 3) * 12, 0, 0, 0),
            };
            OutlineList.Items.Add(new ListViewItem
            {
                Content = text,
                Tag = i,
                MinHeight = 30,
                Padding = new Thickness(8, 2, 8, 2),
            });
        }

        var empty = _outline.Count == 0;
        OutlineEmpty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        OutlineList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (!empty)
        {
            _activeHeading = Math.Clamp(_activeHeading, 0, _outline.Count - 1);
            OutlineList.SelectedIndex = _activeHeading;
        }
    }

    private void OnActiveHeadingChanged(int index)
    {
        if (_outline.Count == 0) return;
        _activeHeading = Math.Clamp(index, 0, _outline.Count - 1);
        if (OutlineList.SelectedIndex != _activeHeading)
        {
            OutlineList.SelectedIndex = _activeHeading;
            OutlineList.ScrollIntoView(OutlineList.SelectedItem);
        }
    }

    private void OutlineList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not ListViewItem { Tag: int index }) return;
        _activeHeading = index;
        _bridge?.ScrollToHeading(index);
        _bridge?.FocusEditor(_editorPath ?? "");
    }

    private void OutlineToggle_Click(object sender, RoutedEventArgs e)
    {
        OutlinePanel.Visibility = OutlineToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PushConfigDelayed();
    }

    private void Host_SizeChanged(object sender, SizeChangedEventArgs e) => PushConfigDelayed();

    /// <summary>窗口或侧栏尺寸变化时，稍等布局稳定再重发行宽（避免拖动窗口时每帧都发）。</summary>
    private void PushConfigDelayed()
    {
        if (_bridge is null || !_webReady) return;

        var token = ++_configPushToken;
        _ = Task.Run(async () =>
        {
            await Task.Delay(160);
            if (token != _configPushToken) return;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (token == _configPushToken) PushConfig();
            });
        });
    }

    private void OnSearchStatusChanged(int current, int total)
    {
        FindStatusText.Text = total > 0 ? $"{current} / {total}" : (string.IsNullOrEmpty(FindBox.Text) ? "" : "0 / 0");
    }

    private void OnZoomChanged(double factor)
    {
        _zoom = Math.Clamp(factor, 0.5, 3.0);
        UpdateStatusText();
    }

    private static bool SamePath(string a, string b)
        => string.Equals(
            Path.GetFullPath(a).TrimEnd('\\', '/'),
            Path.GetFullPath(b).TrimEnd('\\', '/'),
            StringComparison.OrdinalIgnoreCase);

    // ── 保存（前端回写） ────────────────────────────────────────

    /// <summary>
    /// 前端要求把正文写入磁盘（手动保存的 editor.save 或 note.save）。
    /// 只允许写入当前文档的路径，避免脚本把内容写到别处。
    /// </summary>
    private async Task SaveFromEditorAsync(string relPath, string body)
    {
        if (string.IsNullOrEmpty(_editorPath) || !SamePath(relPath, _editorPath))
            throw new InvalidOperationException("保存目标与当前文档不一致。");

        if (_isDraft || string.IsNullOrEmpty(_filePath))
            throw new InvalidOperationException("当前文档尚未选择保存位置。");

        var normalized = body.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
        await File.WriteAllTextAsync(_filePath!, normalized);
        _latestBody = body;
    }

    private async Task<string?> SaveImageAsync(string noteAbsPath, string? dataBase64, string? sourcePath, string? ext, string? sourceName)
    {
        if (_isDraft || string.IsNullOrEmpty(_filePath))
            throw new InvalidOperationException("请先保存文档，再插入图片。");

        var noteDir = Path.GetDirectoryName(_filePath!);
        if (string.IsNullOrEmpty(noteDir)) throw new InvalidOperationException("当前文档没有保存位置。");

        var extension = NormalizeImageExt(ext);
        var assets = Path.Combine(noteDir, "assets");
        Directory.CreateDirectory(assets);

        var rawName = Path.GetFileNameWithoutExtension(sourceName ?? "image");
        var stem = SanitizeFileName(rawName);
        if (string.IsNullOrEmpty(stem)) stem = "image";
        var fileName = $"{stem}-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..4]}{extension}";
        var dest = Path.Combine(assets, fileName);

        if (!string.IsNullOrEmpty(dataBase64))
        {
            var bytes = Convert.FromBase64String(dataBase64);
            await File.WriteAllBytesAsync(dest, bytes);
        }
        else if (!string.IsNullOrEmpty(sourcePath) && File.Exists(sourcePath))
        {
            await using var src = File.OpenRead(sourcePath);
            await using var dst = File.Create(dest);
            await src.CopyToAsync(dst);
        }
        else
        {
            throw new InvalidOperationException("图片数据为空。");
        }

        return "assets/" + fileName;
    }

    private static string NormalizeImageExt(string? ext)
    {
        var value = (ext ?? "png").Trim().TrimStart('.').ToLowerInvariant();
        return value switch
        {
            "jpg" or "jpeg" => ".jpg",
            "png" => ".png",
            "gif" => ".gif",
            "webp" => ".webp",
            "svg" => ".svg",
            "bmp" => ".bmp",
            "ico" => ".ico",
            "avif" => ".avif",
            "tif" or "tiff" => ".tiff",
            _ => ".png",
        };
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Where(ch => !invalid.Contains(ch)).Take(48).ToArray();
        return new string(chars).Trim().TrimEnd('.');
    }


    private void RunShortcut(string action)
    {
        switch (action)
        {
            case "save": _ = SaveAsync(false); break;
            case "saveAs": _ = SaveAsync(true); break;
            case "find": OpenFind(false); break;
            case "replace": OpenFind(true); break;
            case "findNext":
                if (FindBar.Visibility == Visibility.Visible) StepSearch("next");
                else OpenFind(false);
                break;
            case "findPrevious":
                if (FindBar.Visibility == Visibility.Visible) StepSearch("previous");
                else OpenFind(false);
                break;
            case "toggleSource":
                SetSourceMode(SourceItem.IsChecked != true);
                break;
            case "fullscreen":
                ToggleFullscreen();
                break;
            case "presentation":
                _ = StartPresentationAsync();
                break;
            case "openFile":
                _ = PickOpenAsync();
                break;
            case "closeTab":
                Close();
                break;
            case "devTools":
                OpenDevTools();
                break;
            default:
                AppLog.Step("markdown", $"Mica 快捷键未接入：{action}");
                break;
        }
    }

    // ── 文件 ────────────────────────────────────────────────────

    private async void Open_Click(object sender, RoutedEventArgs e) => await PickOpenAsync();

    private async Task PickOpenAsync()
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

            await LoadDocumentAsync(null, file.Path);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "选择文件失败：" + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync(false);

    private async void SaveAs_Click(object sender, RoutedEventArgs e) => await SaveAsync(true);

    private async Task<bool> SaveAsync(bool saveAs)
    {
        if (_bridge is null) return false;

        // 未命名 / 草稿 / 另存为：先选定新路径，取快照写入，再让编辑器切到新路径。
        if (saveAs || _isDraft || string.IsNullOrEmpty(_filePath))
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

                var snapshot = await CaptureSnapshotAsync();
                if (snapshot is null) return false;

                var target = Path.GetFullPath(file.Path);
                var normalized = snapshot.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
                await File.WriteAllTextAsync(target, normalized);

                _filePath = target;
                _editorPath = target;
                _isDraft = false;
                _dirty = false;
                _latestBody = snapshot;
                _session = Guid.NewGuid().ToString("N");

                UpdateTitle();
                _bridge.LoadDocument(_editorPath, snapshot, _session);
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn("markdown", "保存失败：" + ex.Message);
                ShowNotice("保存失败：" + ex.Message);
                return false;
            }
        }

        // 已有路径：让前端走一遍 saveNow → note.save，把最新正文落盘。
        try
        {
            await _bridge.SendRequestAsync("editor.save", new { expectedPath = _editorPath });
            _dirty = false;
            UpdateTitle();
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "保存失败：" + ex.Message);
            ShowNotice("保存失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>向编辑器要一份当前正文快照；输入法组合中或正在加载时返回 null。</summary>
    private async Task<string?> CaptureSnapshotAsync()
    {
        try
        {
            var snap = await _bridge!.SendRequestAsync("editor.documentSnapshot", new { allowBusy = true });
            if (snap is { } s)
            {
                if (s.TryGetProperty("busy", out var busy) && busy.ValueKind == JsonValueKind.True)
                {
                    ShowNotice("请先完成当前输入，再保存文档。");
                    return null;
                }
                if (s.TryGetProperty("body", out var bodyEl) && bodyEl.ValueKind == JsonValueKind.String)
                    return bodyEl.GetString() ?? "";
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "获取正文快照失败：" + ex.Message);
        }

        return _latestBody;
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

    private void OpenExternalUri(string url)
    {
        try
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == "http" || uri.Scheme == "https" || uri.Scheme == "mailto"))
            {
                _ = Windows.System.Launcher.LaunchUriAsync(uri);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "打开链接失败：" + ex.Message);
        }
    }

    private async void OpenLocalLink(string href)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(href) || _filePath is null) return;
            var baseDir = Path.GetDirectoryName(_filePath) ?? "";
            var target = Path.GetFullPath(Path.Combine(baseDir, Uri.UnescapeDataString(href.Split('#')[0])));
            if (!File.Exists(target)) return;

            if (target.EndsWith(".md", StringComparison.OrdinalIgnoreCase)
                || target.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase)
                || target.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                await LoadDocumentAsync(null, target);
            }
            else
            {
                var file = await StorageFile.GetFileFromPathAsync(target);
                await Windows.System.Launcher.LaunchFileAsync(file);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "打开本地链接失败：" + ex.Message);
        }
    }

    // ── 格式命令 ────────────────────────────────────────────────

    private void Format_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string command }) return;
        _bridge?.Command(command);
        _bridge?.FocusEditor(_editorPath ?? "");
    }

    private void InsertTable_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge is null) return;

        const int rows = 3, cols = 3;
        var sb = new StringBuilder();
        sb.Append("<table class=\"mica-table\" data-radius=\"0\" data-border=\"1\"><tbody>");
        for (var r = 0; r < rows; r++)
        {
            sb.Append("<tr>");
            for (var c = 0; c < cols; c++)
                sb.Append(r == 0 ? "<th></th>" : "<td></td>");
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");

        _bridge.Send("editor.insertTable", new { html = sb.ToString() });
        _bridge.FocusEditor(_editorPath ?? "");
    }

    private async void InsertImage_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge is null) return;
        if (_isDraft || string.IsNullOrEmpty(_filePath))
        {
            ShowNotice("请先保存文档，再插入图片。");
            return;
        }

        try
        {
            var captured = await _bridge.SendRequestAsync("editor.captureImagePlacement", new { });
            if (captured is not { ValueKind: JsonValueKind.Object } placement
                || !placement.TryGetProperty("id", out var idEl) || !idEl.TryGetInt32(out var placementId))
                return;

            var paths = await PickImageFilesAsync();
            if (paths.Count == 0) return;

            var srcs = new List<string>();
            foreach (var path in paths)
            {
                var src = await SaveImageAsync(_filePath!, null, path,
                    Path.GetExtension(path), Path.GetFileName(path));
                if (!string.IsNullOrEmpty(src)) srcs.Add(src);
            }
            if (srcs.Count == 0) return;

            await _bridge.SendRequestAsync("editor.completeImagePlacement", new { id = placementId, srcs });
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "插入图片失败：" + ex.Message);
            ShowNotice("插入图片失败：" + ex.Message);
        }
    }

    private async Task<List<string>> PickImageFilesAsync()
    {
        var paths = new List<string>();
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.Thumbnail,
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
        };
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg" })
            picker.FileTypeFilter.Add(ext);
        WindowHandle.BindPicker(picker, Root);

        var files = await picker.PickMultipleFilesAsync();
        if (files is not null)
            foreach (var file in files) paths.Add(file.Path);
        return paths;
    }

    private void DevTools_Click(object sender, RoutedEventArgs e) => OpenDevTools();

    private void OpenDevTools()
    {
        try { _web?.CoreWebView2?.OpenDevToolsWindow(); }
        catch (Exception ex) { AppLog.Warn("markdown", "打开开发者工具失败：" + ex.Message); }
    }

    // ── 查找替换 ────────────────────────────────────────────────

    private void Find_Click(object sender, RoutedEventArgs e) => OpenFind(false);

    private void OpenFind(bool replace)
    {
        FindBar.Visibility = Visibility.Visible;
        FindBox.Focus(FocusState.Programmatic);
        FindBox.SelectAll();
        PushSearch("query");
    }

    private void FindClose_Click(object sender, RoutedEventArgs e)
    {
        FindBar.Visibility = Visibility.Collapsed;
        FindStatusText.Text = "";
        PushSearch("close");
        _bridge?.FocusEditor(_editorPath ?? "");
    }

    private void FindBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (FindBar.Visibility == Visibility.Visible) PushSearch("query");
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

    private void ReplaceBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            DoReplace(true);
            e.Handled = true;
        }
        else if (e.Key == Windows.System.VirtualKey.Escape)
        {
            FindClose_Click(sender, e);
            e.Handled = true;
        }
    }

    private void FindNext_Click(object sender, RoutedEventArgs e) => StepSearch("next");

    private void FindPrev_Click(object sender, RoutedEventArgs e) => StepSearch("previous");

    private void StepSearch(string action)
    {
        PushSearch(action);
    }

    private void PushSearch(string action)
    {
        _bridge?.Search(action, FindBox.Text, ReplaceBox.Text, false);
    }

    private void Replace_Click(object sender, RoutedEventArgs e) => DoReplace(true);

    private void ReplaceAll_Click(object sender, RoutedEventArgs e) => DoReplace(false);

    private void DoReplace(bool single)
    {
        if (_bridge is null || string.IsNullOrEmpty(FindBox.Text)) return;
        _bridge.Search(single ? "replace" : "replaceAll", FindBox.Text, ReplaceBox.Text, false);
    }

    // ── 视图 ────────────────────────────────────────────────────

    private void SourceMode_Click(object sender, RoutedEventArgs e) => SetSourceMode(SourceItem.IsChecked);

    private void SetSourceMode(bool enabled)
    {
        SourceItem.IsChecked = enabled;
        _bridge?.ToggleSource(enabled);
    }

    private void Presentation_Click(object sender, RoutedEventArgs e) => _ = StartPresentationAsync();

    /// <summary>
    /// 演示播放（旧版叫沉浸模式）：向后端前端要一份排版快照，交给全屏的演示窗口。
    /// 快照只能由编辑器当前文档生成，所以必须先有已加载的文档。
    /// </summary>
    private async Task StartPresentationAsync()
    {
        try
        {
            if (!_webReady || _bridge is null || string.IsNullOrEmpty(_editorPath))
            {
                ShowNotice("请先打开文档，再开始演示。");
                return;
            }

            JsonElement? snapshot;
            try
            {
                snapshot = await _bridge.SendRequestAsync(
                    "editor.presentationSnapshot",
                    new { path = _editorPath },
                    20000);
            }
            catch (Exception ex)
            {
                ShowNotice("开始演示失败：" + ex.Message);
                return;
            }

            if (snapshot is { ValueKind: JsonValueKind.Object } s)
                MicaPresentationWindow.Show(s);
            else
                ShowNotice("未能生成演示内容，请稍后重试。");
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "开始演示失败：" + ex.Message);
            ShowNotice("开始演示失败：" + ex.Message);
        }
    }

    /// <summary>演示窗口关闭后把编辑器窗口叫回前台。</summary>
    internal static void BringToFrontIfOpen()
    {
        try { _instance?.Activate(); }
        catch (Exception ex) { AppLog.Swallow("MicaEditorWindow", "Views/Markdown/MicaEditorWindow.xaml.cs", ex); }
    }

    private void FullScreen_Click(object sender, RoutedEventArgs e) => ApplyFullscreen(FullScreenItem.IsChecked);

    private void ToggleFullscreen() => ApplyFullscreen(!_isFullscreen);

    /// <summary>
    /// 全屏只以 <see cref="_isFullscreen"/> 为准：<see cref="ToggleMenuFlyoutItem"/> 点下去自己会翻 <c>IsChecked</c>，
    /// 若再在 Click 里取反一次就会翻回原状，表现就是点「全屏」没反应。
    /// </summary>
    private void ApplyFullscreen(bool fullscreen)
    {
        try
        {
            _isFullscreen = fullscreen;
            FullScreenItem.IsChecked = fullscreen;
            _appWindow?.SetPresenter(fullscreen ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "切换全屏失败：" + ex.Message);
        }
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ApplyZoom(_zoom + 0.1);

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ApplyZoom(_zoom - 0.1);

    private void ZoomReset_Click(object sender, RoutedEventArgs e) => ApplyZoom(1.0);

    private void ApplyZoom(double factor)
    {
        _zoom = Math.Clamp(Math.Round(factor, 2), 0.5, 3.0);
        _bridge?.ZoomConfig(_zoom, true);
        UpdateStatusText();
    }

    // ── 大纲 ────────────────────────────────────────────────────

    // ── 复制与导出 ──────────────────────────────────────────────

    private async void CopyPlain_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = await CaptureSnapshotAsync() ?? _latestBody;
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "复制纯文本失败：" + ex.Message);
        }
    }

    private async void ExportText_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = await CaptureSnapshotAsync() ?? _latestBody;

            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = DocumentTitle,
            };
            picker.FileTypeChoices.Add("纯文本", new List<string> { ".txt" });
            WindowHandle.BindPicker(picker, Root);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            await File.WriteAllTextAsync(file.Path, text);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "导出文本失败：" + ex.Message);
        }
    }

    private async void ExportHtml_Click(object sender, RoutedEventArgs e)
    {
        if (_bridge is null) return;

        try
        {
            var body = await CaptureSnapshotAsync() ?? _latestBody;
            var html = MarkdownExport.ToHtml(body, DocumentTitle);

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
            var body = await CaptureSnapshotAsync() ?? _latestBody;
            var html = MarkdownExport.ToHtml(body, DocumentTitle);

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
                try { PdfHost.Children.Remove(renderer); } catch (Exception __ex) { AppLog.Swallow("MicaEditorWindow", "Views/Markdown/MicaEditorWindow.xaml.cs", __ex); }
                try { renderer.Close(); } catch (Exception __ex) { AppLog.Swallow("MicaEditorWindow", "Views/Markdown/MicaEditorWindow.xaml.cs", __ex); }
            }

            PdfHost.Width = 0;
            PdfHost.Height = 0;
            _exporting = false;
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
            if (file is not null && File.Exists(file.Path)) await LoadDocumentAsync(null, file.Path);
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
        var dirty = _dirty ? " •" : "";
        var title = $"{name}{dirty} — Markdown 文档";

        if (TitleText is not null) TitleText.Text = title;
        if (_appWindow is not null) _appWindow.Title = title;
        if (FileStatusText is not null)
        {
            FileStatusText.Text = name + (_dirty ? " · 未保存" : "");
            ToolTipService.SetToolTip(FileStatusText, _filePath ?? "尚未保存到文件");
        }
    }

    private void UpdateStatusText()
    {
        if (StatusText is null) return;

        string summary;
        if (_stats is { } stats)
        {
            summary = stats.HasSelection
                ? $"选中 {stats.SelectedChars} 字符 · 全文 {stats.Chars} 字符"
                : $"{stats.Words} 词 · {stats.Chars} 字符";
        }
        else
        {
            var text = _latestBody;
            var lines = text.Length == 0 ? 0 : text.Split('\n').Length;
            summary = $"{lines} 行";
        }

        StatusText.Text = $"{summary} · {Math.Round(_zoom * 100)}%";
    }

    private void ShowNotice(string message, InfoBarSeverity severity = InfoBarSeverity.Warning)
    {
        try
        {
            if (Notice is null) return;
            Notice.Severity = severity;
            Notice.Message = message;
            Notice.IsOpen = true;
        }
        catch
        {
            // 窗口已关闭
        }
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose || !_dirty) return;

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

        try { Host.Children.Remove(web); } catch (Exception __ex) { AppLog.Swallow("MicaEditorWindow", "Views/Markdown/MicaEditorWindow.xaml.cs", __ex); }
        WebViewMemory.Close(web, $"Markdown 编辑器（{reason}）");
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

            var width = (int)Math.Min(1240 * scale, work.Width * 0.94);
            var height = (int)Math.Min(800 * scale, work.Height * 0.94);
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
        catch (Exception __ex) { AppLog.Swallow("MicaEditorWindow", "Views/Markdown/MicaEditorWindow.xaml.cs", __ex); }
    }
}
