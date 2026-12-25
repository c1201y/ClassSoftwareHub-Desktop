namespace ClassSoftwareHub.Desktop.Services.Overlay;

/// <summary>
/// 灵动岛 / 悬浮按钮的启停入口（v1.3 开发清单 17、20）。
/// 两者都跟着「Mercury 前瞻功能」里各自的开关走：开关动了、程序启动时各调一次 <see cref="SyncAll"/>。
/// </summary>
public static class OverlayEntries
{
    public static void SyncAll()
    {
        Views.IslandWindow.ApplySetting();
        Views.FloatingButtonWindow.ApplySetting();
    }

    /// <summary>退出时把两个浮层窗口一并关掉（别留浮窗吊住进程）。</summary>
    public static void CloseAllForExit()
    {
        Views.IslandWindow.CloseForExit();
        Views.FloatingButtonWindow.CloseForExit();
    }
}