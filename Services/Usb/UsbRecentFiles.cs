using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ClassSoftwareHub.Desktop.Services.Usb;

/// <summary>
/// 扫 U 盘上的最近文档：按「最近活动时间」倒序，只看文档 / 图片 / 音视频。
///
/// <para>
/// 最近活动时间 = max(修改时间, 创建时间, 本次运行监听到的变动时刻)：
/// · 创建时间涵盖「从本地复制 / 移动到 U 盘」的文件（跨卷移动会刷新创建时间，修改时间可能还是旧的）；
/// · 修改时间涵盖正常编辑保存；
/// · 监听时刻（<see cref="UsbRecentMonitor"/>）涵盖重命名这种既不改创建时间也不改修改时间的操作。
/// </para>
/// </summary>
public static class UsbRecentFiles
{
    /// <summary>只保留最近 30 天内修改过的文件。</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);

    /// <summary>最多列 30 条。</summary>
    public const int MaxItems = 30;

    private static readonly Dictionary<string, string> Categories = BuildCategories();

    private static Dictionary<string, string> BuildCategories()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Add(string category, params string[] extensions)
        {
            foreach (var ext in extensions) map[ext] = category;
        }

        Add("演示文稿", ".ppt", ".pptx", ".pptm", ".pps", ".ppsx", ".ppsm", ".pot", ".potx", ".potm", ".dps");
        Add("文档", ".doc", ".docx", ".docm", ".dot", ".dotx", ".rtf", ".wps");
        Add("表格", ".xls", ".xlsx", ".xlsm", ".xlt", ".xltx", ".csv", ".et");
        Add("PDF", ".pdf");
        Add("图片", ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff");
        Add("视频", ".mp4", ".mov", ".avi", ".mkv", ".wmv", ".flv", ".m4v", ".mpg", ".mpeg", ".webm");
        Add("音频", ".mp3", ".wav", ".flac", ".m4a", ".aac", ".wma", ".ogg");

        return map;
    }

    /// <summary>该路径是否是最近文档会列出的文件类型（扩展名在文档 / 图片 / 音视频白名单内）。</summary>
    public static bool IsSupported(string path)
    {
        try
        {
            var name = Path.GetFileName(path);
            if (name.StartsWith("~$", StringComparison.Ordinal) || name.StartsWith(".", StringComparison.Ordinal))
                return false;
            return Categories.ContainsKey(Path.GetExtension(path));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 扫描给定盘根下的最近文件（结果按最近活动时间倒序，最多 <see cref="MaxItems"/> 条）。
    /// <paramref name="activity"/> 为本次运行监听到的路径→变动时刻（可为空，只靠文件时间戳）。
    /// </summary>
    public static List<UsbRecentFile> Scan(IReadOnlyList<string> roots, DateTime minModified,
        int max = MaxItems, CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, DateTime>? activity = null)
    {
        if (roots.Count == 0 || max <= 0) return new();

        // 仅保留最值得展示的 max 项。优先队列的队首最旧；时间完全相同时，
        // 后枚举的项先淘汰，保持原先 OrderBy/ThenBy 的稳定排序语义。
        var results = new PriorityQueue<UsbRecentFile, (DateTime Activity, DateTime Modified, long Tie)>();
        long sequence = 0;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            ReturnSpecialDirectories = false,
            MaxRecursionDepth = 32,
        };

        foreach (var root in roots)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var directory = new DirectoryInfo(root);
                if (!directory.Exists) continue;

                foreach (var file in directory.EnumerateFiles("*", options))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        // Office 锁文件 / 临时文件
                        if (file.Name.StartsWith("~$", StringComparison.Ordinal)) continue;
                        if (file.Name.StartsWith(".", StringComparison.Ordinal)) continue;
                        if (!Categories.TryGetValue(file.Extension, out var category)) continue;

                        var modified = file.LastWriteTime;
                        var created = file.CreationTime;
                        var recent = created > modified ? created : modified;
                        if (activity is not null &&
                            activity.TryGetValue(file.FullName, out var observed) &&
                            observed > recent)
                        {
                            recent = observed;
                        }
                        if (recent < minModified) continue;
                        var priority = (recent, modified, -sequence++);
                        if (results.Count == max && results.TryPeek(out _, out var oldest) &&
                            priority.CompareTo(oldest) <= 0) continue;

                        var parent = file.DirectoryName ?? root;
                        var folder = Path.GetRelativePath(root, parent);
                        if (folder == ".") folder = "";

                        var item = new UsbRecentFile
                        {
                            FullPath = file.FullName,
                            Name = file.Name,
                            Folder = folder,
                            Category = category,
                            SizeBytes = file.Length,
                            Modified = modified,
                            ActivityTime = recent,
                        };
                        if (results.Count == max) results.Dequeue();
                        results.Enqueue(item, priority);
                    }
                    catch (IOException)
                    {
                        // 扫描期间文件被删 / 被拔盘：跳过这一条
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                // 设备被拔出或目录读不了：这一卷到此为止
            }
        }

        return results.UnorderedItems
            .OrderByDescending(pair => pair.Priority)
            .Select(pair => pair.Element)
            .ToList();
    }
}
