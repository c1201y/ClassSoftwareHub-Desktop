using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace ClassSoftwareHub.Desktop.Pages.Tools;

/// <summary>
/// Markdown 写作页：左编辑、右呈现，导出纯文本 / HTML / PDF。
/// 2026-11-28 重做：命令栏扁平化、视图下拉、1:1 可拖动分栏；编辑区改用 RichEditBox 做纯文本写作面。
/// 侧边栏打开的独立窗口是主入口，主界面里的页面版本共用这一套布局。
/// </summary>
public sealed partial class MarkdownToolPage : Page
{
    private enum ViewMode
    {
        Split,
        EditOnly,
        PreviewOnly,
    }

    private const string DefaultFontFamily = "微软雅黑";
    private const double DefaultFontSize = 15;
    private const double SplitterWidth = 14;
    private const double MinPaneWidth = 220;

    // ⛔ 段落行距不要写进文档格式（2026-11-29）。
    // 原来用 LineSpacingRule.Multiple + 1.0 —— 口径上就是单倍，但 RichEdit 走 Multiple 分支时
    // 插入符高度要按规则重算，实测出来光标比字高、贴着行底，就是用户说的「些许错位感」。
    // 微软雅黑的自然单倍行高本来就接近预览正文的比例，不设段落行距两边已经对得上。

    private static readonly string[] EditorFonts =
    {
        "微软雅黑", "等线", "宋体", "楷体", "仿宋",
        "Segoe UI", "Georgia", "Times New Roman", "Cascadia Mono", "Consolas",
    };

    private static readonly double[] EditorSizes = { 12, 13, 14, 15, 16, 18, 20, 24 };

    private WebView2? _web;
    private DispatcherQueueTimer? _renderTimer;
    private DispatcherQueueTimer? _highlightTimer;
    private DispatcherQueueTimer? _noticeTimer;

    private string? _filePath;
    private bool _dirty;
    private bool _suppressDirty;
    private bool _highlighting;
    private string _highlightText = "";
    private ElementTheme _highlightTheme = ElementTheme.Default;
    private int _highlightCaretLine = -1;
    private bool _highlightCaretPainted;
    private string?[] _paintedLines = Array.Empty<string?>();
    private string _paintedPaletteKey = "";
    private int _lastSelectionPos = -1;

    // 窗口关闭 / 页面卸载之后这个页面的 RichEdit 文档随时会被拆掉，
    // 此时再往里写字符格式是踩在已释放的 COM 对象上，进程直接 fail-fast（0xc0000409）。
    // 2026-11-28 三个崩溃样本都是这条路径，所有落笔入口都要先看这个标志与 IsLoaded。
    private bool _torn;
    private string? _renderedText;
    private ViewMode _viewMode = ViewMode.Split;

    private string _fontFamily = DefaultFontFamily;
    private double _fontSize = DefaultFontSize;
    private bool _typographyReady;

    private string _savedText = "";
    private double _splitRatio = 0.5;
    private bool _splitDragging;

    /// <summary>右键菜单带过来的文件，页面导航后自动打开。</summary>
    public static string? PendingImport { get; set; }

    public bool HasUnsavedChanges => _dirty;

    public string DocumentName => string.IsNullOrEmpty(_filePath) ? "未命名" : Path.GetFileName(_filePath);

    /// <summary>文件名或未保存状态变化时通知外层窗口刷新标题。</summary>
    public event Action? DocumentStateChanged;

    private string? BaseDirectory => string.IsNullOrEmpty(_filePath) ? null : Path.GetDirectoryName(_filePath);

    public MarkdownToolPage() : this(false) { }

    /// <param name="embedded">放进独立窗口时为 true：窗口标题栏已经写着工具名，页面里不再重复。</param>
    public MarkdownToolPage(bool embedded)
    {
        InitializeComponent();

        if (embedded)
        {
            PageTitle.Visibility = Visibility.Collapsed;
            PageRoot.Margin = new Thickness(12, 4, 12, 10);
        }

        var settings = App.Settings.Current;
        if (!string.IsNullOrWhiteSpace(settings.MarkdownEditorFont)) _fontFamily = settings.MarkdownEditorFont;
        if (settings.MarkdownEditorFontSize >= 8) _fontSize = settings.MarkdownEditorFontSize;

        AddAccelerators();
        InitTypography();
        ApplyViewMode();

        // 编辑区的留白改用 Margin 之后，那圈不再属于 RichEditBox，点它不会聚焦。
        // 整栏补一次，保住原来「点到边上也能开始写」的手感。
        // ⚠️ 只在真的没焦点时才抢 —— 在正文里点一下已经聚焦了，再设一次焦点等于白重绘一帧，
        //    插入符的闪烁又要从头计时。
        if (EditorPane is not null)
        {
            EditorPane.PointerPressed += (_, _) =>
            {
                if (EditorBox is not null && EditorBox.FocusState == FocusState.Unfocused)
                    EditorBox.Focus(FocusState.Programmatic);
            };
        }

        // 打开即有光标在闪，点空白处也整块可聚焦：编辑区铺满整栏，不再有「点到边上没反应」的死区。
        Loaded += (_, _) =>
        {
            _torn = false;
            EditorBox?.Focus(FocusState.Programmatic);
            ApplySyntaxHighlight(force: true, includeCaretLine: true);
        };

        // 卸载时先把计时器停掉：窗口关闭后视觉树要拆，留下的回调会去碰已经释放的文档。
        Unloaded += (_, _) => SuspendPainting();
        EditorBox.ActualThemeChanged += (_, _) => ScheduleHighlight();

        UpdateChrome();
        Render();
        SetStatus(Count(""));
    }

    // ── 文档状态 ────────────────────────────────────────────────

    private void UpdateChrome()
    {
        if (FileStatusText is not null)
        {
            FileStatusText.Text = DocumentName + (_dirty ? " · 未保存" : "");
            ToolTipService.SetToolTip(FileStatusText, _filePath ?? "尚未保存到文件");
        }

        DocumentStateChanged?.Invoke();
    }

    /// <summary>以当前内容作为干净基线。</summary>
    private void MarkClean()
    {
        _savedText = EditorText;
        _dirty = false;
    }

    /// <summary>按内容与基线比对脏标记；改字体这类不碰文字的变动不会把文件标成未保存。</summary>
    private void RefreshDirty()
    {
        var changed = !string.Equals(EditorText, _savedText, StringComparison.Ordinal);
        if (changed == _dirty) return;

        _dirty = changed;
        UpdateChrome();
    }

