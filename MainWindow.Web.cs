using System.ComponentModel;
using System.Diagnostics;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Views;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using Windows.Graphics;
using Windows.UI;
using WinRT;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop;

public sealed partial class MainWindow
{

    public void OpenExternal(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;

        if (!AllowedExternalSchemes.Contains(uri.Scheme))
        {
            Core.AppLog.Warn("shell", $"拒绝打开非白名单协议的外部链接：{uri.Scheme}");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.ToString()) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("shell", ex, $"打开外部链接（{uri.Scheme}）");
        }
    }

    private static readonly HashSet<string> AllowedExternalSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http",
        "https",
        "ms-windows-store",
    };

    public void OpenStore(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            OpenExternal(url);
            return;
        }

        var storeUri = Core.StoreLink.ToStoreUri(url);
        if (storeUri is null)
        {
            ShowWebSheet(url);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(storeUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("shell", "打开商店失败，改开网页：" + ex.Message);
            OpenExternal(url);
        }
    }

    public void OpenFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("shell", ex, "用系统默认程序打开文件");
        }
    }

    public void RevealFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                return;
            }

            if (!File.Exists(path)) return;
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("shell", ex, "在资源管理器中定位文件");
        }
    }

    private bool _sheetReady;

    private string _sheetUrl = "";

    private bool _sheetSuspended;

    // 网页浮层的代次（2026-12-19，清单 03）：每次打开/关闭都 +1，
    // 在途的 await 回来后发现代次变了就立刻退出，不覆盖新状态。
    private int _sheetEpoch;
    private Storyboard? _sheetStory;
    private int _sheetAnimEpoch;

    public async void ShowWebSheet(string? url, string? title = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        var href = url.Trim();
        var epoch = ++_sheetEpoch;

        if (!href.StartsWith("http", StringComparison.OrdinalIgnoreCase))
        {
            OpenExternal(href);   
            return;
        }

        if (!_runtime.IsAvailable && !_runtime.Probe())
        {
            await ShowRuntimeMissingDialogAsync(href);
            return;
        }

        _sheetUrl = href;
        if (!string.IsNullOrWhiteSpace(title))
        {
            WebSheetTitle.Text = title!;
        }
        else
        {
            try { WebSheetTitle.Text = new Uri(href).Host; } catch { WebSheetTitle.Text = "网页"; }
        }

        WebSheetRing.IsActive = true;

        
        if (_sheetSuspended)
        {
            WebViewMemory.Resume(SheetWeb, "网页浮层");
            _sheetSuspended = false;
        }

        WebSheet.Visibility = Visibility.Visible;
        PlaySheetAnimation(show: true);

        try
        {
            if (!_sheetReady)
            {
                var env = await _runtime.GetEnvironmentAsync();
                if (epoch != _sheetEpoch)
                {
                    WebSheetRing.IsActive = false;
                    return;
                }
                await SheetWeb.EnsureCoreWebView2Async(env);
                if (epoch != _sheetEpoch)
                {
                    WebSheetRing.IsActive = false;
                    return;
                }

                var core = SheetWeb.CoreWebView2;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = true;
                core.NavigationStarting += (_, _) => WebSheetRing.IsActive = true;
                core.NavigationCompleted += (_, _) => WebSheetRing.IsActive = false;
                core.DocumentTitleChanged += (_, _) =>
                {
                    var t = core.DocumentTitle;
                    if (!string.IsNullOrWhiteSpace(t)) WebSheetTitle.Text = t;
                };
                core.NewWindowRequested += SheetNewWindowRequested;
                _sheetReady = true;
            }

            SheetWeb.CoreWebView2.Navigate(href);
        }
        catch (Exception ex)
        {
            if (epoch != _sheetEpoch) return;
            WebSheetRing.IsActive = false;
            WebSheetTitle.Text = "网页无法打开：" + ex.Message;
        }
    }

    private void SheetNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (e.Uri.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                sender.Navigate(e.Uri);
            else
                OpenExternal(e.Uri);
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Web.cs:219", __ex); }
    }

    private void PlaySheetAnimation(bool show)
    {
        try { _sheetStory?.Stop(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Web.cs:224", __ex); }
        var animEpoch = ++_sheetAnimEpoch;
        var ease = new CubicEase { EasingMode = show ? EasingMode.EaseOut : EasingMode.EaseIn };

        var fade = new DoubleAnimation
        {
            From = show ? 0 : 1,
            To = show ? 1 : 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(show ? 220 : 160)),
            EasingFunction = ease,
        };
        Storyboard.SetTarget(fade, WebSheetCard);
        Storyboard.SetTargetProperty(fade, "Opacity");

        
        var slide = new DoubleAnimation
        {
            From = show ? 150 : 0,
            To = show ? 0 : 150,
            Duration = new Duration(TimeSpan.FromMilliseconds(show ? 320 : 190)),
            EasingFunction = ease,
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(slide, WebSheetShift);
        Storyboard.SetTargetProperty(slide, "Y");

        var story = new Storyboard();
        story.Children.Add(fade);
        story.Children.Add(slide);
        if (!show)
        {
            story.Completed += (_, _) =>
            {
                if (animEpoch != _sheetAnimEpoch) return;
                WebSheet.Visibility = Visibility.Collapsed;
                SuspendWebSheet();
            };
        }

        _sheetStory = story;
        story.Begin();
    }

    private async void SuspendWebSheet()
    {
        if (_sheetSuspended || !_sheetReady || SheetWeb?.CoreWebView2 is null) return;

        var epoch = _sheetEpoch;
        try
        {
            var suspended = await WebViewMemory.SuspendAsync(SheetWeb, "网页浮层");
            if (epoch != _sheetEpoch)
            {
                // 挂起期间浮层又被打开了：撤销这次挂起，别把新打开的页面冻住。
                if (suspended) WebViewMemory.Resume(SheetWeb, "网页浮层");
                return;
            }
            _sheetSuspended = suspended;
        }
        catch
        {
            if (epoch == _sheetEpoch) _sheetSuspended = false;
        }
    }

    private void CloseWebSheet()
    {
        _sheetEpoch++;
        PlaySheetAnimation(show: false);
    }

    private void WebSheetClose_Click(object sender, RoutedEventArgs e) => CloseWebSheet();

    private void WebSheetScrim_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e) => CloseWebSheet();

    private void WebSheetExternal_Click(object sender, RoutedEventArgs e)
    {
        var url = _sheetUrl;
        try { url = SheetWeb?.CoreWebView2?.Source ?? url; } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Web.cs:302", __ex); }
        OpenExternal(url);
    }

    public async void DownloadFile(string? url, string? suggestedName = null, string? directory = null,
        string? expectedHash = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(url)) return;

            var task = DownloadManager.Current.Start(url, suggestedName, suggestedName, directory, expectedHash);
            _downloadDialogTaskId = task.Id;   

            var root = (Content as FrameworkElement)?.XamlRoot;
            if (root is null)
            {
                _downloadDialogTaskId = null;   
                return;
            }

        
            if (_downloadDialog is { } previous)
            {
                try { previous.Hide(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Web.cs:326", __ex); }
                await Task.Yield();
            }

            var bar = new ProgressBar { Minimum = 0, Maximum = 100, IsIndeterminate = true };
            var status = new TextBlock { Text = "正在连接", FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
            var hint = new TextBlock
            {
                Text = $"保存到：{directory ?? DownloadService.SaveDir}\n单击「后台继续」后，下载任务转入后台运行。",
                FontSize = 11.5,
                Opacity = 0.6,
                TextWrapping = TextWrapping.Wrap,
            };
            var panel = new StackPanel { Spacing = 10, MinWidth = 340 };
            panel.Children.Add(bar);
            panel.Children.Add(status);
            panel.Children.Add(hint);

            var dialog = new ContentDialog
            {
                XamlRoot = root,
            
            
            
                RequestedTheme = RootGrid.ActualTheme,
                Title = "下载 " + task.Title,
                Content = panel,
                PrimaryButtonText = "后台继续",     
                CloseButtonText = "取消下载",
                DefaultButton = ContentDialogButton.Primary,
            };
            dialog.CloseButtonClick += (_, _) => DownloadManager.Current.Cancel(task.Id);

            void Sync()
            {
                bar.IsIndeterminate = task.BarIndeterminate;
                bar.Value = task.BarValue;
                status.Text = task.StatusText;
            }

            void OnTaskChanged(object? _, PropertyChangedEventArgs __)
            {
                Sync();
            
                if (task.IsFinished)
                {
                    try { dialog.Hide(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Web.cs:372", __ex); }
                }
            }

            task.PropertyChanged += OnTaskChanged;
            Sync();

            if (task.IsRunning)
            {
                _downloadDialog = dialog;
                try { await dialog.ShowAsync(); }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Web.cs:383", __ex); }
                finally
                {
                    task.PropertyChanged -= OnTaskChanged;
                    if (ReferenceEquals(_downloadDialog, dialog)) _downloadDialog = null;
                }
            }
            else
            {
            
                task.PropertyChanged -= OnTaskChanged;
            }

        
            _downloadDialogTaskId = null;

        
            if (task.IsRunning) return;
            if (task.State == DownloadState.Canceled) return;    

            if (task.State == DownloadState.Failed)
            {
                await new ContentDialog
                {
                            RequestedTheme = (App.MainWindow?.Content as Microsoft.UI.Xaml.FrameworkElement)?.ActualTheme ?? Microsoft.UI.Xaml.ElementTheme.Default,
                    XamlRoot = root,
                    Title = "下载失败",
                    Content = new TextBlock
                    {
                        Text = $"{task.Title}\n\n{task.Error}\n\n可在左侧「任务进行」页单击「重试」。",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    CloseButtonText = "确定",
                }.ShowAsync();
                return;
            }

        
        
            var action = task.Action;

            var body = new StackPanel { Spacing = 10 };
            body.Children.Add(new TextBlock
            {
                Text = $"{task.FileName}\n{DownloadProgress.Size(task.Bytes)}",
                TextWrapping = TextWrapping.Wrap,
            });
            body.Children.Add(new TextBlock
            {
                Text = task.Path ?? "",
                FontSize = 11.5,
                Opacity = 0.6,
                TextWrapping = TextWrapping.Wrap,
            });

            if (action == PackageAction.Install)
                body.Children.Add(new TextBlock
                {
                    Text = "该文件为安装包，可在此直接开始安装。",
                    FontSize = 12,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap,
                });
            else if (action == PackageAction.Extract)
                body.Children.Add(new TextBlock
                {
                    Text = "该文件为压缩包，将解压到与该文件同级的同名文件夹。",
                    FontSize = 12,
                    Opacity = 0.7,
                    TextWrapping = TextWrapping.Wrap,
                });

        
        
            var autoDeleteBox = new CheckBox
            {
                Content = "安装或解压完成后自动删除该文件",
                IsChecked = App.Settings.Current.AutoDeletePackage,
            };
            body.Children.Add(autoDeleteBox);

        
            CheckBox? autoOpenBox = null;
            if (action == PackageAction.Extract)
            {
                autoOpenBox = new CheckBox
                {
                    Content = "解压完成后自动打开所在文件夹",
                    IsChecked = App.Settings.Current.AutoOpenExtractFolder,
                };
                body.Children.Add(autoOpenBox);
            }

            var done = new ContentDialog
            {
                    RequestedTheme = (App.MainWindow?.Content as Microsoft.UI.Xaml.FrameworkElement)?.ActualTheme ?? Microsoft.UI.Xaml.ElementTheme.Default,
                XamlRoot = root,
                Title = "下载完成",
                Content = body,
                PrimaryButtonText = action switch
                {
                    PackageAction.Install => "安装",
                    PackageAction.Extract => "解压",
                    _ => "立即打开",
                },
                SecondaryButtonText = "打开所在文件夹",
                CloseButtonText = "完成",
                DefaultButton = ContentDialogButton.Primary,
            };

            var choice = await done.ShowAsync();

        
            var autoDelete = autoDeleteBox.IsChecked == true;
            var autoOpen = autoOpenBox?.IsChecked == true;
            var settingsChanged = false;

            if (App.Settings.Current.AutoDeletePackage != autoDelete)
            {
                App.Settings.Current.AutoDeletePackage = autoDelete;
                settingsChanged = true;
            }
            if (autoOpenBox is not null && App.Settings.Current.AutoOpenExtractFolder != autoOpen)
            {
                App.Settings.Current.AutoOpenExtractFolder = autoOpen;
                settingsChanged = true;
            }
            if (settingsChanged) App.Settings.Save();

            switch (choice)
            {
                case ContentDialogResult.Primary when action == PackageAction.None:
                    OpenFile(task.Path);
                    break;

                case ContentDialogResult.Primary:
                
                    _ = PackageRunner.RunAsync(task);
                
                
                    if (action == PackageAction.Extract) Services.Updating.UpdateFlow.GoToDownloads();
                    break;

                case ContentDialogResult.Secondary:
                    RevealFile(task.Path);
                    break;
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Fail("download", ex, "下载对话框");
            _downloadDialogTaskId = null;
        }
    }

    private async Task ShowRuntimeMissingDialogAsync(string? fallbackUrl = null)
    {
        var root = (Content as FrameworkElement)?.XamlRoot;
        var target = string.IsNullOrWhiteSpace(fallbackUrl) ? ShellConfig.SiteUrl : fallbackUrl!;

        if (root is null)
        {
            OpenExternal(target);
            return;
        }

        var dialog = new ContentDialog
        {
                RequestedTheme = (App.MainWindow?.Content as Microsoft.UI.Xaml.FrameworkElement)?.ActualTheme ?? Microsoft.UI.Xaml.ElementTheme.Default,
            XamlRoot = root,
            Title = "缺少 WebView2 运行时",
            Content = new TextBlock
            {
                Text = "本页面需要系统安装 WebView2 运行时（Microsoft Edge 内核组件，免费）。\n\n" +
                       "可立即安装，也可使用浏览器打开，内容一致。",
                TextWrapping = TextWrapping.Wrap,
            },
            PrimaryButtonText = "安装 WebView2",
            SecondaryButtonText = "浏览器打开",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };

        switch (await dialog.ShowAsync())
        {
            case ContentDialogResult.Primary:
                OpenExternal(ShellConfig.WebView2DownloadUrl);
                break;
            case ContentDialogResult.Secondary:
                OpenExternal(target);
                break;
        }
    }
}
