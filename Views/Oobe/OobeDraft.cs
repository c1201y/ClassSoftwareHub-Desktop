using System;
using ClassSoftwareHub.Desktop.Services;

namespace ClassSoftwareHub.Desktop.Views.Oobe;

/// <summary>
/// 向导编辑中的设置副本。
///
/// <para>
/// 照 ClassIsland 的做法：每一步只改这份草稿，窗口收尾时（完成 / 关窗）一次写进设置。
/// 这样向导期间用户已经动过的选项不会被中途写盘，关窗也不会白配一场。
/// </para>
///
/// <para>
/// ⛔ 没有「跳过」这条路径了（2026-10-31 Nick 定：初次配置必选）——
///    别再加一个"全部不写"的分支，那正是用户选了浅色却被丢掉的原因之一。
/// </para>
///
/// <para>
/// 2026-12-29：精简侧边栏步骤后，不再出现在向导里的项（贴边、大小样式、排列、高度、
/// 置顶 / 长名 / 常驻）不再放进草稿，避免收尾时覆盖用户已有设置；新装用户的默认值改在
/// <see cref="SettingsStore"/> 的属性初始值里。
/// </para>
/// </summary>
public sealed class OobeDraft
{
    public string Theme { get; set; } = "system";

    /// <summary>窗口背景材质：mica | acrylic | frosted | solid。</summary>
    public string Backdrop { get; set; } = "mica";

    /// <summary>外部组件（侧边栏 / 常用工具浮窗）单独设置外观。</summary>
    public bool SplitTheme { get; set; }

    /// <summary>外部组件的外观：system | light | dark（仅 <see cref="SplitTheme"/> 打开时有效）。</summary>
    public string ExternalTheme { get; set; } = "system";

    /// <summary>启动时显示启动画面。</summary>
    public bool LaunchSplashEnabled { get; set; } = true;

    public bool SidebarEnabled { get; set; } = true;

    /// <summary>侧边栏放置模式：dock（贴靠）| free（自由）。</summary>
    public string SidebarMode { get; set; } = "dock";

    /// <summary>收起条离屏幕边缘的 dip（0~24）。</summary>
    public int SidebarCollapsedGap { get; set; } = 6;

    /// <summary>侧边栏显示的模块；排序由用户在应用内调整。</summary>
    public string[] SidebarModuleIds { get; set; } = { "pick-number", "timer", "stopwatch", "clock" };

    /// <summary>截图后自动保存一份原图。</summary>
    public bool ShotAutoSave { get; set; } = true;

    /// <summary>截图保存目录；空 = 桌面。</summary>
    public string ShotSaveDir { get; set; } = "";

    public bool AutoStart { get; set; }
    public bool MinimizeOnStart { get; set; }
    public bool CloseToTray { get; set; } = true;

    public string GithubRoute { get; set; } = GithubRoutes.SelfHosted;
    public bool AutoCheckUpdate { get; set; } = true;
    public int CacheKeepCount { get; set; } = 3;

    public bool HubAiEnabled { get; set; } = true;
    public string UserDisplayName { get; set; } = "";

    /// <summary>插入 U 盘时显示浮窗。</summary>
    public bool UsbFlyoutEnabled { get; set; } = true;

    /// <summary>U 盘浮窗中列出最近文档。</summary>
    public bool UsbRecentFilesEnabled { get; set; } = true;

    /// <summary>U 盘贴边气泡大小：small | medium | large。</summary>
    public string UsbBubbleSize { get; set; } = "small";

    /// <summary>插入 U 盘时弹出端口防撞提醒。</summary>
    public bool UsbPortReminderEnabled { get; set; } = true;

    public static OobeDraft FromSettings()
    {
        var s = App.Settings.Current;
        return new OobeDraft
        {
            Theme = s.Theme,
            Backdrop = s.Backdrop,
            SplitTheme = s.SplitTheme,
            ExternalTheme = s.ExternalTheme,
            LaunchSplashEnabled = s.LaunchSplashEnabled,
            SidebarEnabled = s.SidebarEnabled,
            SidebarMode = s.SidebarMode == "free" ? "free" : "dock",
            SidebarCollapsedGap = Math.Clamp(s.SidebarCollapsedGap, 0, 24),
            SidebarModuleIds = (string[])(s.SidebarModuleIds ?? Array.Empty<string>()).Clone(),
            ShotAutoSave = s.ShotAutoSave,
            ShotSaveDir = s.ShotSaveDir ?? "",
            AutoStart = s.AutoStart,
            MinimizeOnStart = s.MinimizeOnStart,
            CloseToTray = s.CloseToTray,
            GithubRoute = GithubRoutes.Normalize(s.GithubDownloadRoute),
            AutoCheckUpdate = s.AutoCheckUpdate,
            CacheKeepCount = s.CacheKeepCount,
            HubAiEnabled = s.HubAiEnabled,
            UserDisplayName = s.UserDisplayName,
            UsbFlyoutEnabled = s.UsbFlyoutEnabled,
            UsbRecentFilesEnabled = s.UsbRecentFilesEnabled,
            UsbBubbleSize = s.UsbBubbleSize is "medium" or "large" ? s.UsbBubbleSize : "small",
            UsbPortReminderEnabled = s.UsbPortReminderEnabled,
        };
    }
}
