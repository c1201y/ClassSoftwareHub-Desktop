using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace ClassSoftwareHub.Desktop.Services;

internal static class LogArchive
{
    // 允许日志继续写入。跳过被独占或刚被轮换的文件。
    internal static int Write(string zip, IEnumerable<(string Entry, string Path)> files, Action<Exception> skipped)
    {
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        var count = 0;
        foreach (var file in files)
        {
            try
            {
                using var src = new FileStream(file.Path, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete);
                var entry = archive.CreateEntry(file.Entry, CompressionLevel.Optimal);
                using var dst = entry.Open();
                src.CopyTo(dst);
                count++;
            }
            catch (Exception ex) { skipped(ex); }
        }
        return count;
    }
}
