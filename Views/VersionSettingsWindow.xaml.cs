using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Pages;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Updating;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 版本与更新窗（2026-12-24）—— 更新日志左下角「设置」打开的独立小窗。
///
/// <para>
/// 上部是首页同款版本海报（满幅、不带渐变），下方居中主题色版本号；
/// 再下是 SettingsCard 三行：版本范围 / 查看版本更改 / 检查更新。
/// 固定 620 宽、不可缩放：SettingsCard 在 476 以下会把控件折到标签下一行。
/// </para>
/// <para>
/// ⚠️ 单例：重复点「设置」只把已开的窗调到前面。
/// ⚠️ 关掉 = 真销毁（与更新日志窗同一口径），退出时由 MainWindow 调 CloseForExit。
/// </para>
/// </summary>
public sealed partial class VersionSettingsWindow : Window
{
    private const int DefaultWidthDip = 620;
    private const int DefaultHeightDip = 640;

    private static VersionSettingsWindow? _instance;

    private readonly UpdateService _updater = UpdateService.CreateDefault();

    private AppWindow? _appWindow;
    private Action<bool>? _onRangeChanged;
    private IReadOnlyList<ReleaseRow> _releases = Array.Empty<ReleaseRow>();
    private bool _stableOnly;
    private bool _syncing;
    private bool _checkingUpdate;

    private VersionSettingsWindow()
    {
        InitializeComponent();
        Configure();
        LoadPoster();
        CurrentVersionText.Text = $"{ShellConfig.VersionPrefix}{ShellConfig.DisplayVersion}";
    }

    // ── 对外 ─────────────────────────────────────────────────────────────

    /// <summary>摊开这扇窗；已经开着就更新数据并把它调到前面。</summary>
    public static void Show(IReadOnlyList<ReleaseRow> releases, bool stableOnly, Action<bool> onRangeChanged)
    {
        try
        {
            _instance ??= new VersionSettingsWindow();
            _instance.Apply(releases, stableOnly, onRangeChanged);
            _instance.BringUp();
        }
        catch (Exception ex)
        {
            AppLog.Warning("changelog", "打开版本与更新窗口失败：" + ex.Message);
        }
    }

    /// <summary>退出应用时真正销毁（见 MainWindow 的退出链路）。</summary>
    public static void CloseForExit()
    {
        var w = _instance;
        _instance = null;
        try { w?.Close(); } catch (Exception ex) { AppLog.Swallow("VersionSettingsWindow", "Views/VersionSettingsWindow.xaml.cs:CloseForExit", ex); }
    }

    // ── 数据与交互 ───────────────────────────────────────────────────────

    private void Apply(IReadOnlyList<ReleaseRow> releases, bool stableOnly, Action<bool> onRangeChanged)
    {
        _releases = releases;
        _onRangeChanged = onRangeChanged;
        _stableOnly = stableOnly;

        _syncing = true;
        try { RangeCombo.SelectedIndex = stableOnly ? 1 : 0; }
        finally { _syncing = false; }
    }

    /// <summary>海报就是首页那张版本图（dv1.2.png），从内嵌资源释放到缓存后显示。</summary>
    private void LoadPoster()
    {
        try
        {
            var path = EmbeddedAssets.ExtractToCache("dv1.2.png", "banner.png");
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                Poster.Source = new BitmapImage(new Uri(path)) { DecodePixelHeight = 480 };
        }
        catch (Exception ex)
        {
            AppLog.Warn("changelog", "加载版本海报失败：" + ex.Message);
        }
    }

    private void Range_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;

        var stableOnly = RangeCombo.SelectedIndex == 1;
        if (stableOnly == _stableOnly) return;

