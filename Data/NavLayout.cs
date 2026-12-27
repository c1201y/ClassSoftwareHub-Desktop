using System;
using System.Collections.Generic;
using System.Linq;

namespace ClassSoftwareHub.Desktop.Data;



















public sealed class NavPlaceable
{
    
    public string Tag { get; init; } = "";

    public string Name { get; init; } = "";

    
    public ToolGroup Group { get; init; } = ToolGroup.Classroom;

    
    public string Glyph { get; init; } = "";

    
    public string Desc { get; init; } = "";

    
    public bool DefaultTopLevel { get; init; }

    
    
    
    
    public bool AboveFunctionPlot { get; init; }
}



















public static class NavLayout
{
    
    public static readonly IReadOnlyList<string> FixedTopLevel = new[]
    {
        "home", "apps", "hubai", "sidebar",
    };

    
    public static readonly IReadOnlyList<NavPlaceable> Pages = new List<NavPlaceable>
    {
        new()
        {
            Tag = "announce", Name = "教室喊话", Group = ToolGroup.Classroom,
            Glyph = "\uE720",
            Desc = "向同一配对码的设备发送一条通知，显示 180 秒后自动消失。",
            DefaultTopLevel = true, AboveFunctionPlot = true,
        },
        new()
        {
            Tag = "dictionary", Name = "查阅单词", Group = ToolGroup.Classroom,
            Glyph = "\uE8F1",
            Desc = "内置约三万条常用词，未收录的词转在线词典查询，支持英汉互译与整句翻译。",
            DefaultTopLevel = true,
        },
        new()
        {
            Tag = "docs", Name = "电教指南库", Group = ToolGroup.System,
            Glyph = "\uE8A5",
            Desc = "电教委员的图文教程，含大屏与电脑维护经验，支持按标题、简介与标签检索。",
            DefaultTopLevel = true,
        },
        new()
        {
            
            
            
            
            Tag = "ppttouch", Name = "PowerPoint 触控优化", Group = ToolGroup.Utility,
            Glyph = "\uE786",
            Desc = "放映时轻点屏幕翻到下一页，上下滑动切换页面，长按弹出放映菜单。",
            // 2026-12-20 Nick 定：默认收在实用工具分组内（不再默认占一级，可在自定义导航栏里提升）
            DefaultTopLevel = false,
        },
    };

    
    
    
    
    
    
    /// <summary>
    /// 工具页导航项（实时计算）：受前瞻功能开关控制的工具在开关关闭时不出现（2026-12-26）。
    /// ⛔ 不要缓存成静态只读字段，否则开关切换后导航不刷新。
    /// </summary>
    public static IReadOnlyList<NavPlaceable> Tools =>
        ToolCatalog.All
            .Where(t => !t.Standalone)
            .Where(ToolCatalog.IsAvailable)
            // 窗口型工具不进导航与工具页（2026-12-05）：点了不切页面，夹在页面列表里显得空。
            // 入口统一走侧边栏 / 托盘 / 右键；搜索仍能命中（SearchIndex 直接读 ToolCatalog）。
            .Where(t => t.WindowType is null)
            .Where(t => !Pages.Any(p => Same(p.Tag, t.Id)))
            .Select(t => new NavPlaceable
            {
                Tag = t.Id,
                Name = t.Name,
                Group = t.Group,
                Glyph = t.Glyph,
                Desc = t.Desc,
                DefaultTopLevel = false,
            })
            .ToList();

    public static IReadOnlyList<NavPlaceable> All => Pages.Concat(Tools).ToList();

    
    public static NavPlaceable? Find(string? tag)
        => string.IsNullOrEmpty(tag)
            ? null
            : All.FirstOrDefault(p => string.Equals(p.Tag, tag, StringComparison.OrdinalIgnoreCase));

    
    /// <summary>
    /// 固定在一级的页面，不随「自定义导航栏」收进分组（Nick 2026-11-28：电教指南库默认一级、不折叠）。
    /// </summary>
    public static bool IsFixedTopLevel(string? tag) => Same(tag, "docs");

    public static bool IsTopLevel(string? tag)
    {
        if (Find(tag) is not { } placeable) return true;   
        if (IsFixedTopLevel(tag)) return true;

        var s = App.Settings.Current;

        
        if (Contains(s.NavTopLevel, tag)) return true;
        if (Contains(s.NavSecondLevel, tag)) return false;

        return placeable.DefaultTopLevel;
    }

    
    
    
    
    public static void SetTopLevel(string tag, bool topLevel)
    {
        if (Find(tag) is not { } placeable) return;
        if (IsFixedTopLevel(tag)) return;
        if (IsTopLevel(tag) == topLevel) return;

        var s = App.Settings.Current;

        var promoted = (s.NavTopLevel ?? Array.Empty<string>()).ToList();
        var demoted = (s.NavSecondLevel ?? Array.Empty<string>()).ToList();

        promoted.RemoveAll(t => Same(t, tag));
        demoted.RemoveAll(t => Same(t, tag));

        
        if (topLevel != placeable.DefaultTopLevel)
            (topLevel ? promoted : demoted).Add(tag);

        s.NavTopLevel = promoted.ToArray();
        s.NavSecondLevel = demoted.ToArray();
    }

    
    
    
    
    
    public static IReadOnlyList<NavPlaceable> SecondLevel(ToolGroup group)
        => All.Where(p => p.Group == group && !IsTopLevel(p.Tag)).ToList();

    private static bool Contains(string[]? list, string? tag)
        => list is { Length: > 0 } && list.Any(t => Same(t, tag));

    private static bool Same(string? a, string? b)
        => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
