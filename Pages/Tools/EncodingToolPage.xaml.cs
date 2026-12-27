using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace ClassSoftwareHub.Desktop.Pages.Tools;

public sealed record HashCheckRequest(string Hash, string AppName);

/// <summary>
/// 文件哈希校验页（2026-12-27 重做：母版骨架 + SettingsCard 直接拼接）。
/// </summary>
public sealed partial class EncodingToolPage : Page
{
    private static readonly string[] Algorithms = Core.FileHash.Algorithms;
    private const string EmptyMark = "—";

    private readonly Dictionary<string, TextBlock> _rows = new();

    private string _filePath = "";
    private Dictionary<string, string> _fileHashes = new();
    private CancellationTokenSource? _fileCts;

    public EncodingToolPage()
    {
        InitializeComponent();

        Core.WheelRelay.Attach(this, FileView);

        _rows["MD5"] = Md5Value;
        _rows["SHA-1"] = Sha1Value;
        _rows["SHA-256"] = Sha256Value;
        _rows["SHA-512"] = Sha512Value;
        SetFileRowsEmpty(EmptyMark);

        Unloaded += (_, _) => _fileCts?.Cancel();
    }

    /// <summary>从详情页的校验值带参数进来：填入官方校验值并提示拖入文件。</summary>
    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not HashCheckRequest req || string.IsNullOrWhiteSpace(req.Hash)) return;

        ExpectedBox.Text = req.Hash;
        RefreshMatch();

        var who = string.IsNullOrWhiteSpace(req.AppName) ? "该软件" : "「" + req.AppName + "」";
        FromAppHint.Message = $"已带入{who}的官方校验值，将下载的安装包拖入下方区域后自动核对。";
        FromAppHint.IsOpen = true;
    }

    private void CopyHash_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string name) return;
        if (!_rows.TryGetValue(name, out var row)) return;
        Copy(row.Text, name);
    }

    private void PickFile_Click(object sender, RoutedEventArgs e) => ChooseFile();

    private void DropZone_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // 卡片里的按钮自己处理点击，不要让点击冒泡再弹一次文件选择框
        if (e.OriginalSource is Button or TextBox) return;
        ChooseFile();
    }

    private async void ChooseFile()
    {
        try
        {
            var picker = new FileOpenPicker { ViewMode = PickerViewMode.List, SuggestedStartLocation = PickerLocationId.Downloads };
            picker.FileTypeFilter.Add("*");

            Core.WindowHandle.BindPicker(picker, this);
            var file = await picker.PickSingleFileAsync();
            if (file is null) return;
            await LoadFileAsync(file.Path);
        }
        catch (Exception ex)
        {
            Toast.Text = "选择文件失败：" + ex.Message;
        }
    }

    private void ClearFile_Click(object sender, RoutedEventArgs e)
    {
        _fileCts?.Cancel();
        _filePath = "";
        _fileHashes = new();
        ClearFileButton.IsEnabled = false;
        HashProgress.Visibility = Visibility.Collapsed;
        PickFileButton.IsEnabled = true;
        DropHintText.Text = IdleHint;
        SourceText.Text = IdleSubHint;
        SetFileRowsEmpty(EmptyMark);
        RefreshMatch();
    }

    private const string IdleHint = "把文件拖到这里，或单击选择";
    private const string IdleSubHint = "支持任意文件类型，大文件流式读取";

    private void File_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        DropHintText.Text = "松开鼠标即开始计算哈希";
    }

    private void File_DragLeave(object sender, DragEventArgs e)
    {
        DropHintText.Text = _filePath.Length == 0 ? IdleHint : "可拖入新文件重新计算";
    }

    private async void File_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
            var items = await e.DataView.GetStorageItemsAsync();
            if (items.Count > 0 && items[0] is StorageFile file) await LoadFileAsync(file.Path);
        }
        catch (Exception ex)
        {
            Toast.Text = "拖入的文件读取失败：" + ex.Message;
            DropHintText.Text = IdleHint;
        }
    }

    private async Task LoadFileAsync(string path)
    {
        _filePath = path;
        _fileHashes = new();
        ClearFileButton.IsEnabled = true;
        PickFileButton.IsEnabled = false;
        HashProgress.Visibility = Visibility.Visible;
        SetFileRowsEmpty("计算中…");
        SourceText.Text = $"{System.IO.Path.GetFileName(path)} · 计算中";
        DropHintText.Text = "已选文件，可再拖入新文件重新计算";

        _fileCts?.Cancel();
        var cts = new CancellationTokenSource();
        _fileCts = cts;

        try
        {
            var info = new FileInfo(path);
            var hashes = await Task.Run(() => Core.FileHash.Compute(path, cts.Token), cts.Token);
            if (cts.IsCancellationRequested) return;

            _fileHashes = hashes;
            ApplyFileHashes(hashes);
            SourceText.Text = $"{info.Name}（{SizeText(info.Length)}）· {info.FullName}";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            SourceText.Text = "计算哈希失败：" + ex.Message;
            SetFileRowsEmpty(EmptyMark);
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                HashProgress.Visibility = Visibility.Collapsed;
                PickFileButton.IsEnabled = true;
            }
        }
        RefreshMatch();
    }

    private static string SizeText(long bytes)
        => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.##} GB"
         : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0.##} MB"
         : bytes >= 1L << 10 ? $"{bytes / (double)(1L << 10):0.#} KB"
         : $"{bytes} B";

    private void ApplyFileHashes(Dictionary<string, string> hashes)
    {
        foreach (var name in Algorithms)
            _rows[name].Text = hashes.TryGetValue(name, out var v) && v.Length > 0 ? v : EmptyMark;
    }

    private void SetFileRowsEmpty(string placeholder)
    {
        foreach (var name in Algorithms) _rows[name].Text = placeholder;
    }

    private void Expected_TextChanged(object sender, TextChangedEventArgs e) => RefreshMatch();

    private static string Norm(string s)
        => new string(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private void RefreshMatch()
    {
        var expected = Norm(ExpectedBox.Text ?? "");
        if (expected.Length == 0)
        {
            MatchBar.IsOpen = false;
            return;
        }

        if (_fileHashes.Count == 0)
        {
            MatchBar.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Informational;
            MatchBar.Title = "选择文件后自动比对";
            MatchBar.IsOpen = true;
            return;
        }

        var hit = Algorithms.FirstOrDefault(a => Norm(_rows[a].Text) == expected);
        if (hit is not null)
        {
            MatchBar.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Success;
            MatchBar.Title = $"与 {hit} 一致";
        }
        else
        {
            MatchBar.Severity = Microsoft.UI.Xaml.Controls.InfoBarSeverity.Error;
            MatchBar.Title = "与四种哈希值均不一致";
        }
        MatchBar.IsOpen = true;
    }

    private void Copy(string? text, string what)
    {
        if (string.IsNullOrEmpty(text) || text == EmptyMark || text.StartsWith("计算中")) return;
        try
        {
            var dp = new DataPackage();
            dp.SetText(text);
            Clipboard.SetContent(dp);
            Toast.Text = $"已复制{what}";
        }
        catch { Toast.Text = "复制失败"; }
    }
}