        _stableOnly = stableOnly;
        _onRangeChanged?.Invoke(stableOnly);
    }

    /// <summary>「查看版本更改」：打开当前版本在 GitHub 的发布页；仓库里查不到就打开 Releases 列表。</summary>
    private void OpenReleaseNotes_Click(object sender, RoutedEventArgs e)
    {
        var version = $"{ShellConfig.VersionPrefix}{ShellConfig.DisplayVersion}";
        var row = _releases.FirstOrDefault(r => string.Equals(r.Tag, version, StringComparison.OrdinalIgnoreCase));
        App.MainWindow?.OpenExternal(row?.WebUrl
            ?? $"https://github.com/{ShellConfig.UpdateRepoOwner}/{ShellConfig.UpdateRepoName}/releases");
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_checkingUpdate) return;
        _checkingUpdate = true;
        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content = "正在检查…";

        try
        {
            var channel = UpdateChannels.Parse(App.Settings.Current.UpdateChannel);
            var result = await _updater.CheckAsync(channel, ShellConfig.ShellVersion);

            App.Settings.Current.LastUpdateCheck = DateTimeOffset.Now.ToUnixTimeSeconds();
            App.Settings.Save();

            if (result is { HasUpdate: true, Release: { } release })
            {
                await PromptUpdateAsync(release);
                return;
            }

            var message = string.IsNullOrWhiteSpace(result.Message) ? "当前已是最新版本。" : result.Message;
            await ShowResultAsync("检查更新", message);
        }
        catch (Exception ex)
        {
            await ShowResultAsync("检查失败", ex.Message);
        }
        finally
        {
            _checkingUpdate = false;
            CheckUpdateButton.Content = "检查更新";
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async Task ShowResultAsync(string title, string message)
    {
        if ((Content as FrameworkElement)?.XamlRoot is not { } root) return;

        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                RequestedTheme = Root.ActualTheme,
                Title = title,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = "关闭",
                DefaultButton = ContentDialogButton.Close,
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn("changelog", "显示检查结果失败：" + ex.Message);
        }
    }

    /// <summary>沿用设置页的更新流程：先问「立即更新 / 后台下载 / 稍后」，再按选择继续。</summary>
    private async Task PromptUpdateAsync(UpdateRelease release)
    {
        if ((Content as FrameworkElement)?.XamlRoot is not { } root) return;

        try
        {
            var choice = await UpdateFlow.AskAsync(root, release);
            if (choice == UpdateFlow.UpdateChoice.Later) return;

            if (choice == UpdateFlow.UpdateChoice.Background)
            {
                UpdateFlow.StartBackgroundDownload(_updater, release);
                return;
            }

            await UpdateFlow.RunAsync(root, _updater, release);
        }
        catch (Exception ex)
        {
            AppLog.Warn("changelog", "启动更新失败：" + ex.Message);
        }
    }

    // ── 窗口本身 ─────────────────────────────────────────────────────────

    private void Configure()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);

            // ⚠️ 认更新日志窗当 owner：两个都置顶时，光靠 SetWindowPos 抢层级，
            //    点击后焦点一回落就会被置顶的日志窗压回去；有 owner 关系则永远压在它上面。
            try
            {
                var owner = ChangelogWindow.Handle;
                if (owner != IntPtr.Zero) SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, owner);
            }
            catch (Exception ex)
            {
                AppLog.Warn("changelog", "设置版本与更新窗归属失败：" + ex.Message);
            }

            _appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
            _appWindow.Title = "版本与更新";

            if (_appWindow.Presenter is OverlappedPresenter p)
            {
                // 固定尺寸：宽度必须够 SettingsCard 把控件留在标签右边（≥476）。
                p.IsResizable = false;
                p.IsMaximizable = false;
                p.IsMinimizable = false;
            }

            ModernWindow.ApplyTitleBar(this, TitleBarHost, Root);
            BackdropHost.Apply(this, Root, App.Settings.Current.Backdrop);
            ThemeHost.Apply(Root);

            ApplySize();
            CenterOnScreen();

            Closed += (_, _) => { _instance = null; };
        }
        catch (Exception ex)
        {
            AppLog.Warning("changelog", "版本与更新窗口初始化失败：" + ex.Message);
        }
    }

    /// <summary>按逻辑像素（dip）定客户区大小，并夹进当前屏幕。</summary>
    private void ApplySize()
    {
        if (_appWindow is null) return;
        try
        {
            var scale = Scale();
            var work = DisplayArea.Primary.WorkArea;

            var maxW = work.Width / scale - 40;
            var maxH = work.Height / scale - 60;

            var w = Math.Min(DefaultWidthDip, Math.Max(480, maxW));
            var h = Math.Min(DefaultHeightDip, Math.Max(480, maxH));

            _appWindow.ResizeClient(new SizeInt32(
                (int)Math.Round(w * scale), (int)Math.Round(h * scale)));
        }
        catch (Exception ex)
        {
            AppLog.Warn("changelog", "版本与更新窗尺寸设置失败：" + ex.Message);
        }
    }

    private void CenterOnScreen()
    {
        if (_appWindow is null) return;
        try
        {
            var work = DisplayArea.Primary.WorkArea;
            var size = _appWindow.Size;
            _appWindow.Move(new PointInt32(
                work.X + Math.Max(0, (work.Width - size.Width) / 2),
                work.Y + Math.Max(0, (work.Height - size.Height) / 2)));
        }
        catch (Exception ex)
        {
            AppLog.Warn("changelog", "版本与更新窗定位失败：" + ex.Message);
        }
    }

    private double Scale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch { return 1.0; }
    }

    private void BringUp()
    {
        try
        {
            Activate();
            var hwnd = WindowNative.GetWindowHandle(this);
            ShowWindow(hwnd, SW_SHOW);

            // 更新日志窗也是置顶的：同为 topmost 时只调 Activate 可能被压在下面，
            // 这里显式把本窗重新放进 topmost 带的最上层。
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
            SetForegroundWindow(hwnd);
        }
        catch (Exception ex)
        {
            AppLog.Exception("changelog", ex, "唤醒版本与更新窗");
        }
    }

    private const int SW_SHOW = 5;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const int GWLP_HWNDPARENT = -8;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
