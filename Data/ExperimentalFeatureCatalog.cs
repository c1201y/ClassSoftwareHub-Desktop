using System;
using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Data;























public static class ExperimentalFeatureCatalog
{
    /// <summary>
    /// 实验性功能清单。**目前为空**（2026-12-13）：唯一一项「程序专杀」验收通过后已转正，
    /// 从本表移除并并入实用工具（2026-12-20 起）（见 <see cref="ToolCatalog"/> 的 <c>procguard</c> 条目）。
    /// 空表时导航里的「实验性功能」分组会整块收起（见 <c>ShellPage.BuildExperimentalNavItems</c>）；
    /// 以后再加实验特性，往这里加一条即可自动恢复。
    /// </summary>
    public static readonly IReadOnlyList<ExperimentalFeature> All = new List<ExperimentalFeature>
    {
        // 「程序专杀」（procguard）2026-12-13 转正，不再是实验性功能。
    };

    
    
    
    
    
    
    
    
    
    public static ExperimentalFeature? Find(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;

        foreach (var def in All)
        {
            if (string.Equals(def.Tag, tag, StringComparison.OrdinalIgnoreCase)) return def;
        }

        return null;
    }
}
