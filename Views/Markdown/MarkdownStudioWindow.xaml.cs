using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace ClassSoftwareHub.Desktop.Views.Markdown;

/// <summary>
/// Markdown 工作台（2026-12-05 重写）：纯文本 TextBox 编辑 + WebView2 预览。
///
/// <para>
/// 为什么重写（对应三个老问题）：
/// <list type="bullet">
///   <item><b>输入卡顿</b>：老实现每键做三四次全文读取 + 整棵控件树重建；这里编辑面是 TextBox，
///         没有字符格式、没有控件树，预览只在 300ms 空闲后换一次 innerHTML。</item>
///   <item><b>插入符闪烁</b>：老实现 320ms 一次往 RichEdit 写字符格式，每次写都会重置系统 caret 计时。
///         这里完全不写格式，caret 由 TextBox 自己管。</item>
///   <item><b>鼠标光标跳</b>：外层派生 Grid 锁 I 形会与 TextBox 在滚动条 / 边缘处的光标争夺，
///         同一位置反复闪。这里整栏不加任何光标，交给 TextBox 自己管；留白用 Padding，滚动条常显。</item>
/// </list>
/// </para>
///
/// <para>
/// ⛔ 预览只换正文，不重新导航（见 <see cref="MarkdownPreview"/> 的注释）。
/// ⛔ 解析统一走 Markdig，本类不碰 Markdown 语法。
/// </para>
/// </summary>
public sealed partial class MarkdownStudioWindow : Window
{
    private static MarkdownStudioWindow? _instance;

    private static readonly string[] EditorFonts =
    {
        "微软雅黑", "等线", "宋体", "楷体", "仿宋",
        "Segoe UI", "Georgia", "Times New Roman", "Cascadia Mono", "Consolas",
    };

    private static readonly double[] EditorSizes = { 12, 13, 14, 15, 16, 18, 20, 24 };

    private AppWindow? _appWindow;
    private WebView2? _preview;
    private CoreWebView2? _core;
    private bool _previewReady;

    private DispatcherQueueTimer? _renderTimer;
    private DispatcherQueueTimer? _statusTimer;

    private string? _filePath;
    private string _savedText = "";
    private bool _dirty;
    private bool _allowClose;
    private bool _exporting;

    private string _lastChrome = "";
    private ViewMode _viewMode = ViewMode.Edit;

    /// <summary>
    /// 只保留两档（2026-12-05）：编辑与预览互斥。⛔ 别再引入「分栏」——
    /// 分栏等于要求预览随每次输入重排，既拖输入延迟，也会打断插入符节奏。
    /// </summary>
    private enum ViewMode { Edit, Preview }

    private MarkdownStudioWindow()
    {
        InitializeComponent();
        Configure();
    }

    public static void Show() => ShowCore(null, null);

    public static void Show(string? text, string? path = null) => ShowCore(text, path);

