using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>软件内容弹窗。读取、同步与打开目录都在弹窗内完成，底部只有「关闭」。</summary>
public sealed partial class ContentInfoDialog : ContentDialog
{
    private bool _syncing;
    private string _syncMessage = "";

    public ContentInfoDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogCloseButtonStyle"];

        Loaded += (_, _) =>
        {
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            InfoScroll.MaxHeight = System.Math.Clamp(available - 260, 180, 460);
        };

        Refresh();
    }

    private void Refresh()
    {
        var c = App.Content;
        SummaryText.Text = c.HasData
            ? $"{c.Apps.Count} 个软件 · {c.Categories.Count} 个分类" +
              (c.ContentVersion.Length > 0 ? $" · 内容版本 {c.ContentVersion}" : "")
            : (c.IsSyncing ? "正在获取软件清单…" : "还没有获取到内容 —— 需要联网。");

        SourceText.Text = "内容来源：" + c.SourceLabel + "\n" + c.Source;

        var issues = c.Issues.Count > 0
            ? $"有 {c.Issues.Count} 条解析提示：" + string.Join("；", c.Issues.Take(3).Select(i => i.File + " — " + i.Message))
            : "";
        IssuesText.Text = _syncMessage.Length > 0 ? _syncMessage : issues;
        IssuesText.Visibility = IssuesText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        _syncMessage = "";
        App.Content.Load();
        Refresh();
    }

    private async void Sync_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true;
        _syncMessage = "";
        SyncButton.IsEnabled = false;
        ReloadButton.IsEnabled = false;
        SyncRing.Visibility = Visibility.Visible;
        SyncRing.IsActive = true;
        SourceText.Text = "正在从网络获取…";

        try
        {
            var result = await Services.ContentUpdater.SyncAsync(
                new Progress<string>(text => SourceText.Text = text));

            if (result.Updated) App.Content.Load();
            _syncMessage = result.Message;
            Refresh();
        }
        catch (Exception ex)
        {
            _syncMessage = "同步失败：" + ex.Message;
            Refresh();
        }
        finally
        {
            _syncing = false;
            SyncButton.IsEnabled = true;
            ReloadButton.IsEnabled = true;
            SyncRing.IsActive = false;
            SyncRing.Visibility = Visibility.Collapsed;
        }
    }

    private void OpenDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = App.Content.Source;
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) dir = AppPaths.DataDir;
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("content", "打开内容目录失败：" + ex.Message);
        }
    }
}
