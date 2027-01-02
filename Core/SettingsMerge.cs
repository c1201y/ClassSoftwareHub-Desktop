using System.Text.Json.Nodes;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 设置「保护态」下的保存前合并（2027-01-02 审计 BUG-1）。
///
/// <para>
/// 背景：<c>SettingsStore.Load()</c> 读盘失败（非 JSON 损坏，如文件被占用）时只置
/// <c>_loadFailed</c>、<c>Current</c> 停在默认值；原来的 <c>Save()</c> 一旦读到磁盘就把
/// <c>Current</c> 整份换成磁盘内容 —— 本次会话界面里改的、导入的配置全被静默丢弃。
/// </para>
/// <para>
/// 这里改为「以磁盘内容为底，把内存相对基准快照的**顶层属性差异**重放上去」。
/// 纯 JSON 进、纯 JSON 出，便于脱离 WinUI 做样例验证。
/// </para>
/// </summary>
public static class SettingsMerge
{
    /// <summary>
    /// 合并三份设置 JSON：
    /// <paramref name="baselineJson"/> 是进入保护态时内存的快照，
    /// <paramref name="currentJson"/> 是此刻内存里的设置，
    /// <paramref name="diskJson"/> 是磁盘上读到的设置（null = 没有可用的磁盘内容，直接以内存为准）。
    /// </summary>
    public static string Merge(string? baselineJson, string currentJson, string? diskJson)
    {
        var current = JsonNode.Parse(currentJson) as JsonObject ?? new JsonObject();
        if (string.IsNullOrWhiteSpace(diskJson)) return current.ToJsonString();

        var disk = JsonNode.Parse(diskJson) as JsonObject ?? new JsonObject();
        var baseline = string.IsNullOrWhiteSpace(baselineJson) ? null : JsonNode.Parse(baselineJson) as JsonObject;

        foreach (var (key, value) in current)
        {
            // 基准里没有这个键 → 视为新增/改动；基准里有且与当前相同 → 保持磁盘原值
            if (baseline is not null
                && baseline.TryGetPropertyValue(key, out var before)
                && JsonNode.DeepEquals(before, value))
                continue;

            disk[key] = value?.DeepClone();
        }

        return disk.ToJsonString();
    }
}
