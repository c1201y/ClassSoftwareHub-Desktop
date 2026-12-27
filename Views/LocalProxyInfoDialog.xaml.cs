using System;
using System.IO;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.LocalProxy;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace ClassSoftwareHub.Desktop.Views;

/// <summary>「技术说明」弹窗（2026-12-26 加）：页面标题旁 ⓘ 打开，只读展示技术细节，底部只有「关闭」。</summary>
public sealed partial class LocalProxyInfoDialog : ContentDialog
{
    public LocalProxyInfoDialog()
    {
        InitializeComponent();
        CloseButtonStyle = (Style)Resources["DialogButtonStyle"];

        Loaded += (_, _) =>
        {
            // ⚠️ XamlRoot.Size 是物理像素，除以 RasterizationScale 才是 DIP。
            var scale = XamlRoot?.RasterizationScale ?? 1.0;
            var available = (XamlRoot?.Size.Height ?? 700) / (scale > 0 ? scale : 1.0);
            InfoScroll.MaxHeight = Math.Clamp(available - 230, 220, 520);
        };

        Build();
    }

    private void Build()
    {
        var running = LocalProxyService.IsRunning;
        var mode = LocalProxyModes.Normalize(LocalProxyService.Mode);
        var global = mode == LocalProxyModes.Global;
        var helperRunning = ProxyHelperClient.IsRunning;

        Add("当前模式", LocalProxyModes.DisplayName(mode));
        Add("监听地址", global
            ? (helperRunning ? "本机 80 / 443（全局加速辅助进程反向代理）" : "全局加速未运行")
            : (running ? $"127.0.0.1:{LocalProxyService.Port}（仅本机回环，随机端口，重启后变化）" : "未运行"));
        Add("接管方式", global
            ? "改写 hosts 把 GitHub 域名指向 127.0.0.1，再由本机 80/443 反向代理转上游；不使用系统 PAC。"
            : "未接管系统网络；仅本应用发起的 GitHub 请求走本地反代。");
        Add("加速范围", string.Join("、", LocalProxyPolicy.AllowedHosts));
        Add("通道选择", "自动挑选较快的加速通道；不可用时依次尝试其他通道，全部失败则直接连接 GitHub。");
        Add("转发范围", "GitHub 页面、静态资源、接口与文件下载；其他网站一律不接管。");
        Add("权限与证书", global
            ? "全局加速由单独提权的辅助进程（仅此进程需管理员）运行；本地根证书保存在 %LOCALAPPDATA%\\ClassSoftwareHub\\ProxyHelper\\root.pfx，并按主机签发临时叶证书。"
            : "软件加速不需要管理员权限，也不安装本地根证书。");
        Add("生效范围", "加速仅本次运行有效，程序退出后自动关闭；下次启动需重新开启。");
        Add("本地数据", $"指标快照：{Path.Combine(AppPaths.DataDir, "local-proxy-metrics.json")}\n加速日志：应用日志中模块 local-proxy（界面只保留最近 240 条，不记录完整地址与令牌）");
    }

    private void Add(string label, string value)
    {
        var stack = new StackPanel { Spacing = 2 };
        stack.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12,
            Foreground = ThemeBrush.Get(this, "TextFillColorSecondaryBrush"),
        });
        stack.Children.Add(new TextBlock
        {
            Text = value,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Foreground = ThemeBrush.Get(this, "TextFillColorPrimaryBrush"),
        });
        InfoPanel.Children.Add(stack);
    }
}