    private void SetEditorText(string text)
    {
        _suppressDirty = true;
        EditorWrite(text);
        EditorBox.TextDocument.Selection.SetRange(0, 0);
        ApplyTypography();
        _suppressDirty = false;

        MarkClean();
        Render();
        SetStatus(Count(EditorText));
        UpdateChrome();

        // TextChanged 可能排在 SetEditorText 之后才送到，_suppressDirty 那时已复位。
        // 下一轮调度里按基线再比一次，刚打开的文件才不会被标成未保存。
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (EditorBox is null) return;
            RefreshDirty();
            SetStatus(Count(EditorText));
        });
    }

    /// <summary>有未保存内容时先问一句；返回 true 表示可以继续（已保存或放弃）。</summary>
    public async Task<bool> ConfirmDiscardAsync()
    {
        if (!_dirty) return true;
        if (XamlRoot is null) return false;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "保存更改？",
            Content = $"「{DocumentName}」还有未保存的更改。",
            PrimaryButtonText = "保存",
            SecondaryButtonText = "不保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        ContentDialogResult result;

        try
        {
            result = await dialog.ShowAsync();
        }
        catch
        {
            return false;
        }

        if (result == ContentDialogResult.Primary) return await SaveAsync(false);
        return result == ContentDialogResult.Secondary;
    }

    // ── 编辑区：RichEditBox 的纯文本读写 ─────────────────────────

    /// <summary>编辑框正文。RichEdit 文档末尾恒带一个段落标记，读出来要去掉那一个。</summary>
    private string EditorText
    {
        get
        {
            if (EditorBox is null) return "";
            EditorBox.TextDocument.GetText(TextGetOptions.None, out var text);
            text ??= "";
            return text.EndsWith("\r", StringComparison.Ordinal) ? text[..^1] : text;
        }
    }

    private int EditorCaretStart => EditorBox?.TextDocument.Selection.StartPosition ?? 0;

    private int EditorCaretLength
    {
        get
        {
            if (EditorBox is null) return 0;
            var selection = EditorBox.TextDocument.Selection;
            return Math.Max(0, selection.EndPosition - selection.StartPosition);
        }
    }

    private string EditorSelected => EditorBox?.TextDocument.Selection.Text ?? "";

    /// <summary>RichEdit 用 \r 分段；界面与存盘里出现的 \n、\r\n 都先归一。</summary>
    private static string ToRichText(string text)
        => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r");

    private void EditorWrite(string text)
    {
        if (EditorBox is null) return;
        EditorBox.TextDocument.SetText(TextSetOptions.None, ToRichText(text));
    }

    private void EditorSelect(int start, int length)
    {
        if (EditorBox is null) return;

        var max = EditorText.Length;
        start = Math.Clamp(start, 0, max);
        length = Math.Clamp(length, 0, max - start);
        EditorBox.TextDocument.Selection.SetRange(start, start + length);
    }

    /// <summary>用新文字替换当前选区，插入后光标落在新文字之后。</summary>
    private void EditorReplaceSelection(string value)
    {
        if (EditorBox is null) return;

        var selection = EditorBox.TextDocument.Selection;
        var start = selection.StartPosition;
        var rich = ToRichText(value);

        selection.SetText(TextSetOptions.None, rich);
        selection.SetRange(start + rich.Length, start + rich.Length);
    }

    // ── 编辑区字体 ──────────────────────────────────────────────

    private void InitTypography()
    {
        _typographyReady = false;

        foreach (var font in EditorFonts) EditorFontBox.Items.Add(font);
        foreach (var size in EditorSizes) EditorSizeBox.Items.Add(size.ToString("0"));

        var fontIndex = Array.IndexOf(EditorFonts, _fontFamily);
        if (fontIndex < 0)
        {
            // 存档里记着列表外的字体也照原样显示，别悄悄换掉。
            EditorFontBox.Items.Add(_fontFamily);
            fontIndex = EditorFontBox.Items.Count - 1;
        }

        EditorFontBox.SelectedIndex = fontIndex;

        var sizeIndex = Array.IndexOf(EditorSizes, _fontSize);
        if (sizeIndex < 0)
        {
            sizeIndex = 0;
            for (var i = 1; i < EditorSizes.Length; i++)
            {
                if (Math.Abs(EditorSizes[i] - _fontSize) < Math.Abs(EditorSizes[sizeIndex] - _fontSize))
                    sizeIndex = i;
            }

            _fontSize = EditorSizes[sizeIndex];
        }

        EditorSizeBox.SelectedIndex = sizeIndex;

        _typographyReady = true;
        ApplyTypography();
    }

    /// <summary>字体与行距对整篇文档生效，同时写入默认字符格式，之后新输入的同款。</summary>
    private void ApplyTypography()
    {
        if (EditorBox is null) return;

        // 字号列表按「像素字号」理解（与预览正文同一把尺），RichEdit 要的是磅值。
        // 直接拿 15 当磅写进去是 20 像素，比右侧正文大一圈，两边排版对不上。
        var points = (float)(_fontSize * 0.75);

        try
        {
            var document = EditorBox.TextDocument;

            var defaultCharacters = document.GetDefaultCharacterFormat();
            defaultCharacters.Name = _fontFamily;
            defaultCharacters.Size = points;
            document.SetDefaultCharacterFormat(defaultCharacters);

            var defaultParagraphs = document.GetDefaultParagraphFormat();
            defaultParagraphs.SetLineSpacing(LineSpacingRule.Single, 0);
            document.SetDefaultParagraphFormat(defaultParagraphs);

            var selection = document.Selection;
            var start = selection.StartPosition;
            var end = selection.EndPosition;

            document.GetText(TextGetOptions.None, out var raw);
            raw ??= "";

            var range = document.GetRange(0, raw.Length);
            range.CharacterFormat.Name = _fontFamily;
            range.CharacterFormat.Size = points;
            range.ParagraphFormat.SetLineSpacing(LineSpacingRule.Single, 0);

            selection.SetRange(Math.Min(start, raw.Length), Math.Min(end, raw.Length));
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "应用编辑器字体失败：" + ex.Message);
        }

        ApplySyntaxHighlight(force: true, includeCaretLine: true);
    }

    private void EditorFont_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_typographyReady || EditorFontBox.SelectedItem is not string font) return;

        _fontFamily = font;
        ApplyTypography();
        SaveTypography();
    }

    private void EditorSize_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_typographyReady || EditorSizeBox.SelectedItem is not string label) return;
        if (!double.TryParse(label, out var size)) return;

        _fontSize = size;
        ApplyTypography();
        SaveTypography();
    }

    private void SaveTypography()
    {
        var settings = App.Settings.Current;
        if (settings.MarkdownEditorFont == _fontFamily
            && Math.Abs(settings.MarkdownEditorFontSize - _fontSize) < 0.01)
            return;

        settings.MarkdownEditorFont = _fontFamily;
        settings.MarkdownEditorFontSize = _fontSize;
        App.Settings.Save();
    }

    // ── 打开与保存 ──────────────────────────────────────────────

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
            WindowHandle.BindPicker(picker, this);

            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            await OpenFileAsync(file.Path);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "选择文件失败：" + ex.Message);
            Flash("无法打开文件选择器。");
        }
    }

    /// <summary>独立窗口与右键菜单调用：读入一个 Markdown 文件。</summary>
    public async Task<bool> OpenFileAsync(string path)
    {
        if (!await ConfirmDiscardAsync()) return false;

        try
        {
            var text = await File.ReadAllTextAsync(path);
            _filePath = path;
            SetEditorText(text);
            Flash("已打开 " + Path.GetFileName(path));
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "打开文件失败：" + ex.Message);
            Flash("无法读取该文件。");
            return false;
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync(false);

    private async void SaveAs_Click(object sender, RoutedEventArgs e) => await SaveAsync(true);

    /// <summary>保存到当前文件；没有文件或点了「另存为」时弹选择器。返回 false 表示没存成。</summary>
    public async Task<bool> SaveAsync(bool saveAs)
    {
        if (EditorBox is null) return false;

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
                WindowHandle.BindPicker(picker, this);

                var file = await picker.PickSaveFileAsync();
                if (file is null) return false;
                target = file.Path;
            }
            catch (Exception ex)
            {
                AppLog.Warn("markdown", "选择保存位置失败：" + ex.Message);
                Flash("无法选择保存位置。");
                return false;
            }
        }

        try
        {
            // 编辑框里是纯 \r 换行，存盘统一成 CRLF，别的编辑器打开才不会并成一行。
            var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
            await File.WriteAllTextAsync(target!, normalized);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "保存失败：" + ex.Message);
            Flash("保存失败，请换一个位置再试。");
            return false;
        }

        _filePath = target;
        MarkClean();
        UpdateChrome();
        Flash("已保存：" + Path.GetFileName(target!));
        return true;
    }

    // ── 编辑辅助 ────────────────────────────────────────────────

    private void AddAccelerators()
    {
        AddAccelerator(VirtualKey.S, VirtualKeyModifiers.Control, () => _ = SaveAsync(false));
        AddAccelerator(VirtualKey.S, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = SaveAsync(true));
        AddAccelerator(VirtualKey.O, VirtualKeyModifiers.Control, () => _ = PickOpenAsync());
        AddAccelerator(VirtualKey.F, VirtualKeyModifiers.Control, () => ShowFind());
        AddAccelerator(VirtualKey.H, VirtualKeyModifiers.Control, () => ShowFind(focusReplace: true));
        AddAccelerator(VirtualKey.B, VirtualKeyModifiers.Control, () => Wrap("**"));
        AddAccelerator(VirtualKey.I, VirtualKeyModifiers.Control, () => Wrap("*"));
        AddAccelerator(VirtualKey.K, VirtualKeyModifiers.Control, InsertLink);
    }

    private void AddAccelerator(VirtualKey key, VirtualKeyModifiers modifiers, Action action)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };

        accelerator.Invoked += (_, args) =>
        {
            args.Handled = true;
            action();
        };

        KeyboardAccelerators.Add(accelerator);
    }

    private static bool IsDown(VirtualKey key)
        => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void EditorBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && !IsDown(VirtualKey.Control) && !IsDown(VirtualKey.Shift))
        {
            if (ContinueList()) e.Handled = true;
            return;
        }

        if (e.Key == VirtualKey.Tab)
        {
            Indent(backward: IsDown(VirtualKey.Shift));
            e.Handled = true;
        }
    }

    /// <summary>列表项回车自动续行；空条目再按回车则退出列表。</summary>
    private bool ContinueList()
    {
        if (EditorBox is null || EditorCaretLength > 0) return false;

        var text = EditorText;
        var caret = Math.Clamp(EditorCaretStart, 0, text.Length);
        var lineStart = caret == 0
            ? 0
            : Math.Max(text.LastIndexOf('\n', caret - 1), text.LastIndexOf('\r', caret - 1)) + 1;
        var lineEnd = NextLineBreak(text, caret);
        if (lineEnd < 0) lineEnd = text.Length;

        // 只在行尾续行，行中间按回车照常断行。
        if (text[caret..lineEnd].Trim().Length > 0) return false;

        var line = text[lineStart..caret];
        var match = Regex.Match(line, @"^(?<lead>\s*)(?<marker>[-*+]|\d+[.)])\s+(?<rest>.*)$");
        if (!match.Success) return false;

        var rest = match.Groups["rest"].Value;

        if (rest.Trim().Length == 0)
        {
            EditorSelect(lineStart, caret - lineStart);
            EditorReplaceSelection("");
            return true;
        }

        var marker = match.Groups["marker"].Value;

        if (char.IsDigit(marker[0]))
        {
            var number = int.Parse(marker[..^1]);
            marker = (number + 1) + marker[^1..];
        }

        var task = Regex.IsMatch(rest, @"^\[[ xX]\]\s") ? "[ ] " : "";
        EditorReplaceSelection("\n" + match.Groups["lead"].Value + marker + " " + task);
        return true;
    }

    private void Indent(bool backward)
    {
        if (EditorBox is null) return;

        var text = EditorText;

        if (!backward)
        {
            EditorReplaceSelection("  ");
            return;
        }

        if (EditorCaretLength > 0)
        {
            EditorReplaceSelection("");
            return;
        }

        var start = Math.Clamp(EditorCaretStart, 0, text.Length);
        if (start >= 2 && text[(start - 2)..start] == "  ")
        {
            EditorSelect(start - 2, 2);
            EditorReplaceSelection("");
        }
    }

    private void Wrap(string token)
    {
        if (EditorBox is null) return;

        var selected = EditorSelected;
        var start = EditorCaretStart;

        var wrapped = selected.Length >= token.Length * 2
                      && selected.StartsWith(token, StringComparison.Ordinal)
                      && selected.EndsWith(token, StringComparison.Ordinal);

        if (wrapped)
        {
            var inner = selected[token.Length..^token.Length];
            ReplaceRange(start, selected.Length, inner, start, inner.Length);
        }
        else
        {
            ReplaceRange(start, selected.Length, token + selected + token,
                start + token.Length, selected.Length);
        }

        EditorBox.Focus(FocusState.Programmatic);
    }

    private void PrefixLine(string prefix)
    {
        if (EditorBox is null) return;

        var text = EditorText;
        var start = Math.Clamp(EditorCaretStart, 0, text.Length);
        var lineStart = start == 0
            ? 0
            : Math.Max(text.LastIndexOf('\n', start - 1), text.LastIndexOf('\r', start - 1)) + 1;

        if (string.CompareOrdinal(text, lineStart, prefix, 0, prefix.Length) == 0)
        {
            ReplaceRange(lineStart, prefix.Length, "", Math.Max(lineStart, start - prefix.Length), 0);
        }
        else
        {
            ReplaceRange(lineStart, 0, prefix, start + prefix.Length, 0);
        }

        EditorBox.Focus(FocusState.Programmatic);
    }

    /// <summary>替换一段文字并落好选区；走选区替换而不是整篇重写，尽量保住撤销栈。</summary>
    private void ReplaceRange(int start, int length, string replacement, int newStart, int newLength)
    {
        if (EditorBox is null) return;

        var max = EditorText.Length;
        start = Math.Clamp(start, 0, max);
        length = Math.Clamp(length, 0, max - start);

        var rich = ToRichText(replacement);
        var selection = EditorBox.TextDocument.Selection;

        selection.SetRange(start, start + length);
        selection.SetText(TextSetOptions.None, rich);

        var after = max - length + rich.Length;
        var caret = Math.Clamp(newStart, 0, after);
        selection.SetRange(caret, Math.Clamp(caret + newLength, caret, after));
    }

    private void Bold_Click(object sender, RoutedEventArgs e) => Wrap("**");

    private void Italic_Click(object sender, RoutedEventArgs e) => Wrap("*");

    private void Code_Click(object sender, RoutedEventArgs e) => Wrap("`");

    private void Heading_Click(object sender, RoutedEventArgs e) => PrefixLine("## ");

    private void Bullet_Click(object sender, RoutedEventArgs e) => PrefixLine("- ");

    private void Quote_Click(object sender, RoutedEventArgs e) => PrefixLine("> ");

    private void Link_Click(object sender, RoutedEventArgs e) => InsertLink();

    private void InsertLink()
    {
        if (EditorBox is null) return;

        var start = EditorCaretStart;
        var selected = EditorSelected;
        var label = selected.Length > 0 ? selected : "链接文字";

        ReplaceRange(start, selected.Length, $"[{label}](https://)",
            start + label.Length + 3, 8);

        EditorBox.Focus(FocusState.Programmatic);
    }

    private void Image_Click(object sender, RoutedEventArgs e)
    {
        if (EditorBox is null) return;

        var start = EditorCaretStart;
        ReplaceRange(start, EditorCaretLength, "![](图片地址)", start + 4, 4);

        EditorBox.Focus(FocusState.Programmatic);
    }

    private void Table_Click(object sender, RoutedEventArgs e)
    {
        if (EditorBox is null) return;

        var text = EditorText;
        var start = Math.Clamp(EditorCaretStart, 0, text.Length);
        var lead = start > 0 && text[start - 1] != '\n' ? "\n" : "";

        ReplaceRange(start, 0,
            lead + "| 列一 | 列二 |\n| --- | --- |\n| 内容 | 内容 |\n",
            start + lead.Length, 0);

        EditorBox.Focus(FocusState.Programmatic);
    }

    // ── 粘贴：一律按纯文本进来，免得带着网页格式把整篇排版打乱 ──────

    private async void EditorBox_Paste(object sender, TextControlPasteEventArgs e)
    {
        if (EditorBox is null) return;
        e.Handled = true;

        var selection = EditorBox.TextDocument.Selection;
        var start = selection.StartPosition;
        var end = selection.EndPosition;

        try
        {
            var view = Clipboard.GetContent();
            if (!view.Contains(StandardDataFormats.Text)) return;

            var text = await view.GetTextAsync();
            if (text.Length == 0) return;

            var rich = ToRichText(text);
            var target = EditorBox.TextDocument.Selection;
            target.SetRange(start, end);
            target.SetText(TextSetOptions.None, rich);
            target.SetRange(start + rich.Length, start + rich.Length);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "粘贴失败：" + ex.Message);
        }
    }

    // ── 查找与替换 ──────────────────────────────────────────────

    private void Find_Click(object sender, RoutedEventArgs e) => ShowFind();

    private void FindClose_Click(object sender, RoutedEventArgs e) => CloseFind();

    private void ShowFind(bool focusReplace = false)
    {
        FindBar.Visibility = Visibility.Visible;

        var selected = EditorSelected;
        if (selected.Length is > 0 and <= 80 && !selected.Contains('\n') && !selected.Contains('\r'))
            FindBox.Text = selected;

        if (focusReplace)
        {
            ReplaceBox.Focus(FocusState.Programmatic);
            ReplaceBox.SelectAll();
        }
        else
        {
            FindBox.Focus(FocusState.Programmatic);
            FindBox.SelectAll();
        }
    }

    private void CloseFind()
    {
        FindBar.Visibility = Visibility.Collapsed;
        EditorBox.Focus(FocusState.Programmatic);
    }

    private void FindBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            Find(backward: IsDown(VirtualKey.Shift));
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Escape)
        {
            CloseFind();
            e.Handled = true;
        }
    }

    private void FindPrev_Click(object sender, RoutedEventArgs e) => Find(backward: true);

    private void FindNext_Click(object sender, RoutedEventArgs e) => Find(backward: false);

    private bool Find(bool backward)
    {
        var needle = FindBox.Text ?? "";
        if (needle.Length == 0) return false;

        var text = EditorText;
        var caret = Math.Clamp(EditorCaretStart, 0, text.Length);

        int index;

        if (backward)
        {
            var from = Math.Clamp(caret - 1, 0, Math.Max(0, text.Length - 1));
            index = text.Length == 0 ? -1 : text.LastIndexOf(needle, from, StringComparison.OrdinalIgnoreCase);
            if (index < 0) index = text.LastIndexOf(needle, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            var from = Math.Clamp(caret + EditorCaretLength, 0, text.Length);
            index = from <= text.Length
                ? text.IndexOf(needle, from, StringComparison.OrdinalIgnoreCase)
                : -1;
            if (index < 0) index = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
        }

        if (index < 0)
        {
            Flash("没有找到「" + needle + "」。");
            return false;
        }

        EditorSelect(index, needle.Length);
        EditorBox.Focus(FocusState.Programmatic);
        return true;
    }

    private void Replace_Click(object sender, RoutedEventArgs e)
    {
        if (EditorBox is null) return;

        var needle = FindBox.Text ?? "";
        if (needle.Length == 0) return;

        var selected = EditorSelected;
        if (string.Equals(selected, needle, StringComparison.OrdinalIgnoreCase))
        {
            var start = EditorCaretStart;
            var replacement = ReplaceBox.Text ?? "";
            ReplaceRange(start, selected.Length, replacement, start + replacement.Length, 0);
        }

        Find(backward: false);
    }

    private void ReplaceAll_Click(object sender, RoutedEventArgs e)
    {
        if (EditorBox is null) return;

        var needle = FindBox.Text ?? "";
        if (needle.Length == 0) return;

        var text = EditorText;
        var replacement = ReplaceBox.Text ?? "";
        var builder = new StringBuilder();
        var count = 0;
        var position = 0;

        while (true)
        {
            var index = text.IndexOf(needle, position, StringComparison.OrdinalIgnoreCase);
            if (index < 0) break;

            builder.Append(text, position, index - position);
            builder.Append(replacement);
            position = index + needle.Length;
            count++;
        }

        if (count == 0)
        {
            Flash("没有找到「" + needle + "」。");
            return;
        }

        builder.Append(text, position, text.Length - position);
        EditorWrite(builder.ToString());
        EditorBox.TextDocument.Selection.SetRange(0, 0);
        Flash($"已替换 {count} 处。");
    }

    // ── 视图与分栏 ──────────────────────────────────────────────

    private void ViewModeItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag }) return;
        if (!Enum.TryParse<ViewMode>(tag, out var mode)) return;

        _viewMode = mode;
        ApplyViewMode();

        // 切完视图把焦点还回写作面，否则要再点一下编辑区才能接着打字。
        if (mode != ViewMode.PreviewOnly) EditorBox?.Focus(FocusState.Programmatic);
    }

    private void ApplyViewMode()
    {
        switch (_viewMode)
        {
            case ViewMode.EditOnly:
                EditorColumn.Width = new GridLength(1, GridUnitType.Star);
                PreviewColumn.Width = new GridLength(0);
                SplitterColumn.Width = new GridLength(0);
                Splitter.Visibility = Visibility.Collapsed;
                EditorPane.Visibility = Visibility.Visible;
                PreviewPane.Visibility = Visibility.Collapsed;
                break;

            case ViewMode.PreviewOnly:
                EditorColumn.Width = new GridLength(0);
                PreviewColumn.Width = new GridLength(1, GridUnitType.Star);
                SplitterColumn.Width = new GridLength(0);
                Splitter.Visibility = Visibility.Collapsed;
                EditorPane.Visibility = Visibility.Collapsed;
                PreviewPane.Visibility = Visibility.Visible;
                break;

            default:
                EditorColumn.Width = new GridLength(_splitRatio, GridUnitType.Star);
                PreviewColumn.Width = new GridLength(1 - _splitRatio, GridUnitType.Star);
                SplitterColumn.Width = new GridLength(SplitterWidth);
                Splitter.Visibility = Visibility.Visible;
                EditorPane.Visibility = Visibility.Visible;
                PreviewPane.Visibility = Visibility.Visible;
                break;
        }

        SplitViewItem.IsChecked = _viewMode == ViewMode.Split;
        EditViewItem.IsChecked = _viewMode == ViewMode.EditOnly;
        PreviewViewItem.IsChecked = _viewMode == ViewMode.PreviewOnly;
    }

    private void ResetSplit_Click(object sender, RoutedEventArgs e)
    {
        _splitRatio = 0.5;
        _viewMode = ViewMode.Split;
        ApplyViewMode();
        Flash("已恢复默认分栏。");
    }

    private void Splitter_PointerEntered(object sender, PointerRoutedEventArgs e)
        => SplitterLine.Background = Services.ThemeBrush.Get(this, "AccentFillColorDefaultBrush");

    private void Splitter_PointerExited(object sender, PointerRoutedEventArgs e)
        => SplitterLine.Background = Services.ThemeBrush.Get(this, "ControlStrokeColorDefaultBrush");

    private void Splitter_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_viewMode != ViewMode.Split) return;

        _splitDragging = Splitter.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void Splitter_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_splitDragging) return;

        var total = ContentGrid.ActualWidth - SplitterColumn.ActualWidth;
        if (total <= MinPaneWidth * 2) return;

        var editorWidth = e.GetCurrentPoint(ContentGrid).Position.X - SplitterColumn.ActualWidth / 2;
        editorWidth = Math.Clamp(editorWidth, MinPaneWidth, total - MinPaneWidth);

        EditorColumn.Width = new GridLength(editorWidth, GridUnitType.Pixel);
        PreviewColumn.Width = new GridLength(total - editorWidth, GridUnitType.Pixel);
        e.Handled = true;
    }

    private void Splitter_PointerReleased(object sender, PointerRoutedEventArgs e)
        => FinishSplitDrag(e.Pointer);

    private void Splitter_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        => FinishSplitDrag(null);

    /// <summary>拖完把像素宽折算成比例，窗口缩放时两栏还能按同一比例跟着变。</summary>
    private void FinishSplitDrag(Pointer? pointer)
    {
        if (!_splitDragging) return;
        _splitDragging = false;

        if (pointer is not null) Splitter.ReleasePointerCapture(pointer);

        var total = EditorColumn.ActualWidth + PreviewColumn.ActualWidth;
        if (total > 0)
            _splitRatio = Math.Clamp(EditorColumn.ActualWidth / total, 0.2, 0.8);

        ApplyViewMode();
    }

    private void EditorBox_TextChanged(object sender, RoutedEventArgs e)
    {
        // 语法着色会改字符格式，RichEdit 把它也算一次内容变化；别让它自己触发自己。
        if (EditorBox is null || _highlighting) return;

        if (!_suppressDirty) RefreshDirty();

        ScheduleHighlight();

        if (_renderTimer is null)
        {
            _renderTimer = DispatcherQueue.CreateTimer();
            _renderTimer.Interval = TimeSpan.FromMilliseconds(120);
            _renderTimer.IsRepeating = false;
            _renderTimer.Tick += (_, _) =>
            {
                Render();
                SetStatus(Count(EditorText));
            };
        }

        // 连续输入只渲染最后一次，避免长文档每敲一个字都重排整页。
        _renderTimer.Stop();
        _renderTimer.Start();
    }

    private void EditorBox_SelectionChanged(object sender, RoutedEventArgs e)
    {
        if (EditorBox is null || _torn) return;

        // RichEdit 常对同一个位置连发几次；位置没动就不用再排一轮着色。
        var position = EditorBox.TextDocument.Selection.StartPosition;
        if (position == _lastSelectionPos) return;
        _lastSelectionPos = position;

        ScheduleHighlight();
    }

    private void Render()
    {
        if (Preview is null || EditorBox is null || _torn) return;

        var text = EditorText;
        if (string.Equals(text, _renderedText, StringComparison.Ordinal)) return;
        _renderedText = text;

        MarkdownView.Render(
            Preview,
            text,
            Services.ThemeBrush.Get(this, "TextFillColorPrimaryBrush"),
            baseDirectory: BaseDirectory);
    }

    // ── 编辑区语法着色 ──────────────────────────────────────────

    private readonly record struct InlinePalette(
        Color Base, Color Heading, Color Marker, Color Quote,
        Color Code, Color Link, Color Url);

    private static readonly Regex HeadingPattern = new(@"^(#{1,6})(\s+)", RegexOptions.Compiled);
    private static readonly Regex ListPattern = new(@"^([-*+]|\d{1,3}[.)])(\s+)", RegexOptions.Compiled);

    // **粗体** / *斜体* / `行内代码` / ~~删除线~~ / [链接](地址)，按顺序优先匹配。
    private static readonly Regex InlinePattern = new(
        @"\*\*(?<bv>[^*\r\n]+?)\*\*" +
        @"|\*(?<iv>[^*\r\n]+?)\*" +
        @"|`(?<cv>[^`\r\n]+?)`" +
        @"|~~(?<sv>[^~\r\n]+?)~~" +
        @"|!?\[(?<lv>[^\]\r\n]*)\]\((?<uv>[^)\r\n]*)\)",
        RegexOptions.Compiled);

    private void ScheduleHighlight()
    {
        if (EditorBox is null || _torn) return;

        if (_highlightTimer is null)
        {
            _highlightTimer = DispatcherQueue.CreateTimer();
            _highlightTimer.Interval = TimeSpan.FromMilliseconds(320);
            _highlightTimer.IsRepeating = false;
            _highlightTimer.Tick += (_, _) => ApplySyntaxHighlight();
        }

        _highlightTimer.Stop();
        _highlightTimer.Start();
    }

    /// <summary>
    /// 给编辑区上 Markdown 记号色。光标所在行不碰 —— 中文输入法的组合串就在那一行，
    /// 改格式有可能把它打断；等光标移走后的下一轮自然补上。
    /// </summary>
    private void ApplySyntaxHighlight(bool force = false, bool includeCaretLine = false)
    {
        if (EditorBox is null || _torn || !EditorBox.IsLoaded || _highlighting) return;

        EditorBox.TextDocument.GetText(TextGetOptions.None, out var raw);
        raw ??= "";
        if (raw.Length > 120000) return;

        var theme = EditorBox.ActualTheme;
        var selection = EditorBox.TextDocument.Selection;
        var selStart = selection.StartPosition;
        var selEnd = selection.EndPosition;
        var caretLine = LineIndexAt(raw, selStart);

        // 着色本身也会让 RichEdit 报一次 TextChanged。没有新变化就不再刷，
        // 否则「着色 → 变化 → 再着色」会彼此推着转个不停。
        if (!force && raw == _highlightText && theme == _highlightTheme && caretLine == _highlightCaretLine
            && includeCaretLine == _highlightCaretPainted)
            return;

        _highlightText = raw;
        _highlightTheme = theme;
        _highlightCaretLine = caretLine;
        _highlightCaretPainted = includeCaretLine;

        var baseColor = (Services.ThemeBrush.Get(this, "TextFillColorPrimaryBrush") as SolidColorBrush)?.Color;
        var palette = PaletteFor(theme, baseColor);

        // 只重刷变过的那几行。原来每敲一个字都把整篇重画一遍，几百行就有上千次格式写入，
        // UI 线程被拖住（鼠标发飘），撤销记录也被灌满。
        var paletteKey = theme + "|" + baseColor?.ToString();
        var paletteChanged = paletteKey != _paintedPaletteKey;
        _paintedPaletteKey = paletteKey;

        var lines = raw.Split('\r');
        if (_paintedLines.Length != lines.Length) Array.Resize(ref _paintedLines, lines.Length);

        // ⛔⛔ 先算这一轮到底有没有行**真的**要改格式（2026-11-29 修「插入符闪得很不规律」）。
        //    下面那对 BatchDisplayUpdates / ApplyDisplayUpdates 本身就会强制整块重绘一次。
        //    只要它在「一行都不用改」的时候也被执行，插入符的闪烁节奏就被一次次打断 ——
        //    表现是「常亮很久 → 突然闪两下 → 又常亮」。光标在行间移动（只更新哨兵）也是同理，
        //    所以这里把「待画行」单独挑出来，一个都没有就完全不碰文档。
        var signatures = new string[lines.Length];
        var toPaint = new List<int>();
        var inFenceScan = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.TrimStart();
            var isFence = trimmed.StartsWith("```", StringComparison.Ordinal)
                || trimmed.StartsWith("~~~", StringComparison.Ordinal);
            if (isFence) inFenceScan = !inFenceScan;

            var skipCaret = i == caretLine && !includeCaretLine;

            // 光标行用哨兵占位：这一轮不画，下一轮光标移走后签名对不上，自然补画。
            signatures[i] = skipCaret ? "\u0002" : (isFence || inFenceScan ? "F" : "-") + line;

            if (skipCaret) continue;
            if (paletteChanged || _paintedLines[i] != signatures[i]) toPaint.Add(i);
        }

        if (toPaint.Count == 0)
        {
            // 没有任何字符格式要写：只把签名记下来（光标行转成哨兵也走这条），一行都不重绘。
            for (var i = 0; i < lines.Length; i++) _paintedLines[i] = signatures[i];
            return;
        }

        // 一轮着色要给几十上百个区间写字符格式。逐个提交时 RichEdit 每次都重排一遍，
        // 插入符跟着重画 —— 鼠标停在文本上时指针形状就在箭头和 I 形之间跳。
        // 批到一次提交里，重排只发生一次。
        var document = EditorBox.TextDocument;
        var batched = false;
        try
        {
            document.BatchDisplayUpdates();
            batched = true;
        }
        catch (Exception ex)
        {
            AppLog.Debug("markdown", "批量刷新无法开启：" + ex.Message);
        }

        _highlighting = true;
        try
        {
            var lineStart = 0;
            var inFence = false;
            var next = 0;                       // toPaint 的游标，按行号升序走

            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trimmed = line.TrimStart();
                var isFence = trimmed.StartsWith("```", StringComparison.Ordinal)
                    || trimmed.StartsWith("~~~", StringComparison.Ordinal);
                if (isFence) inFence = !inFence;

                if (next < toPaint.Count && toPaint[next] == i)
                {
                    next++;
                    HighlightLine(line, lineStart, isFence || inFence, palette);
                }

                _paintedLines[i] = signatures[i];
                lineStart += line.Length + 1;
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "语法着色失败：" + ex.Message);
        }
        finally
        {
            _highlighting = false;

            if (batched)
            {
                try { document.ApplyDisplayUpdates(); }
                catch (Exception ex) { AppLog.Debug("markdown", "批量刷新收尾失败：" + ex.Message); }
            }
        }

        if (selection.StartPosition != selStart || selection.EndPosition != selEnd)
            selection.SetRange(Math.Min(selStart, raw.Length), Math.Min(selEnd, raw.Length));
    }

    private void HighlightLine(string line, int lineStart, bool codeLine, InlinePalette palette)
    {
        if (line.Length == 0) return;

        var trimmed = line.TrimStart();
        var indent = line.Length - trimmed.Length;

        if (codeLine)
        {
            PaintRange(lineStart + indent, line.Length - indent, palette.Code);
            return;
        }

        if (trimmed.Length == 0) return;

        PaintRange(lineStart, line.Length, palette.Base);

        if (trimmed[0] == '#')
        {
            var heading = HeadingPattern.Match(trimmed);
            if (heading.Success)
            {
                var hashes = heading.Groups[1].Length;
                PaintRange(lineStart + indent, hashes, palette.Marker);
                PaintRange(lineStart + indent + hashes, line.Length - indent - hashes,
                    palette.Heading, bold: FormatEffect.On);
                return;
            }
        }

        if (trimmed[0] == '>')
        {
            PaintRange(lineStart + indent, line.Length - indent, palette.Quote);
            PaintRange(lineStart + indent, 1, palette.Marker);
            return;
        }

        var list = ListPattern.Match(trimmed);
        if (list.Success)
        {
            PaintRange(lineStart + indent, list.Groups[1].Length, palette.Marker);
            PaintInline(line, lineStart, indent + list.Length, palette);
            return;
        }

        PaintInline(line, lineStart, 0, palette);
    }

    private void PaintInline(string line, int lineStart, int from, InlinePalette palette)
    {
        if (from >= line.Length) return;

        var segment = line.Substring(from);
        var segmentStart = lineStart + from;

        foreach (Match match in InlinePattern.Matches(segment))
        {
            var tokenStart = segmentStart + match.Index;

            // 先整段刷成记号色（把 ** ~~ ` 这些符号淡化），再把内容盖回去。
            PaintRange(tokenStart, match.Length, palette.Marker);

            if (match.Groups["bv"].Success)
            {
                var g = match.Groups["bv"];
                PaintRange(segmentStart + g.Index, g.Length, palette.Base, bold: FormatEffect.On);
            }
            else if (match.Groups["iv"].Success)
            {
                var g = match.Groups["iv"];
                PaintRange(segmentStart + g.Index, g.Length, palette.Base, italic: FormatEffect.On);
            }
            else if (match.Groups["cv"].Success)
            {
                var g = match.Groups["cv"];
                PaintRange(segmentStart + g.Index, g.Length, palette.Code);
            }
            else if (match.Groups["sv"].Success)
            {
                var g = match.Groups["sv"];
                PaintRange(segmentStart + g.Index, g.Length, palette.Quote, strike: FormatEffect.On);
            }
            else if (match.Groups["lv"].Success)
            {
                var label = match.Groups["lv"];
                var url = match.Groups["uv"];
                if (label.Length > 0)
                    PaintRange(segmentStart + label.Index, label.Length, palette.Link, underline: UnderlineType.Single);
                if (url.Length > 0)
                    PaintRange(segmentStart + url.Index, url.Length, palette.Url);
            }
        }
    }

    private void PaintRange(int start, int length, Color color,
        FormatEffect bold = FormatEffect.Off,
        FormatEffect italic = FormatEffect.Off,
        UnderlineType underline = UnderlineType.None,
        FormatEffect strike = FormatEffect.Off)
    {
        if (length <= 0 || EditorBox is null || _torn) return;

        var format = EditorBox.TextDocument.GetRange(start, start + length).CharacterFormat;
        format.ForegroundColor = color;
        format.Bold = bold;
        format.Italic = italic;
        format.Underline = underline;
        format.Strikethrough = strike;
    }

    private static int LineIndexAt(string text, int position)
    {
        if (position <= 0) return 0;

        var index = 0;
        var limit = Math.Min(position, text.Length);
        for (var i = 0; i < limit; i++)
            if (text[i] == '\r') index++;

        return index;
    }

    private static InlinePalette PaletteFor(ElementTheme theme, Color? baseColor)
    {
        var dark = theme == ElementTheme.Dark;

        return dark
            ? new InlinePalette(
                Base: baseColor ?? Color.FromArgb(255, 0xFF, 0xFF, 0xFF),
                Heading: Color.FromArgb(255, 0xE0, 0x6C, 0x75),
                Marker: Color.FromArgb(255, 0x7C, 0x84, 0x90),
                Quote: Color.FromArgb(255, 0x9D, 0xA4, 0xAE),
                Code: Color.FromArgb(255, 0xD1, 0x9A, 0x66),
                Link: Color.FromArgb(255, 0x8F, 0xC8, 0x7F),
                Url: Color.FromArgb(255, 0x6E, 0x76, 0x81))
            : new InlinePalette(
                Base: baseColor ?? Color.FromArgb(255, 0x1F, 0x23, 0x28),
                Heading: Color.FromArgb(255, 0xD7, 0x3A, 0x49),
                Marker: Color.FromArgb(255, 0x8C, 0x95, 0x9F),
                Quote: Color.FromArgb(255, 0x57, 0x60, 0x6A),
                Code: Color.FromArgb(255, 0x95, 0x38, 0x00),
                Link: Color.FromArgb(255, 0x09, 0x69, 0xDA),
                Url: Color.FromArgb(255, 0x6E, 0x77, 0x81));
    }

    private static string Count(string? text)
    {
        var value = text ?? "";
        var lines = value.Length == 0 ? 0 : value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Length;

        var words = 0;
        foreach (var ch in value)
            if (!char.IsWhiteSpace(ch)) words++;

        return $"{lines} 行 · {words} 字";
    }

    private static int NextLineBreak(string text, int from)
    {
        var n = text.IndexOf('\n', from);
        var r = text.IndexOf('\r', from);
        if (n < 0) return r;
        if (r < 0) return n;
        return Math.Min(n, r);
    }

    private void Stage_Click(object sender, RoutedEventArgs e)
    {
        var text = EditorText;
        if (text.Trim().Length == 0)
        {
            Flash("还没有内容。");
            return;
        }

        Views.Markdown.MarkdownStageWindow.Show(text, BaseDirectory);
    }

    private void CopyPlain_Click(object sender, RoutedEventArgs e)
    {
        var plain = MarkdownExport.ToPlainText(EditorText);
        if (plain.Length == 0)
        {
            Flash("还没有内容。");
            return;
        }

        try
        {
            var data = new DataPackage();
            data.SetText(plain);
            Clipboard.SetContent(data);
            Clipboard.Flush();
            Flash("已复制纯文本。");
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "复制纯文本失败：" + ex.Message);
            Flash("复制失败，请重试。");
        }
    }

    private async void ExportText_Click(object sender, RoutedEventArgs e)
    {
        var plain = MarkdownExport.ToPlainText(EditorText);
        if (plain.Length == 0)
        {
            Flash("还没有内容。");
            return;
        }

        if (await SaveExportAsync("纯文本", ".txt", plain)) Flash("已导出纯文本。");
    }

    private async void ExportHtml_Click(object sender, RoutedEventArgs e)
    {
        var text = EditorText;
        if (text.Trim().Length == 0)
        {
            Flash("还没有内容。");
            return;
        }

        var html = MarkdownExport.ToHtml(text, DocumentName);
        if (await SaveExportAsync("HTML 文档", ".html", html)) Flash("已导出 HTML。");
    }

    private async void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        var text = EditorText;
        if (text.Trim().Length == 0)
        {
            Flash("还没有内容。");
            return;
        }

        StorageFile? target;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = Path.GetFileNameWithoutExtension(DocumentName) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            };
            picker.FileTypeChoices.Add("PDF 文档", new List<string> { ".pdf" });
            WindowHandle.BindPicker(picker, this);
            target = await picker.PickSaveFileAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "选择 PDF 保存位置失败：" + ex.Message);
            Flash("选择保存位置失败。");
            return;
        }

        if (target is null) return;

        Flash("正在生成 PDF…");

        try
        {
            var web = await EnsureWebAsync();
            if (web?.CoreWebView2 is null)
            {
                Flash("PDF 导出不可用：缺少网页运行环境。");
                return;
            }

            var loaded = new TaskCompletionSource<bool>();
            void OnNavigated(WebView2 _, CoreWebView2NavigationCompletedEventArgs args)
                => loaded.TrySetResult(args.IsSuccess);

            web.NavigationCompleted += OnNavigated;
            web.NavigateToString(MarkdownExport.ToHtml(text, DocumentName));

            var ok = await loaded.Task;
            web.NavigationCompleted -= OnNavigated;

            if (!ok)
            {
                Flash("PDF 生成失败：页面未加载完成。");
                return;
            }

            var printed = await web.CoreWebView2.PrintToPdfAsync(target.Path, null);
            Flash(printed ? "已导出 PDF。" : "PDF 生成失败，请重试。");
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "导出 PDF 失败：" + ex.Message);
            Flash("PDF 生成失败，请重试。");
        }
    }

    private async Task<bool> SaveExportAsync(string typeName, string extension, string content)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = Path.GetFileNameWithoutExtension(DocumentName) + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"),
            };
            picker.FileTypeChoices.Add(typeName, new List<string> { extension });
            WindowHandle.BindPicker(picker, this);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return false;

            await FileIO.WriteTextAsync(file, content);
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "导出失败：" + ex.Message);
            Flash("导出失败，请换一个位置再试。");
            return false;
        }
    }

    /// <summary>PDF 需要真实的 WebView2 内核；只在第一次导出时创建，用完随页面释放。</summary>
    private async Task<WebView2?> EnsureWebAsync()
    {
        if (_web is not null) return _web;

        try
        {
            PdfHost.Width = 820;
            PdfHost.Height = 1120;

            var web = new WebView2
            {
                Width = 820,
                Height = 1120,
                IsHitTestVisible = false,
            };

            PdfHost.Children.Add(web);

            var environment = await App.WebRuntime.GetEnvironmentAsync();
            await web.EnsureCoreWebView2Async(environment);

            _web = web;
            return web;
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "PDF 渲染环境不可用：" + ex.Message);
            return null;
        }
    }

    // ── 状态行 ──────────────────────────────────────────────────

    private void SetStatus(string text)
    {
        if (StatusText is not null) StatusText.Text = text;
    }

    /// <summary>状态行临时显示一句结果，2.5 秒后回到文件名。</summary>
    private void Flash(string message)
    {
        if (FileStatusText is not null) FileStatusText.Text = message;

        if (_noticeTimer is null)
        {
            _noticeTimer = DispatcherQueue.CreateTimer();
            _noticeTimer.Interval = TimeSpan.FromSeconds(2.5);
            _noticeTimer.IsRepeating = false;
            _noticeTimer.Tick += (_, _) => UpdateChrome();
        }

        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    // ── 拖放 ────────────────────────────────────────────────────

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        e.AcceptedOperation = DataPackageOperation.Copy;
        if (e.DragUIOverride is not null) e.DragUIOverride.Caption = "打开";
    }

    private async void Root_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

        IReadOnlyList<IStorageItem> items;

        try
        {
            items = await e.DataView.GetStorageItemsAsync();
        }
        catch
        {
            return;
        }

        var file = items.OfType<StorageFile>().FirstOrDefault(item =>
            Path.GetExtension(item.Name).ToLowerInvariant() is ".md" or ".markdown" or ".txt");

        if (file is null)
        {
            Flash("只支持 Markdown 与文本文件。");
            return;
        }

        await OpenFileAsync(file.Path);
    }

    // ── 页面生命周期 ────────────────────────────────────────────

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (PendingImport is not { Length: > 0 } path) return;

        PendingImport = null;
        _ = OpenFileAsync(path);
    }

    /// <summary>关闭流程一开始就调用：此后任何计时器回调都不再碰编辑区。</summary>
    public void SuspendPainting()
    {
        _torn = true;
        _renderTimer?.Stop();
        _highlightTimer?.Stop();
        _noticeTimer?.Stop();
    }

    /// <summary>关闭被取消（用户选择继续编辑）时恢复。</summary>
    public void ResumePainting()
    {
        if (!_torn) return;
        _torn = false;
        if (EditorBox?.IsLoaded == true) ScheduleHighlight();
    }

    /// <summary>窗口关闭时释放 PDF 用的网页内核。</summary>
    public void CloseWebView()
    {
        SuspendPainting();

        try { _web?.Close(); } catch { }
        _web = null;
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        CloseWebView();
        base.OnNavigatedFrom(e);
    }
}

