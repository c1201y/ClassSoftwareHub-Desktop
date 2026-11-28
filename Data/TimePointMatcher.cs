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
}
