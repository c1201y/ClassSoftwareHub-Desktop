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

    private ContentDialog? _downloadDialog;

    private string? _downloadDialogTaskId;

    private async Task CheckUpdateOnStartupAsync()    {
        try
        {
            // 上次「静默安装」的退出码（由 UpdateService.RunInstaller 让 cmd 写下来的）。
            // 安装失败时应用已经退出，用户下次启动仍停在旧版本、且完全不知情 —— 这里补一句。
            // ⚠️ 必须放在「自动检查更新」开关之前：用户关掉自动检查，不代表他不关心上次装失败了。
            // ⚠️ 只在拿到**非 0** 退出码时提示；读不到记录一律当没有（宁可漏报，不要误报）。
            // ⚠️ 该方法有消费语义（读完即删），整个启动流程只能调一次。
            var installOutcome = Services.Updating.UpdateService.ConsumeInstallOutcome();
            if (installOutcome is { } exitCode && exitCode != 0)
            {
                // 失败版本已由 ConsumeInstallOutcome 记进回滚标记（更新检查会跳过它）；
                // 残留的待装包路径也一并清掉，别再拿同一个包装第二次。
                if (!string.IsNullOrEmpty(_settings.Current.UpdatePendingPath)
                    || !string.IsNullOrEmpty(_settings.Current.UpdatePendingTag))
                {
                    _settings.Current.UpdatePendingPath = "";
                    _settings.Current.UpdatePendingTag = "";
                    _settings.Save();
                }

                Core.AppLog.Warn("update", $"上次静默安装未成功｜退出码={exitCode}｜当前版本=dv{ShellConfig.ShellVersion}");
                // 瘦包失败只记「该版本改用完整包」，下次检查会换完整包再试；完整包失败才跳过该版本（2027-01-01）。
                var preferFull = ClassSoftwareHub.Shared.Updating.RollbackCache.ReadPreferFullVersion();
                ShowBalloon("上次更新可能没有成功",
                    $"安装程序返回了退出码 {exitCode}，本机仍是 dv{ShellConfig.ShellVersion}。\n" +
                    (string.IsNullOrEmpty(preferFull)
                        ? "该版本已自动跳过，后续版本仍会正常提示。"
                        : "下次检查更新将改用完整安装包重试。"), null);
            }

            if (!_settings.Current.AutoCheckUpdate)
            {
                Core.AppLog.Debug("update", "跳过启动检查：设置里关掉了「自动检查更新」");
                return;
            }

            var service = Services.Updating.UpdateService.CreateDefault();
            if (!service.Source.IsConfigured)
            {
                Core.AppLog.Debug("update", "跳过启动检查：更新源未配置");
                return;
            }

            var channel = Services.Updating.UpdateChannels.Parse(_settings.Current.UpdateChannel);
            var result = await service.CheckAsync(channel, ShellConfig.ShellVersion);

            
            if (result is not { HasUpdate: true, Release: { } release })
            {
                Services.Updating.UpdateNotice.Clear();
                return;
            }

            
            
            Services.Updating.UpdateNotice.Set(release);

            // 设置里选了「发现更新后台静默下载」：不弹询问窗、不切页面，直接下。
            // 窗口在托盘里也照下 —— 这正是这个选项的用处（2026-12-05）。
            if (_settings.Current.AutoDownloadUpdate && release.Primary is not null)
            {
                Core.AppLog.Info("update", $"启动检查发现 {release.Tag}，按设置直接后台下载（不询问）");
                Services.Updating.UpdateFlow.StartBackgroundDownload(service, release, navigate: false);
                return;
            }

            
            
            if (!IsWindowVisible(WindowNative.GetWindowHandle(this)))
            {
                NotifyUpdateAvailable(release);
                return;
            }

            var root = (Content as FrameworkElement)?.XamlRoot;
            if (root is null) return;

            
            var choice = await Services.Updating.UpdateFlow.AskAsync(root, release);
            if (choice == Services.Updating.UpdateFlow.UpdateChoice.Now)
                await Services.Updating.UpdateFlow.RunAsync(root, service, release);
            else if (choice == Services.Updating.UpdateFlow.UpdateChoice.Background)
                Services.Updating.UpdateFlow.StartBackgroundDownload(service, release);
        }
        catch (Exception ex)
        {
            
            Core.AppLog.Exception("update", ex, "启动时检查更新失败（已忽略，不影响正常使用）");
        }
    }

    private void NotifyUpdateAvailable(Services.Updating.UpdateRelease release)
    {
        ShowBalloon($"发现新版本 {release.Tag}", "当前版本不是最新版，单击查看更新详情。",
            () => { ShowFromTray(); _ = CheckUpdateManualAsync(); });
    }

    private void OnDownloadFinished(DownloadTask task)
    {
        
        if (task.Id == _downloadDialogTaskId) return;

        
        
        if (task.Kind == DownloadKind.Update) return;

        
        
        
        if (task.Kind == DownloadKind.Cleanup)
        {
            if (task.State == DownloadState.Completed)
            {
                ShowBalloon("清理完成", $"{task.Title}\n已释放 {AppLog.Size(task.Bytes)}。",
                    () => { ShowFromTray(); Shell.NavigateTo("downloads"); });
            }
            else if (task.State == DownloadState.Failed)
            {
                ShowBalloon("清理未完成", $"{task.Title}：{task.Error}",
                    () => { ShowFromTray(); Shell.NavigateTo("downloads"); });
            }
            return;
        }

        if (task.State == DownloadState.Completed)
        {
            
            
            var folder = Path.GetDirectoryName(task.Path ?? "");
            if (string.IsNullOrEmpty(folder)) folder = DownloadService.SaveDir;
            ShowBalloon("下载完成", $"{task.FileName}\n已保存到：{folder}",
                () => { ShowFromTray(); Shell.NavigateTo("downloads"); });
        }
        else if (task.State == DownloadState.Failed)
        {
            ShowBalloon("下载失败", $"{task.Title} 下载未完成：{task.Error}",
                () => { ShowFromTray(); Shell.NavigateTo("downloads"); });
        }
    }

    private bool _updateToastWired;

    public void NotifyUpdateReady(string tag)
    {
        ShowUpdateReadyToast(tag);
    }

    private void ShowUpdateReadyToast(string tag)
    {
        try
        {
            var manager = Microsoft.Windows.AppNotifications.AppNotificationManager.Default;
            if (!_updateToastWired)
            {
                manager.NotificationInvoked += OnUpdateToastInvoked;
                manager.Register();
                _updateToastWired = true;
            }

            var note = new Microsoft.Windows.AppNotifications.Builder.AppNotificationBuilder()
                .AddText($"ClassSoftwareHub {tag} 下载完成")
                .AddText("安装包已通过校验，随时可以安装。")
                .AddButton(new Microsoft.Windows.AppNotifications.Builder.AppNotificationButton("现在安装")
                    .AddArgument("updateAction", "install"))
                .AddButton(new Microsoft.Windows.AppNotifications.Builder.AppNotificationButton("稍后安装")
                    .AddArgument("updateAction", "defer"))
                .BuildNotification();
            manager.Show(note);
            return;
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Updates.cs:200", __ex); }

        ShowBalloon($"ClassSoftwareHub {tag} 下载完成", "安装包已通过校验，打开应用即可安装。",
            () => { ShowFromTray(); Shell.NavigateTo("home"); });
    }

    private void OnUpdateToastInvoked(Microsoft.Windows.AppNotifications.AppNotificationManager sender,
        Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs args)
    {
        args.Arguments.TryGetValue("updateAction", out var action);
        if (action != "install") return;    

        
        DispatcherQueue?.TryEnqueue(() => _ = Services.Updating.UpdateFlow.InstallPendingNowAsync());
    }

    public void NotifyBackgroundDownloadFailed(string tag, string reason)
    {
        ShowBalloon($"ClassSoftwareHub {tag} 下载失败", $"{reason}\n可稍后在应用内重试。", null);
    }

    /// <summary>本次启动是升级后首次打开界面，且还没弹过更新日志（2026-12-13）。由 App 启动时置位。</summary>
    public bool PendingChangelog { get; set; }

    /// <summary>
    /// 真正把主界面显示给用户时调一次：升级后首次打开界面就弹出更新日志窗，并记下「已看到该版本」。
    /// 普通启动在 Activate 后调；静默 / 自动更新后的托盘启动，等用户从托盘唤回时（<see cref="ShowFromTray"/>）再调。
    /// </summary>
    public void FlushPendingChangelogNow()
    {
        if (!PendingChangelog) return;
        PendingChangelog = false;

        try
        {
            _settings.Current.LastChangelogVersion = ShellConfig.ShellVersion;
            _settings.Save();
        }
        catch { /* 记不下就下次再弹，不影响本次 */ }

        var q = DispatcherQueue;
        if (q is null)
        {
            try { ChangelogWindow.Show(); } catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("MainWindow", "MainWindow.Updates.cs:246", __ex); }
            return;
        }

        // 让主界面先把首帧画出来，再把更新日志窗叠上去（否则两个窗口同时抢前台）
        q.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            try { ChangelogWindow.Show(); }
            catch (Exception ex) { Core.AppLog.Warn("changelog", "弹出更新日志失败：" + ex.Message); }
        });
    }

    private bool _manualUpdateChecking;

    private async Task CheckUpdateManualAsync()
    {
        if (_manualUpdateChecking) return;
        _manualUpdateChecking = true;
        try { await CheckUpdateManualCoreAsync(); }
        finally { _manualUpdateChecking = false; }
    }

    private async Task CheckUpdateManualCoreAsync()
    {
        try
        {
            var service = Services.Updating.UpdateService.CreateDefault();
            if (!service.Source.IsConfigured)
            {
                Core.AppLog.Info("update", "手动「检查更新」被跳过：更新源未配置");
                return;
            }

            var channel = Services.Updating.UpdateChannels.Parse(_settings.Current.UpdateChannel);
            var result = await service.CheckAsync(channel, ShellConfig.ShellVersion);

            
            if (result is { HasUpdate: true, Release: { } found }) Services.Updating.UpdateNotice.Set(found);
            else Services.Updating.UpdateNotice.Clear();

            var root = (Content as FrameworkElement)?.XamlRoot;
            if (root is null) return;

            if (result is { HasUpdate: true, Release: { } release })
            {
                
                var choice = await Services.Updating.UpdateFlow.AskAsync(root, release);
                if (choice == Services.Updating.UpdateFlow.UpdateChoice.Now)
                    await Services.Updating.UpdateFlow.RunAsync(root, service, release);
                else if (choice == Services.Updating.UpdateFlow.UpdateChoice.Background)
                    Services.Updating.UpdateFlow.StartBackgroundDownload(service, release);
                return;
            }

            var dialog = new ContentDialog
            {
                        RequestedTheme = (App.MainWindow?.Content as Microsoft.UI.Xaml.FrameworkElement)?.ActualTheme ?? Microsoft.UI.Xaml.ElementTheme.Default,
                XamlRoot = root,
                Title = "当前已是最新版本",
                Content = $"当前：dv{ShellConfig.DisplayVersion}\n通道：{Services.Updating.UpdateChannels.ToDisplay(channel)}",
                CloseButtonText = "确定",
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            
            Core.AppLog.Fail("update", ex, "手动「检查更新」失败");
        }
    }
}