    private static void ShowCore(string? text, string? path)
    {
        try
        {
            _instance ??= new MarkdownStudioWindow();
            _instance.Activate();
            _instance.Adopt(text, path);
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "打开 Markdown 工作台");
        }
    }

    public static void CloseForExit()
    {
        var window = _instance;
        _instance = null;
        try { window?.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MarkdownStudioWindow", "Views/Markdown/MarkdownStudioWindow.xaml.cs:106", __ex); }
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

            Root.ActualThemeChanged += (_, _) => ScheduleRender(immediate: true);

            InitFontBoxes();
            ApplyViewMode();
            SizeToDefault();
            CenterOnScreen();

            _appWindow.Closing += OnClosing;

            Root.AllowDrop = true;
            Root.DragOver += Root_DragOver;
            Root.Drop += Root_Drop;

            Closed += (_, _) =>
            {
                _renderTimer?.Stop();
                _statusTimer?.Stop();
                ClosePreview();
                _instance = null;
            };

            UpdateChrome();
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "工作台初始化");
        }
    }

    private async Task StartPreviewAsync()
    {
        // 只在第一次切到预览时创建：编辑视图不需要 WebView2，早点建等于白占一百多兆。
        if (_preview is not null) return;

        try
        {
            var web = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                DefaultBackgroundColor = Colors.Transparent,
            };
            PreviewHost.Children.Add(web);
            _preview = web;

            var environment = await App.WebRuntime.GetEnvironmentAsync();
            await web.EnsureCoreWebView2Async(environment);

            if (!ReferenceEquals(_preview, web) || web.CoreWebView2 is null) return;

            var core = web.CoreWebView2;
            _core = core;

            RemapDocumentFolder(core);

            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;

            core.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess)
                {
                    AppLog.Warn("markdown", $"预览加载失败：{args.WebErrorStatus}");
                    return;
                }

                _previewReady = true;
                RenderPreview();
            };

            core.NavigateToString(MarkdownPreview.ShellHtml(IsDark()));
        }
        catch (Exception ex)
        {
            AppLog.Exception("markdown", ex, "初始化预览");
        }
    }

    /// <summary>把当前文档所在目录映射到虚拟主机，预览里的相对图片才取得到。</summary>
    private static void RemapDocumentFolder(CoreWebView2 core, string? folder = null)
    {
        try
        {
            var path = folder;
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                path = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

            core.SetVirtualHostNameToFolderMapping(
                MarkdownPreview.HostName,
                path!,
                CoreWebView2HostResourceAccessKind.Allow);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "映射文档目录失败（图片可能不显示）：" + ex.Message);
        }
    }

    // ── 文档状态 ────────────────────────────────────────────────

    /// <summary>TextBox 内部用 \r 分段；对外统一成 \n，渲染与导出都不必各猜一套。</summary>
    private string EditorText =>
        Editor?.Text.Replace("\r\n", "\n").Replace('\r', '\n') ?? "";

    private void Adopt(string? text, string? path)
    {
        if (!string.IsNullOrEmpty(text))
        {
            SetEditorText(text!);
            _filePath = path;
            if (!string.IsNullOrEmpty(path)) RemapIfReady(path!);
            UpdateChrome();
        }
        else if (!string.IsNullOrEmpty(path))
        {
            _ = OpenPathAsync(path!);
        }
    }

    private void RemapIfReady(string path)
    {
        if (_core is null) return;
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) RemapDocumentFolder(_core, folder);
    }

    private void SetEditorText(string text)
    {
        Editor.Text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r");
        Editor.SelectionStart = 0;
        _savedText = EditorText;
        _dirty = false;
        ScheduleRender(immediate: true);
    }

    private void Editor_TextChanged(object sender, TextChangedEventArgs e)
    {
        var current = EditorText;
        if (!string.Equals(current, _savedText, StringComparison.Ordinal)) _dirty = true;

        ScheduleRender();
        ScheduleStatus();
        UpdateChrome();
    }

    private void ScheduleRender(bool immediate = false)
    {
        // 编辑视图下完全不解析、不碰 WebView2 —— 输入路径上没有渲染这回事。
        if (_viewMode != ViewMode.Preview) return;

        if (_renderTimer is null)
        {
            _renderTimer = DispatcherQueue.CreateTimer();
            _renderTimer.Interval = TimeSpan.FromMilliseconds(300);
            _renderTimer.IsRepeating = false;
            _renderTimer.Tick += (_, _) => RenderPreview();
        }

        _renderTimer.Stop();
        if (immediate) RenderPreview();
        else _renderTimer.Start();
    }

    private async void RenderPreview()
    {
        if (_core is null || !_previewReady) return;
        if (_viewMode != ViewMode.Preview) return;

        var script = MarkdownPreview.UpdateScript(MarkdownPreview.BuildBody(EditorText), IsDark());

        try { await _core.ExecuteScriptAsync(script); }
        catch (Exception ex) { AppLog.Warn("markdown", "预览渲染失败：" + ex.Message); }
    }

    private void ScheduleStatus()
    {
        if (_statusTimer is null)
        {
            _statusTimer = DispatcherQueue.CreateTimer();
            _statusTimer.Interval = TimeSpan.FromMilliseconds(400);
            _statusTimer.IsRepeating = false;
            _statusTimer.Tick += (_, _) => UpdateStatus();
        }

        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void UpdateStatus()
    {
        var text = EditorText;
        var lines = text.Length == 0 ? 0 : text.Split('\n').Length;

        var chars = 0;
        foreach (var ch in text)
            if (!char.IsWhiteSpace(ch)) chars++;

        StatusText.Text = $"{lines} 行 · {chars} 字";
    }

    private bool IsDark()
    {
        var theme = Root.ActualTheme;
        if (theme == ElementTheme.Dark) return true;
        if (theme == ElementTheme.Light) return false;
        return Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    private string DocumentName =>
        string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileName(_filePath);

    private void UpdateChrome()
    {
        var dirty = _dirty ? " •" : "";
        var title = $"{DocumentName}{dirty} — Markdown 文档";

        // 每键都设一次窗口标题会触发非客户区重算，输入路径上没必要。内容一样就跳过。
        if (title == _lastChrome) return;
        _lastChrome = title;

        if (TitleText is not null) TitleText.Text = title;
        if (_appWindow is not null) _appWindow.Title = title;
        if (FileStatusText is not null)
        {
            FileStatusText.Text = DocumentName + (_dirty ? " · 未保存" : "");
            ToolTipService.SetToolTip(FileStatusText, _filePath ?? "尚未保存到文件");
        }
    }

    // ── 编辑命令 ────────────────────────────────────────────────

    private void WrapSelection(string prefix, string suffix)
    {
        var start = Editor.SelectionStart;
        var length = Editor.SelectionLength;
        var text = Editor.Text;

        var selected = length > 0 ? text.Substring(start, length) : "文本";
        var replacement = prefix + selected + suffix;

        Editor.Text = text.Remove(start, length).Insert(start, replacement);
        Editor.SelectionStart = start + replacement.Length;
        Editor.SelectionLength = 0;
        Editor.Focus(FocusState.Programmatic);
    }

    private void PrefixLines(string prefix)
    {
        var text = Editor.Text;
        var start = Editor.SelectionStart;
        var length = Editor.SelectionLength;

        // 选区起点所在行的行首
        var lineStart = start == 0 ? 0 : text.LastIndexOf('\r', Math.Max(0, start - 1)) + 1;
        if (lineStart < 0) lineStart = 0;

        var block = length > 0 ? text.Substring(lineStart, start + length - lineStart) : "";
        var target = block.Length > 0 ? block : text.Substring(lineStart);

        var lines = target.Split('\r');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Length == 0 && lines.Length > 1) continue;
            lines[i] = prefix + lines[i];
        }

        var replaced = string.Join("\r", lines);
        var span = block.Length > 0 ? block.Length : target.Length;

        Editor.Text = text.Remove(lineStart, span).Insert(lineStart, replaced);
        Editor.SelectionStart = lineStart + replaced.Length;
        Editor.SelectionLength = 0;
        Editor.Focus(FocusState.Programmatic);
    }

    private void InsertBlock(string snippet)
    {
        var start = Editor.SelectionStart;
        var text = Editor.Text;

        Editor.Text = text.Insert(start, snippet);
        Editor.SelectionStart = start + snippet.Length;
        Editor.SelectionLength = 0;
        Editor.Focus(FocusState.Programmatic);
    }

    private void Bold_Click(object sender, RoutedEventArgs e) => WrapSelection("**", "**");
    private void Italic_Click(object sender, RoutedEventArgs e) => WrapSelection("*", "*");
    private void Code_Click(object sender, RoutedEventArgs e) => WrapSelection("`", "`");
    private void Heading_Click(object sender, RoutedEventArgs e) => PrefixLines("## ");
    private void Bullet_Click(object sender, RoutedEventArgs e) => PrefixLines("- ");
    private void Quote_Click(object sender, RoutedEventArgs e) => PrefixLines("> ");
    private void Link_Click(object sender, RoutedEventArgs e) => WrapSelection("[", "](https://)");

    private void Image_Click(object sender, RoutedEventArgs e) => InsertBlock("![](图片路径)\r");

    private void Table_Click(object sender, RoutedEventArgs e) =>
        InsertBlock("| 列一 | 列二 |\r| --- | --- |\r| 内容 | 内容 |\r");

    // ── 查找替换 ────────────────────────────────────────────────

    private void Find_Click(object sender, RoutedEventArgs e)
    {
        FindBar.Visibility = FindBar.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;

        if (FindBar.Visibility == Visibility.Visible) FindBox.Focus(FocusState.Programmatic);
    }

    private void FindClose_Click(object sender, RoutedEventArgs e) => FindBar.Visibility = Visibility.Collapsed;

    private void FindBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter) FindNext_Click(sender, e);
    }

    private void FindNext_Click(object sender, RoutedEventArgs e)
    {
        var query = FindBox.Text;
        if (string.IsNullOrEmpty(query)) return;

        var text = Editor.Text;
        var from = Math.Min(Editor.SelectionStart + Editor.SelectionLength, text.Length);
        var index = text.IndexOf(query, from, StringComparison.OrdinalIgnoreCase);

        if (index < 0) index = text.IndexOf(query, 0, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return;

        Editor.Focus(FocusState.Programmatic);
        Editor.SelectionStart = index;
        Editor.SelectionLength = query.Length;
    }

    private void Replace_Click(object sender, RoutedEventArgs e)
    {
        var query = FindBox.Text;
        if (string.IsNullOrEmpty(query)) return;

        if (string.Equals(Editor.SelectedText, query, StringComparison.OrdinalIgnoreCase))
        {
            var start = Editor.SelectionStart;
            Editor.Text = Editor.Text.Remove(start, Editor.SelectionLength).Insert(start, ReplaceBox.Text);
            Editor.SelectionStart = start + ReplaceBox.Text.Length;
        }

        FindNext_Click(sender, e);
    }

    private void ReplaceAll_Click(object sender, RoutedEventArgs e)
    {
        var query = FindBox.Text;
        if (string.IsNullOrEmpty(query)) return;

        var text = Editor.Text;
        var builder = new StringBuilder();
        var position = 0;
        var count = 0;

        while (true)
        {
            var index = text.IndexOf(query, position, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                builder.Append(text, position, text.Length - position);
                break;
            }

            builder.Append(text, position, index - position);
            builder.Append(ReplaceBox.Text);
            position = index + query.Length;
            count++;
        }

        if (count > 0) Editor.Text = builder.ToString();
    }

    // ── 字体字号 ────────────────────────────────────────────────

    private void InitFontBoxes()
    {
        foreach (var font in EditorFonts) FontBox.Items.Add(font);
        foreach (var size in EditorSizes) SizeBox.Items.Add(size.ToString("0"));

        var settings = App.Settings.Current;
        var family = string.IsNullOrWhiteSpace(settings.MarkdownEditorFont) ? "微软雅黑" : settings.MarkdownEditorFont!;
        var sizeValue = settings.MarkdownEditorFontSize >= 8 ? settings.MarkdownEditorFontSize : 15;

        FontBox.SelectedItem = FontBox.Items.Contains(family) ? family : "微软雅黑";
        SizeBox.SelectedItem = sizeValue.ToString("0");
    }

    private void Font_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (FontBox.SelectedItem is not string family || Editor is null) return;

        try { Editor.FontFamily = new Microsoft.UI.Xaml.Media.FontFamily(family); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MarkdownStudioWindow", "Views/Markdown/MarkdownStudioWindow.xaml.cs:516", __ex); }
        App.Settings.Current.MarkdownEditorFont = family;
        App.Settings.Save();
    }

    private void Size_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SizeBox.SelectedItem is not string raw || !double.TryParse(raw, out var size) || Editor is null) return;
        if (size < 8) return;

        Editor.FontSize = size;
        App.Settings.Current.MarkdownEditorFontSize = size;
        App.Settings.Save();
    }

    // ── 视图 ────────────────────────────────────────────────────

    private void ViewMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioMenuFlyoutItem item || item.Tag is not string tag) return;

        _viewMode = tag == "Preview" ? ViewMode.Preview : ViewMode.Edit;

        ApplyViewMode();

        if (_viewMode != ViewMode.Preview) return;

        // 第一次进预览才建 WebView2；就绪前切走也没关系，导航完成后会再看一次视图状态。
        if (_preview is null) _ = StartPreviewAsync();
        else ScheduleRender(immediate: true);
    }

    private void ApplyViewMode()
    {
        var preview = _viewMode == ViewMode.Preview;

        EditorColumn.Width = new GridLength(preview ? 0 : 1, GridUnitType.Star);
        PreviewColumn.Width = new GridLength(preview ? 1 : 0, GridUnitType.Star);
        EditorPane.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
        PreviewHost.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;

        if (EditItem is not null) EditItem.IsChecked = !preview;
        if (PreviewItem is not null) PreviewItem.IsChecked = preview;

        // 切回编辑时把焦点交还文本区，否则键盘输入还会落在已隐藏的控件上。
        if (!preview) Editor.Focus(FocusState.Programmatic);
    }

    /// <summary>把当前内容带去 Typedown 版（块级所见即所得）。两条路线并存，互不覆盖对方文件。</summary>
    private void OpenTypedown_Click(object sender, RoutedEventArgs e)
        => TypedownWindow.Show(EditorText, _filePath);

    private void Stage_Click(object sender, RoutedEventArgs e)
        => Views.Markdown.MarkdownStageWindow.Show(EditorText, CurrentDirectory);

    private string? CurrentDirectory =>
        string.IsNullOrEmpty(_filePath) ? null : Path.GetDirectoryName(_filePath);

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
        try
        {
            var text = await File.ReadAllTextAsync(path);
            _filePath = path;
            RemapIfReady(path);
            SetEditorText(text);
            UpdateChrome();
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
        var text = EditorText;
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
            // 存盘统一 CRLF，别的编辑器打开才不会并成一行。
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
            await File.WriteAllTextAsync(target!, normalized);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "保存失败：" + ex.Message);
            return false;
        }

        _filePath = target;
        _savedText = text;
        _dirty = false;
        UpdateChrome();
        return true;
    }

    private void CopyPlain_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(MarkdownExport.ToPlainText(EditorText));
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "复制失败：" + ex.Message);
        }
    }

    // ── 导出 ────────────────────────────────────────────────────

    private async void ExportText_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileNameWithoutExtension(_filePath),
        };
        picker.FileTypeChoices.Add("纯文本", new List<string> { ".txt" });
        WindowHandle.BindPicker(picker, Root);

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        try { await File.WriteAllTextAsync(file.Path, MarkdownExport.ToPlainText(EditorText)); }
        catch (Exception ex) { AppLog.Warn("markdown", "导出文本失败：" + ex.Message); }
    }

    private async void ExportHtml_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileNameWithoutExtension(_filePath),
        };
        picker.FileTypeChoices.Add("网页", new List<string> { ".html" });
        WindowHandle.BindPicker(picker, Root);

        var file = await picker.PickSaveFileAsync();
        if (file is null) return;

        try
        {
            var title = string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileNameWithoutExtension(_filePath);
            await File.WriteAllTextAsync(file.Path, MarkdownExport.ToHtml(EditorText, title));
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "导出 HTML 失败：" + ex.Message);
        }
    }

    private async void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        if (_exporting) return;
        _exporting = true;

        WebView2? renderer = null;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileNameWithoutExtension(_filePath),
            };
            picker.FileTypeChoices.Add("PDF 文档", new List<string> { ".pdf" });
            WindowHandle.BindPicker(picker, Root);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var title = string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileNameWithoutExtension(_filePath);
            var html = MarkdownExport.ToHtml(EditorText, title);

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

            if (renderer.CoreWebView2 is not null)
                await renderer.CoreWebView2.PrintToPdfAsync(file.Path, null);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "导出 PDF 失败：" + ex.Message);
        }
        finally
        {
            if (renderer is not null)
            {
                try { PdfHost.Children.Remove(renderer); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MarkdownStudioWindow", "Views/Markdown/MarkdownStudioWindow.xaml.cs:777", __ex); }
                try { renderer.Close(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MarkdownStudioWindow", "Views/Markdown/MarkdownStudioWindow.xaml.cs:778", __ex); }
            }

            PdfHost.Width = 0;
            PdfHost.Height = 0;
            _exporting = false;
        }
    }

    // ── 拖放 ────────────────────────────────────────────────────

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "打开";
        }
    }

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            if (items.Count == 0) return;

            if (items[0] is StorageFile file) await OpenPathAsync(file.Path);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "拖放打开失败：" + ex.Message);
        }
    }

    private void Editor_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.S &&
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            e.Handled = true;
            _ = SaveAsync(false);
        }
    }

    // ── 窗口 ────────────────────────────────────────────────────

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
        if (result == ContentDialogResult.None) return;
        if (result == ContentDialogResult.Primary && !await SaveAsync(false)) return;

        _allowClose = true;
        Close();
    }

    private void ClosePreview()
    {
        var web = _preview;
        _preview = null;
        _core = null;
        _previewReady = false;

        if (web is null) return;

        try { PreviewHost.Children.Remove(web); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MarkdownStudioWindow", "Views/Markdown/MarkdownStudioWindow.xaml.cs:867", __ex); }
        WebViewMemory.Close(web, "Markdown 工作台");
    }

    private void SizeToDefault()
    {
        if (_appWindow is null) return;

        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var work = DisplayArea.GetFromWindowId(_appWindow.Id, DisplayAreaFallback.Primary).WorkArea;

            var width = (int)Math.Min(1080 * scale, work.Width * 0.94);
            var height = (int)Math.Min(800 * scale, work.Height * 0.94);
            _appWindow.Resize(new SizeInt32(width, height));
        }
        catch
        {
            _appWindow.Resize(new SizeInt32(1180, 820));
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
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MarkdownStudioWindow", "Views/Markdown/MarkdownStudioWindow.xaml.cs:908", __ex); }
    }
}
