using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace ClassSoftwareHub.Desktop.Views.Submit.Steps;

/// <summary>
/// 第 4 步：补充信息。整页选填，不实现 <see cref="ISubmitStep"/> —— 没有可拦住前进的条件。
/// </summary>
public sealed partial class SubmitExtraPage : Page
{
    private readonly SubmitDraft? _draft;
    private bool _previewBusy;
    private CancellationTokenSource? _previewCts;

    private SubmitDraft? Draft => _draft;

    public SubmitExtraPage()
    {
        _draft = SubmitSession.Current?.Draft ?? SubmitDraft.CreateEmpty();
        InitializeComponent();
        RefreshPreviewList();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        RefreshPreviewList();
    }

    private async void PreviewUpload_Click(object sender, RoutedEventArgs e)
    {
        if (_draft is null) return;

        // 上传中这颗按钮是「取消」：当前这张立即断，剩下几张不再继续
        if (_previewBusy)
        {
            try { _previewCts?.Cancel(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SubmitExtraPage", "Views/Submit/Steps/SubmitExtraPage.xaml.cs:47", __ex); }
            return;
        }

        var files = await PickPreviewFilesAsync();
        if (files.Count == 0) return;

        if (_draft.Previews.Count + files.Count > SubmitDraft.MaxPreviews)
        {
            ShowHint($"最多 5 张预览图，当前已有 {_draft.Previews.Count} 张。", error: true);
            return;
        }

        var paths = new List<string>();
        foreach (var file in files)
        {
            var path = file.Path;
            if (string.IsNullOrWhiteSpace(path)) continue;

            var problem = PreviewImageProbe.Validate(path);
            if (problem is not null)
            {
                ShowHint($"{file.Name}：{problem}", error: true);
                return;
            }
            paths.Add(path);
        }
        if (paths.Count == 0) return;

        _previewBusy = true;
        _previewCts = new CancellationTokenSource();
        PreviewUploadButton.IsEnabled = true;
        PreviewUploadButton.Content = "取消上传";
        PreviewBar.Visibility = Visibility.Visible;
        PreviewBar.Value = 0;
        PreviewBar.IsIndeterminate = true;
        PreviewHint.Visibility = Visibility.Visible;
        PreviewHint.Text = "正在准备上传…";

        var queue = DispatcherQueue.GetForCurrentThread();

        try
        {
            foreach (var path in paths)
            {
                if (_previewCts.IsCancellationRequested) break;

                var meter = new UploadFeedback.Meter();
                var progress = new Progress<UploadProgress>(p =>
                {
                    PreviewBar.Value = p.Fraction;
                    PreviewBar.IsIndeterminate = false;
                    PreviewHint.Text = $"{Path.GetFileName(path)}：{meter.Format(p)}";
                });

                var result = await OssUpload.UploadAsync(path, OssPurpose.Preview, progress,
                    _previewCts.Token,
                    (text, indeterminate) => queue.TryEnqueue(() =>
                    {
                        PreviewHint.Text = $"{Path.GetFileName(path)}：{text}";
                        PreviewBar.IsIndeterminate = indeterminate;
                    }));
                if (!_draft.Previews.Contains(result.Url)) _draft.Previews.Add(result.Url);

                PreviewHint.Text = result.OrphanMinutes > 0
                    ? $"已上传 {_draft.Previews.Count} 张，请在 {result.OrphanMinutes} 分钟内完成提交，否则会被自动清理。"
                    : $"已上传 {_draft.Previews.Count} 张。";
                RefreshPreviewList();
            }

            if (_previewCts.IsCancellationRequested)
                ShowHint("已取消上传，未传完的预览图可以重新选择再传。", error: false);
        }
        catch (OssUploadException ex)
        {
            ShowHint(ex.Code switch
            {
                OssUploadErrorCode.TooLarge => "图片超过上限，请压缩后重试。",
                OssUploadErrorCode.SignFailed => "站点没有接受这次上传：" + ex.Message,
                OssUploadErrorCode.Unreachable => "连不上提交服务，请检查网络后重试。",
                OssUploadErrorCode.Network => "传输中断，请检查网络后重试。",
                OssUploadErrorCode.Aborted => "已取消上传。",
                _ => "站点拒绝了这次上传：" + ex.Message,
            }, error: true);
        }
        catch (Exception ex)
        {
            ShowHint("上传失败：" + ex.Message, error: true);
        }
        finally
        {
            _previewBusy = false;
            _previewCts.Dispose();
            _previewCts = null;
            PreviewBar.Visibility = Visibility.Collapsed;
            PreviewBar.IsIndeterminate = false;
            PreviewUploadButton.IsEnabled = true;
            PreviewUploadButton.Content = _draft.Previews.Count >= SubmitDraft.MaxPreviews ? "已满 5 张" : "上传预览图";
        }
    }

    private void PreviewRemove_Click(object sender, RoutedEventArgs e)
    {
        if (_draft is null) return;
        if ((sender as FrameworkElement)?.Tag is not string url) return;

        _draft.Previews.Remove(url);
        RefreshPreviewList();
        ShowHint("已移除这张预览图。", error: false);
    }

    private void RefreshPreviewList()
    {
        if (PreviewList is null) return;

        PreviewList.Children.Clear();
        PreviewUploadButton.Content = _draft is not null && _draft.Previews.Count >= SubmitDraft.MaxPreviews
            ? "已满 5 张"
            : "上传预览图";

        if (_draft is null) return;
        foreach (var url in _draft.Previews)
        {
            var image = new Image
            {
                Width = 120,
                Height = 68,
                Stretch = Microsoft.UI.Xaml.Media.Stretch.UniformToFill,
            };
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri)) image.Source = new BitmapImage(uri);

            var text = new TextBlock
            {
                Text = url,
                FontSize = 11,
                Opacity = 0.65,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 340,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var remove = new Button
            {
                Content = "删除",
                Tag = url,
                VerticalAlignment = VerticalAlignment.Center,
            };
            remove.Click += PreviewRemove_Click;

            var body = new Grid
            {
                ColumnDefinitions =
                {
                    new ColumnDefinition { Width = GridLength.Auto },
                    new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) },
                    new ColumnDefinition { Width = GridLength.Auto },
                },
                ColumnSpacing = 10,
            };
            Grid.SetColumn(text, 1);
            Grid.SetColumn(remove, 2);
            body.Children.Add(image);
            body.Children.Add(text);
            body.Children.Add(remove);

            PreviewList.Children.Add(new Border
            {
                Padding = new Thickness(8),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                Child = body,
            });
        }
    }

    private void ShowHint(string message, bool error)
    {
        PreviewHint.Text = message;
        PreviewHint.Opacity = error ? 0.85 : 0.65;
        PreviewHint.Visibility = Visibility.Visible;
    }

    private static async Task<IReadOnlyList<StorageFile>> PickPreviewFilesAsync()
    {
        var picker = new FileOpenPicker
        {
            ViewMode = PickerViewMode.List,
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            CommitButtonText = "选择预览图",
        };
        foreach (var type in new[] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp" })
            picker.FileTypeFilter.Add(type);

        var owner = SubmitSession.Current?.WindowHandle ?? IntPtr.Zero;
        if (owner != IntPtr.Zero) WinRT.Interop.InitializeWithWindow.Initialize(picker, owner);

        return await picker.PickMultipleFilesAsync();
    }
}
