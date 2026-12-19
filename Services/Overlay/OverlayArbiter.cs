using System;
using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Services.Overlay;

/// <summary>浮层入口类型（2026-12-19，v1.3 开发清单 02）。三入口互相独立，可分别开关。</summary>
public enum OverlayKind
{
    /// <summary>侧栏（现有 <c>ToolSidebarWindow</c>，保留原开关 <c>SidebarEnabled</c>）。</summary>
    Sidebar,

    /// <summary>灵动岛（功能开关 <see cref="FeatureGateKeys.Island"/>, 后续条目实现）。</summary>
    Island,

    /// <summary>悬浮按钮（功能开关 <see cref="FeatureGateKeys.FloatingButton"/>，后续条目实现）。</summary>
    FloatingButton,
}

/// <summary>接入仲裁的浮层入口。实现方只描述自身状态，何时收起由 <see cref="OverlayArbiter"/> 决定。</summary>
public interface IOverlayEntry
{
    OverlayKind Kind { get; }

    /// <summary>当前是否处于「展开」形态。收起态（如侧栏只剩抓手）返回 false。</summary>
    bool IsExpanded { get; }

    /// <summary>仲裁器要求收起：实现方应立即（或按自身动画）收起，不得再次请求展开。</summary>
    void CollapseFromArbiter();
}

/// <summary>
/// 浮层入口仲裁（2026-12-19，v1.3 开发清单 02）。
///
/// <para>
/// 规则：同一时刻最多只有一个入口处于展开态。任何入口展开前调用
/// <see cref="NotifyExpanded"/>，仲裁器负责收起其他已展开的入口；
/// 收起完成后入口调用 <see cref="NotifyCollapsed"/> 释放占用。
/// 侧栏、灵动岛、悬浮按钮共用这一个仲裁器，⛔ 不要各自判断对方状态再抢 Z-Order。
/// </para>
/// <para>
/// 全部关闭时：各入口各自负责释放窗口/钩子/计时器，仲裁器里只留登记项，不持有任何系统资源。
/// </para>
/// </summary>
public static class OverlayArbiter
{
    private static readonly object Gate = new();
    private static readonly Dictionary<OverlayKind, IOverlayEntry> Entries = new();
    private static OverlayKind? _expanded;

    /// <summary>当前处于展开态的入口；无则 null。</summary>
    public static OverlayKind? Expanded
    {
        get { lock (Gate) return _expanded; }
    }

    public static void Register(IOverlayEntry entry)
    {
        if (entry is null) return;
        lock (Gate) Entries[entry.Kind] = entry;
    }

    public static void Unregister(OverlayKind kind)
    {
        lock (Gate)
        {
            Entries.Remove(kind);
            if (_expanded == kind) _expanded = null;
        }
    }

    /// <summary>
    /// 某个入口宣告展开：先记下它，再收起其他所有正展开的入口。
    /// 被收起方如需回调 <see cref="NotifyCollapsed"/>，不会影响本次占用。
    /// </summary>
    public static void NotifyExpanded(OverlayKind kind)
    {
        List<IOverlayEntry> others = new();
        lock (Gate)
        {
            _expanded = kind;
            foreach (var kv in Entries)
            {
                if (kv.Key == kind) continue;
                if (kv.Value.IsExpanded) others.Add(kv.Value);
            }
        }

        foreach (var other in others)
        {
            try { other.CollapseFromArbiter(); }
            catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("OverlayArbiter", "Services/Overlay/OverlayArbiter.cs:91", __ex); }
        }
    }

    /// <summary>某个入口收起后释放占用。该入口还有实例处于展开态时不清除占用（双侧栏场景）。</summary>
    public static void NotifyCollapsed(OverlayKind kind)
    {
        lock (Gate)
        {
            if (_expanded != kind) return;
            if (Entries.TryGetValue(kind, out var entry) && entry.IsExpanded) return;
            _expanded = null;
        }
    }

    /// <summary>收起所有已展开的入口（退出、全局关闭时用）。</summary>
    public static void CollapseAll()
    {
        List<IOverlayEntry> expanded = new();
        lock (Gate)
        {
            _expanded = null;
            foreach (var entry in Entries.Values)
                if (entry.IsExpanded) expanded.Add(entry);
        }

        foreach (var entry in expanded)
        {
            try { entry.CollapseFromArbiter(); }
            catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("OverlayArbiter", "Services/Overlay/OverlayArbiter.cs:120", __ex); }
        }
    }

    /// <summary>清空登记（进程退出时用）。</summary>
    public static void Reset()
    {
        lock (Gate)
        {
            Entries.Clear();
            _expanded = null;
        }
    }
}
