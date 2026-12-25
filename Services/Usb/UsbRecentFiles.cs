using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace ClassSoftwareHub.Desktop.Services.Usb;

/// <summary>
/// 扫 U 盘上的最近文档：按文件修改时间倒序，只看文档 / 图片 / 音视频。
///
/// <para>
/// ⚠️ 用修改时间（LastWriteTime）而不是创建时间：文件复制到 U 盘时创建时间会全部刷新为同一刻，
/// 只有修改时间还能反映「最近编辑 / 制作」。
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

    /// <summary>扫描给定盘根下的最近文件（结果按修改时间倒序，最多 <see cref="MaxItems"/> 条）。</summary>
    public static List<UsbRecentFile> Scan(IReadOnlyList<string> roots, DateTime minModified,
        int max = MaxItems, CancellationToken cancellationToken = default)
    {
        var results = new List<UsbRecentFile>();
        if (roots.Count == 0 || max <= 0) return results;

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
                        if (modified < minModified) continue;

                        var parent = file.DirectoryName ?? root;
                        var folder = Path.GetRelativePath(root, parent);
                        if (folder == ".") folder = "";

                        results.Add(new UsbRecentFile
                        {
                            FullPath = file.FullName,
                            Name = file.Name,
                            Folder = folder,
                            Category = category,
                            SizeBytes = file.Length,
                            Modified = modified,
                        });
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

        return results
            .OrderByDescending(f => f.Modified)
            .Take(max)
            .ToList();
    }
}
