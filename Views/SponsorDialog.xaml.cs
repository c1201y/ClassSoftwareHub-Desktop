using System;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>
/// 「赞助作者」弹窗（2026-12-22）：展示内嵌的赞赏码图片，底部只有「关闭」。
/// 原外链（爱发电）入口改为弹这个窗；首页常用链接、设置页快捷入口、关于页链接三处共用。
/// </summary>
public sealed partial class SponsorDialog : ContentDialog
{
    /// <summary>同一时刻只允许一个 ContentDialog（两个同时 ShowAsync 会直接抛异常）。</summary>
    private static bool _open;

    public SponsorDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];
        LoadPoster();
    }

    private void LoadPoster()
    {
        try
        {
            var path = EmbeddedAssets.ExtractToCache("SponsorCode.png", "sponsor-code.png");
            if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                SponsorImage.Source = new BitmapImage(new Uri(path));
        }
        catch (Exception ex)
        {
            AppLog.Swallow("about", "Views/SponsorDialog.xaml.cs:LoadPoster", ex);
        }
    }

    /// <summary>从页面弹出（主题跟随页面）；重复点击时忽略后一次。</summary>
    public static async Task ShowForAsync(FrameworkElement host)
    {
        if (host.XamlRoot is null || _open) return;

        _open = true;
        try
        {
            var dialog = new SponsorDialog
            {
                XamlRoot = host.XamlRoot,
                RequestedTheme = host.ActualTheme,
            };
            await dialog.ShowAsync();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("about", "Views/SponsorDialog.xaml.cs:ShowForAsync", ex);
        }
        finally
        {
            _open = false;
        }
    }
}
