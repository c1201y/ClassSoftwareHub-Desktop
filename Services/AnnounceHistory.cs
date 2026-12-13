using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>一条喊话记录（表2-1「可以添加教师喊话记录，记录老师的喊话」）。</summary>
public sealed class AnnounceRecord
{
    /// <summary>收到的时间（本地时间）。</summary>
    public DateTimeOffset Time { get; set; }

    public string From { get; set; } = "";
    public string Text { get; set; } = "";
    public int Duration { get; set; }

    /// <summary>从哪条通道收到的：服务器 / 局域网。</summary>
    public string Channel { get; set; } = "";

    /// <summary>列表里显示的时间，如「12-13 15:42」。</summary>
    public string TimeText => Time.ToLocalTime().ToString("MM-dd HH:mm");
}

/// <summary>
/// 喊话记录存档（<c>%LOCALAPPDATA%\ClassSoftwareHub\announce-history.json</c>）。
///
/// <para>
/// 与 <see cref="Data.ProcessGuardConfig"/> 同一套存法：整体 JSON、缺失字段走默认值。
/// ⛔ 只记「收到」的喊话，不记「发出」的 —— 表里要的是「记录老师的喊话」。
/// ⛔ 上限 200 条：教室机一学期收上千条，全留着既没用又让打开变慢。
/// </para>
/// </summary>
public static class AnnounceHistory
{
    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ClassSoftwareHub", "announce-history.json");

    private const int MaxItems = 200;
    private static readonly object Gate = new();

    /// <summary>记录有变化（新增 / 清空）。界面据此刷新。</summary>
    public static event Action? Changed;

    public static List<AnnounceRecord> Load()
    {
        try
        {
            if (!File.Exists(StorePath)) return new List<AnnounceRecord>();

            var json = File.ReadAllText(StorePath);
            if (string.IsNullOrWhiteSpace(json)) return new List<AnnounceRecord>();

            return JsonSerializer.Deserialize<List<AnnounceRecord>>(json) ?? new List<AnnounceRecord>();
        }
        catch
        {
            // 存档损坏不能让界面炸掉 —— 当作空历史，下次写入会覆盖它
            return new List<AnnounceRecord>();
        }
    }

    /// <summary>追加一条。桌面版在 <c>AnnounceWindow.Show</c> 里调用（预览不记）。</summary>
    public static void Append(AnnounceMessage msg, string channel = "")
    {
        if (msg is null || string.IsNullOrWhiteSpace(msg.Text)) return;

        lock (Gate)
        {
            var list = Load();
            list.Insert(0, new AnnounceRecord
            {
                Time = DateTimeOffset.Now,
                From = (msg.From ?? "").Trim(),
                Text = msg.Text.Trim(),
                Duration = msg.Duration,
                Channel = channel,
            });

            if (list.Count > MaxItems) list.RemoveRange(MaxItems, list.Count - MaxItems);

            Save(list);
        }

        Changed?.Invoke();
    }

    public static void Clear()
    {
        lock (Gate)
        {
            Save(new List<AnnounceRecord>());
        }

        Changed?.Invoke();
    }

    private static void Save(List<AnnounceRecord> list)
    {
        try
        {
            var dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(StorePath, JsonSerializer.Serialize(list));
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("announce", ex, "写入喊话记录");
        }
    }
}
