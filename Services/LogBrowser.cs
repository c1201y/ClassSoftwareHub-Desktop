using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services;

internal static class LogBrowser
{
    /// <summary>一次运行（一个会话目录）。</summary>
    internal sealed class LogSession
    {
        public string Name { get; init; } = "";
        public string FullPath { get; init; } = "";
        public DateTime Started { get; init; }
        public long Bytes { get; init; }
        public int Files { get; init; }
        public bool IsCurrent { get; init; }
        public bool IsLegacy { get; init; }

        /// <summary>
        /// 下拉里显示什么：当前那次标「本次运行」，升级前归档单独标一句，
        /// 其余显示「月-日 时:分:秒 · N 个文件」。
        /// ⚠️ 不显示完整目录名（<c>2026-10-11_00-13-41</c>）：太长会把控制行撑爆。
        /// </summary>
        public string Display =>
            IsCurrent ? $"本次运行 · {Started:HH:mm:ss}"
            : IsLegacy ? "升级前的历史日志"
            : $"{Started:MM-dd HH:mm:ss} · {Files} 个文件";

        public override string ToString() => Display;
    }

    internal sealed class LogFile
    {
        public string Path { get; init; } = "";
        public string Name { get; init; } = "";
        public long Size { get; init; }
        public DateTime Modified { get; init; }

        /// <summary>
        /// 下拉里直接带用途短名（用户不知道一堆 log 是干嘛的）。只放短名 —— 整句太长；
        /// 大小与时间也不放进下拉（它们随写入变化，摆快照值只会误导）。
        /// </summary>
        public string Display => $"{Name}　{LogReader.Describe(Name).Short}";
        public override string ToString() => Display;
    }

    /// <summary>会话目录下的 <c>*.log</c>（只扫顶层；会话目录里也放不下别的东西）。</summary>
    internal static List<LogFile> ScanFiles(string dir)
    {
        var list = new List<LogFile>();
        try
        {
            if (!Directory.Exists(dir)) return list;

            foreach (var path in Directory.GetFiles(dir, "*.log"))
            {
                try
                {
                    var info = new FileInfo(path);
                    list.Add(new LogFile
                    {
                        Path = path,
                        Name = info.Name,
                        Size = info.Length,
                        Modified = info.LastWriteTime,
                    });
                }
                catch (Exception ex) { AppLog.Swallow("LogBrowser", nameof(ScanFiles), ex); }
            }
        }
        catch (Exception ex) { AppLog.Swallow("LogBrowser", nameof(ScanFiles), ex); }

        // app.log 恒排第一（它是主文件），其余按最后写入倒序
        return list
            .OrderByDescending(f => f.Name.Equals("app.log", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(f => f.Modified)
            .ToList();
    }

    internal static List<LogSession> Sessions()
    {
        try
        {
            return LogHome.Scan()
                .Select(s => new LogSession
                {
                    Name = s.Name,
                    FullPath = s.FullPath,
                    Started = s.StartedLocal,
                    Bytes = s.Bytes,
                    Files = s.FileCount,
                    IsCurrent = s.IsCurrent,
                    IsLegacy = s.IsLegacy,
                })
                .ToList();
        }
        catch (Exception ex)
        {
            AppLog.Swallow("LogBrowser", nameof(Sessions), ex);
            return new List<LogSession>();
        }
    }

    internal static void Export(Action<string> report)
    {
        try
        {
            var root = AppLog.Root;
            if (!Directory.Exists(root)) { report("没有可导出的日志。"); return; }

            var sessions = LogHome.Scan();
            if (sessions.Count == 0) { report("没有可导出的日志。"); return; }

            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktop)) desktop = root;

            var zip = Path.Combine(desktop, $"ClassSoftwareHub-日志-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
            if (File.Exists(zip)) File.Delete(zip);

            var files = sessions.SelectMany(s => ScanFiles(s.FullPath)
                .Select(f => (s.Name + "/" + f.Name, f.Path)));
            var count = LogArchive.Write(zip, files, ex => AppLog.Swallow("LogBrowser", nameof(Export), ex));

            report($"已导出 {sessions.Count} 次运行的 {count} 个日志文件到：{zip}。发送前请先打开看一眼，里面可能有本机路径与设备信息。");
        }
        catch (Exception ex)
        {
            report("导出失败：" + ex.Message);
        }
    }
}
