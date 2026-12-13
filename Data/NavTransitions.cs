using System;
using System.Collections.Generic;
using System.Linq;
using ClassSoftwareHub.Desktop.Pages;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace ClassSoftwareHub.Desktop.Data;

/// <summary>
/// 页面层级与过渡（表2-3，2026-12-13）。
///
/// <para>
/// 口径（2026-12-13 收敛）：**跨层进出都用 DrillIn（钻入 / 钻出），同级进出都淡入**。
/// 进入和返回必须成对，否则会出现「进去是放大、出来是横向滑走」这种不搭的观感。
/// </para>
/// <para>
/// ⛔ 不用 Slide 的 FromLeft/FromRight 判左右：方向一旦判错就变成
/// 「进去和退出朝同一边滑」，比不做方向更迷惑（Nick 实测反馈）。
/// DrillIn 由框架按导航方向自己反向播，进去和退出天然相反。
/// </para>
/// <para>
/// ⛔ 不做「来源页 → 目标页」的逐对配置：37 个页面两两组合配不完，
/// 而且同一个目标页（比如软件详情）无论从哪进都该是同一个方向，用户才记得住。
/// </para>
/// <para>
/// 未登记的页面一律算一级 —— 导航栏里平铺的那些（首页、软件下载、各工具、设置…）都是同级。
/// </para>
/// <para>
/// ⛔⛔ 页面内部**不要自己调 <c>Frame.Navigate</c> 而不传过渡**。2026-12-13 就是漏了这条：
/// 软件详情由 <c>SoftwarePage</c> 直接 Navigate，走全局默认的淡入，结果「点进软件详情没有方向」，
/// 而其它页有，看起来像随机行为。
/// </para>
/// </summary>
public static class NavTransitions
{
    private static readonly Dictionary<Type, int> Levels = new()
    {
        // ── 二级：从一级页面里点进去 ──
        [typeof(DetailPage)] = 1,              // 软件下载 → 软件详情
        [typeof(DocArticlePage)] = 1,          // 电教指南库 → 文章
        [typeof(FeedbackPage)] = 1,            // 关于 → 反馈中心
        [typeof(HubAiSettingsPage)] = 1,       // Hub AI → 设置
        [typeof(SidebarLibraryPage)] = 1,      // 侧边布局 → 程序库
        [typeof(SidebarAppsPage)] = 1,         // 侧边布局 → 快捷应用
        [typeof(SidebarLookPage)] = 1,         // 侧边布局 → 外观
        [typeof(SidebarToolsPage)] = 1,        // 侧边布局 → 工具

        // ── 三级：从二级页面再往里 ──
        [typeof(FeedbackFormPage)] = 2,        // 反馈中心 → 提交反馈
    };

    /// <summary>页面层级，0 = 一级。传 <c>null</c>（还没导航过）也返回 0。</summary>
    public static int LevelOf(Type? pageType)
        => pageType is not null && Levels.TryGetValue(pageType, out var level) ? level : 0;

    /// <summary>往前导航的过渡：传给 <c>Frame.Navigate(type, param, transition)</c>。</summary>
    public static NavigationTransitionInfo Enter(Frame? frame, Type target)
    {
        var from = LevelOf(frame?.Content?.GetType());
        var to = LevelOf(target);

        return to > from
            ? new DrillInNavigationTransitionInfo()          // 进入下一层：钻入
            : new EntranceNavigationTransitionInfo();         // 同级（或极少见的往回跳）：淡入
    }

    /// <summary>
    /// 返回的过渡：传给 <c>Frame.GoBack(transition)</c>。
    ///
    /// <para>
    /// 与 <see cref="Enter"/> 成对：**跨层进出都用 DrillIn，同级进出都淡入**。
    /// ⛔ 不要一边 DrillIn 一边 Slide —— 进去是放大、出来是横向滑走，两件事凑不到一起，
    /// 观感上像「返回不是原路退回」（2026-12-13 Nick 指出）。
    /// </para>
    /// </summary>
    public static NavigationTransitionInfo Back(Frame? frame)
    {
        var now = LevelOf(frame?.Content?.GetType());
        var back = LevelOf(frame?.BackStack.LastOrDefault()?.SourcePageType);

        return back == now
            ? new EntranceNavigationTransitionInfo()      // 同级返回：淡入
            : new DrillInNavigationTransitionInfo();      // 跨层返回：钻出（框架按导航方向反向播）
    }
}
