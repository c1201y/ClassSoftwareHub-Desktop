using System;
using System.Collections.Generic;

namespace ClassSoftwareHub.Desktop.Data;

/// <summary>
/// 「到点没到」的判定 —— 给几个按"每天某几个钟点"干活的巡检器共用。
///
/// <para>
/// 为什么要有这一层（2026-11-27 修）：程序专杀（<see cref="ProcessGuard"/>）与白板专杀
/// （<see cref="EasiNoteGuard"/>）原来都只认「**当前这一分钟**」：
/// <c>cfg.Times.Contains(now.ToString("HH:mm"))</c>。
/// 机器睡一觉跨过那一分钟、或者巡检线程被卡住错过那一分钟 —— 这一天的任务就**永久漏掉**。
/// </para>
///
/// <para>
/// 自动关机早就是对的：它按「目标时刻 + 容忍窗口」判。两个专杀没跟上 —— 这里把它们对齐。
/// </para>
/// </summary>
public static class TimePointMatcher
{
    /// <summary>
    /// 到点后还算数的容忍窗口。3 分钟 = 跨过一分钟的睡眠也能兜住（与自动关机同口径）。
    /// </summary>
    public static readonly TimeSpan LateWindow = TimeSpan.FromMinutes(3);

    /// <summary>
    /// 今天这一轮里，哪些时刻已经「到点」（含容忍窗口内）。
    /// <para>
    /// 返回的是**目标时刻**（今天那天的那个钟点），不是当前时间 ——
    /// 记账要用目标时刻做键，同一个钟点当天只会命中一次。
    /// </para>
    /// </summary>
    public static List<DateTime> DueToday(DateTime now, IEnumerable<string>? times)
        => DueToday(now, times, LateWindow);

    /// <summary>同上，但可以指定容忍窗口。</summary>
    public static List<DateTime> DueToday(DateTime now, IEnumerable<string>? times, TimeSpan window)
    {
        var due = new List<DateTime>();
        if (times is null) return due;

        foreach (var raw in times)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            if (!TimeSpan.TryParseExact(raw.Trim(), @"hh\:mm", null, out var span)) continue;

            var target = now.Date.Add(span);
            var late = now - target;
            if (late < TimeSpan.Zero || late > window) continue;   // 还没到 / 已过容忍窗口

            due.Add(target);
        }

        return due;
    }

    /// <summary>
    /// 逐时刻认领本轮新到点（2027-01-02 审计 BUG-2）：把 <paramref name="due"/> 里
    /// **之前没记过账**的目标时刻全部记下，按时间升序返回。
    /// <para>
    /// 记账键 =「日期 + 时刻」+ <paramref name="suffix"/>（程序专杀传规则名，白板专杀为空）。
    /// 调用方拿到非空就为这条规则执行一次 —— 多时间点不再只看第一个：
    /// 原来只取 <c>hits[0]</c>，08:00 与 08:02 同时落在容忍窗口时，08:02 要等 08:00 移出窗口才轮得到。
    /// </para>
    /// </summary>
    public static List<DateTime> Claim(IEnumerable<DateTime> due, ISet<string> fired, string suffix = "")
    {
        var fresh = new List<DateTime>();
        foreach (var target in due)
        {
            if (!fired.Add($"{target:yyyy-MM-dd HH:mm}{suffix}")) continue;
            fresh.Add(target);
        }
        fresh.Sort();
        return fresh;
    }

    /// <summary>
    /// 记账只留当天：跨天后删掉非今天的键（2027-01-02）。
    /// 原来是「超过 512 条整表 Clear」，会把当天已经触发过的键也抹掉，同一窗口内可能重复触发。
    /// </summary>
    public static void PruneOtherDays(HashSet<string> fired, DateTime now)
    {
        var prefix = now.ToString("yyyy-MM-dd");
        fired.RemoveWhere(key => !key.StartsWith(prefix, StringComparison.Ordinal));
    }
}