/// <summary>分栏分隔条：整个命中区换成左右调整光标，内容只是中间一条细线。</summary>
public sealed class MarkdownSplitter : Grid
{
    public MarkdownSplitter()
    {
        Loaded += (_, _) =>
        {
            try
            {
                ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
            }
            catch
            {
                // 个别输入栈取不到光标对象时不影响拖动，只是没有光标提示。
            }
        };
    }
}

/// <summary>
/// 编辑栏容器。存在的唯一目的：把 I 形光标铺满整个编辑栏。
///
/// ⛔ 别改回普通 Grid（2026-11-29）。RichEditBox 的留白用 Margin 之后，左右那一圈不再属于
///    控件本身，鼠标移到留白上会退回箭头、往文字里挪一点又变回 I 形 —— 边缘来回移动就是
///    用户说的「鼠标还在跳」。<c>ProtectedCursor</c> 只有元素自己（派生类）能设，
///    所以单开一个 Grid 子类，跟 <see cref="MarkdownSplitter"/> 是同一套做法。
/// </summary>
public sealed class MarkdownEditorPane : Grid
{
    public MarkdownEditorPane()
    {
        Loaded += (_, _) =>
        {
            try
            {
                ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.IBeam);
            }
            catch
            {
                // 个别输入栈取不到光标对象时不影响输入，只是留白上没有 I 形提示。
            }
        };
    }
}