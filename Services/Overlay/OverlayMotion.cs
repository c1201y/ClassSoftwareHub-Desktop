namespace ClassSoftwareHub.Desktop.Services.Overlay;

/// <summary>
/// 浮层动画时序的统一取值（2026-12-19，v1.3 开发清单 02）。
/// 数值取侧栏现状，后续灵动岛、悬浮按钮沿用同一套时长，避免各入口各写一份。
/// </summary>
public static class OverlayMotion
{
    /// <summary>展开时沿边滑入的窗口位移时长（毫秒）。</summary>
    public const double ExpandSlideMs = 220;

    /// <summary>收起时向边外滑出的窗口位移时长（毫秒）。</summary>
    public const double CollapseSlideMs = 240;

    /// <summary>面板透明度过渡与收起淡入的时长（毫秒）。</summary>
    public const double PanelFadeMs = 190;

    /// <summary>面板内容滑入关键帧的时长（毫秒）。</summary>
    public const double ContentSlideInMs = 190;

    /// <summary>窗口补帧看门狗的宽限时间（毫秒）：动画时长之外再多等这么久才兜底落位。</summary>
    public const double SlideWatchdogGraceMs = 400;
}
