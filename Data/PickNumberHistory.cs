using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ClassSoftwareHub.Desktop.Data;

/// <summary>
/// 随机抽号的按轮记录（%LOCALAPPDATA%\ClassSoftwareHub\pick-number-history.json）。
///
/// 每轮以「重置记录」或「不重复开关切换」为分界；无论开没开「不重复」，每次抽号都记一条带时间的记录。
/// 这样老师回看时能按轮对账：哪一轮是重复的、哪一轮是不重复的、每轮抽过哪些号/名字、什么时候抽的。
/// </summary>
public sealed class PickNumberHistory
{
    public static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ClassSoftwareHub", "pick-number-history.json");

    private const int MaxRounds = 60;

    public List<PickNumberRound> Rounds { get; set; } = new();
    public int NextRoundNo { get; set; } = 1;

    public static PickNumberHistory Load()
    {
        var history = new PickNumberHistory();
        try
        {
            if (File.Exists(StorePath))
                history = JsonSerializer.Deserialize<PickNumberHistory>(File.ReadAllText(StorePath)) ?? new PickNumberHistory();
        }
        catch { /* 存档坏了就重来 */ }

        history.Rounds ??= new List<PickNumberRound>();
        foreach (var round in history.Rounds)
            round.Draws ??= new List<PickNumberDraw>();
        if (history.NextRoundNo < 1) history.NextRoundNo = 1;
        return history;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(this));
        }
        catch { /* 存不上不影响抽号 */ }
    }

    /// <summary>确保有一条进行中的轮次；没有就按当前「不重复」状态开一轮。</summary>
    public PickNumberRound EnsureCurrent(bool noRepeat, string reason)
    {
        var last = Rounds.LastOrDefault();
        if (last is not null && !last.EndedAt.HasValue) return last;

        var round = NewRound(noRepeat, reason);
        Rounds.Add(round);
        Trim();
        return round;
    }

    /// <summary>结束当前轮，按当前「不重复」状态开新一轮（重置记录 / 切换不重复都走这里）。</summary>
    public PickNumberRound StartNext(bool noRepeat, string reason)
    {
        var now = DateTimeOffset.Now;
        var last = Rounds.LastOrDefault();
        if (last is not null && !last.EndedAt.HasValue) last.EndedAt = now;

        var round = NewRound(noRepeat, reason);
        Rounds.Add(round);
        Trim();
        return round;
    }

    /// <summary>记一次抽号（无论是否「不重复」）。</summary>
    public void AddDraw(bool noRepeat, string ensureReason, string pool, string values, int count)
    {
        var round = EnsureCurrent(noRepeat, ensureReason);
        round.Draws.Add(new PickNumberDraw
        {
            At = DateTimeOffset.Now,
            Pool = pool,
            Values = values,
            Count = count,
        });
        Trim();
    }

    private PickNumberRound NewRound(bool noRepeat, string reason) => new()
    {
        Number = NextRoundNo++,
        NoRepeat = noRepeat,
        StartedAt = DateTimeOffset.Now,
        Reason = reason,
    };

    private void Trim()
    {
        if (Rounds.Count > MaxRounds) Rounds.RemoveRange(0, Rounds.Count - MaxRounds);
        if (NextRoundNo > 1 && Rounds.Count > 0)
            NextRoundNo = Math.Max(NextRoundNo, Rounds.Max(r => r.Number) + 1);
    }
}

public sealed class PickNumberRound
{
    public int Number { get; set; }
    public bool NoRepeat { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    /// <summary>这一轮怎么开始的：打开工具 / 重置记录 / 切换为不重复 / 切换为重复。</summary>
    public string Reason { get; set; } = "";
    public List<PickNumberDraw> Draws { get; set; } = new();
}

public sealed class PickNumberDraw
{
    public DateTimeOffset At { get; set; }
    public string Pool { get; set; } = "";
    public string Values { get; set; } = "";
    public int Count { get; set; }
}
