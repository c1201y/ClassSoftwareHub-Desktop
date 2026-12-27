using System;
using System.Collections.Generic;
using System.Linq;

namespace ClassSoftwareHub.Desktop.Services.Usb;

/// <summary>U 盘上的一个已挂载分区。</summary>
public sealed class UsbVolume
{
    /// <summary>如 <c>E:\</c>。</summary>
    public string RootPath { get; init; } = "";

    /// <summary>盘符字母，如 <c>E</c>。</summary>
    public char Letter { get; init; }

    public string Label { get; init; } = "";
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }
}

/// <summary>一个 USB 存储设备（一个物理盘，可能带多个分区）。</summary>
public sealed class UsbDevice
{
    public int DiskNumber { get; init; }

    /// <summary>物理盘的 PnP 设备实例号（弹出时用）。</summary>
    public uint DevInst { get; init; }

    public string InstanceId { get; init; } = "";

    /// <summary>厂商 + 型号，如「SanDisk Ultra USB Device」。</summary>
    public string Name { get; init; } = "";

    public List<UsbVolume> Volumes { get; init; } = new();

    public long TotalBytes => Volumes.Sum(v => Math.Max(0, v.TotalBytes));
    public long FreeBytes => Volumes.Sum(v => Math.Max(0, v.FreeBytes));

    /// <summary>盘符串，如「E:」或「E:、F:」。</summary>
    public string LettersText => string.Join("、", Volumes.Select(v => v.Letter + ":"));

    public string SummaryText
    {
        get
        {
            var pieces = new List<string> { LettersText };
            if (TotalBytes > 0)
            {
                pieces.Add($"可用 {FormatSize(FreeBytes)} / 共 {FormatSize(TotalBytes)}");
            }
            return string.Join("　·　", pieces);
        }
    }

    public static string FormatSize(long bytes)
    {
        if (bytes < 0) return "";
        if (bytes >= 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024 * 1024)).ToString("0.#") + " GB";
        if (bytes >= 1024L * 1024) return (bytes / (1024.0 * 1024)).ToString("0.#") + " MB";
        if (bytes >= 1024) return (bytes / 1024.0).ToString("0.#") + " KB";
        return bytes + " B";
    }
}

public enum UsbEjectStatus
{
    Success,
    Occupied,
    AccessDenied,
    Failed,
}

/// <summary>占用该设备的一项：程序进程或打开的文件夹窗口。</summary>
public sealed class UsbOccupant
{
    public string Display { get; init; } = "";
}

public sealed class UsbEjectResult
{
    public UsbEjectStatus Status { get; init; }
    public string Message { get; init; } = "";
    public List<UsbOccupant> Occupants { get; init; } = new();
    public string Technical { get; init; } = "";
}

/// <summary>U 盘上最近修改的一个文档 / 媒体文件。</summary>
public sealed class UsbRecentFile
{
    public string FullPath { get; init; } = "";
    public string Name { get; init; } = "";

    /// <summary>相对盘根的目录，如「课件\第三单元」；在根目录时为空串。</summary>
    public string Folder { get; init; } = "";

    /// <summary>类别名：演示文稿 / 文档 / 表格 / PDF / 图片 / 视频 / 音频。</summary>
    public string Category { get; init; } = "";

    public long SizeBytes { get; init; }

    /// <summary>文件本身的最后修改时间。</summary>
    public DateTime Modified { get; init; }

    /// <summary>最近活动时间（修改 / 创建 / 重命名等，列表排序与显示用）。</summary>
    public DateTime ActivityTime { get; init; }

    public string SizeText => UsbDevice.FormatSize(SizeBytes);

    public string ModifiedText => ActivityTime.ToString("yyyy-MM-dd HH:mm");
}
