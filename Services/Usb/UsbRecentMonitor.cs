using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.Usb;

/// <summary>
/// U 盘「最近文档」的实时变动监听（2026-12-26 加）：给每块接入的 U 盘卷挂 <see cref="FileSystemWatcher"/>，
/// 事件驱动（不轮询），只记「被重命名的文件 → 发生时刻」，并在安静 700ms 后通知调用方重扫。
///
/// <para>
/// 分工：新建 / 修改 / 从别的电脑拷进来，文件本身的创建时间或修改时间就会变，扫描直接能认出来，
/// 这里只负责触发重扫；只有重命名既不改修改时间也不改创建时间，才需要记住发生时刻（仅本次运行有效，
/// 而且只在装了本程序且正在运行的电脑上改名才捕捉得到；别的电脑上改的名没有系统时间戳可查）。
/// </para>
/// <para>
/// 线程：文件系统事件在后台线程到达，<see cref="Changed"/> 也在后台线程触发（由内部防抖计时器发出），
/// 调用方自己切回 UI 线程。 <see cref="ActivitySnapshot"/> 可跨线程调用。
/// </para>
/// </summary>
public sealed class UsbRecentMonitor : IDisposable
{
    private const int DebounceMs = 700;

    private readonly object _gate = new();
    private readonly Dictionary<string, DateTime> _activity = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Timer _debounce;
    private bool _disposed;

    /// <summary>有影响的变动停下约 700ms 后触发（后台线程）。</summary>
    public event Action<UsbRecentMonitor>? Changed;

    public UsbRecentMonitor(IReadOnlyList<string> roots)
    {
        _debounce = new Timer(_ => RaiseChanged(), null, Timeout.Infinite, Timeout.Infinite);

        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            try
            {
                if (!Directory.Exists(root)) continue;

                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                                   NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                    InternalBufferSize = 64 * 1024,
                };
                watcher.Created += (_, e) => OnCreated(e.FullPath);
                watcher.Changed += (_, e) => OnCreated(e.FullPath);
                watcher.Deleted += (_, e) => OnDeleted(e.FullPath);
                watcher.Renamed += (_, e) => OnRenamed(e.OldFullPath, e.FullPath);
                watcher.Error += (_, e) =>
                {
                    try { AppLog.Warn("usb", "最近文档监听异常：" + e.GetException().Message); } catch { }
                    Schedule();
                };
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception ex)
            {
                AppLog.Warn("usb", $"无法监听卷 {root} 的文件变动：{ex.Message}");
            }
        }
    }

    /// <summary>当前记住的「路径 → 最近变动时刻」副本，供扫描合并。</summary>
    public IReadOnlyDictionary<string, DateTime> ActivitySnapshot()
    {
        lock (_gate) return new Dictionary<string, DateTime>(_activity, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 暂时关闭目录监听句柄（保留已记住的重命名记录）。
    /// 安全弹出前必须先调：FileSystemWatcher 会一直持有卷根目录的句柄，
    /// 导致 FSCTL_LOCK_VOLUME 返回拒绝访问、本程序自己把卷锁死。
    /// </summary>
    public void Suspend()
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var watcher in _watchers)
            {
                try { watcher.EnableRaisingEvents = false; } catch { }
            }
        }
    }

    /// <summary>弹出失败后恢复监听（<see cref="Suspend"/> 之后）；卷已不在时静默跳过。</summary>
    public void Resume()
    {
        lock (_gate)
        {
            if (_disposed) return;
            foreach (var watcher in _watchers)
            {
                try
                {
                    if (Directory.Exists(watcher.Path)) watcher.EnableRaisingEvents = true;
                }
                catch { }
            }
        }
    }

    private void OnCreated(string path)
    {
        // 新建 / 改写会刷新文件的创建时间或修改时间，扫描按时间戳就能认出来；
        // 这里不记活动表（不随复制文件数量膨胀内存），只触发一次防抖重扫。
        if (!UsbRecentFiles.IsSupported(path)) return;
        Schedule();
    }

    private void OnDeleted(string path)
    {
        var touched = false;
        lock (_gate)
        {
            if (_disposed) return;
            if (_activity.Remove(path)) touched = true;
            var prefix = path.TrimEnd('\\') + "\\";
            var keys = _activity.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var key in keys)
            {
                _activity.Remove(key);
                touched = true;
            }
        }
        if (touched || UsbRecentFiles.IsSupported(path)) Schedule();
    }

    private void OnRenamed(string oldPath, string newPath)
    {
        var touched = false;
        lock (_gate)
        {
            if (_disposed) return;

            // 文件改名：新路径记成「刚刚变动」。
            // 目录改名：把目录下已记住的路径前缀整体搬过去（保留原变动时刻），不把整目录的文件都顶成最新。
            var oldPrefix = oldPath.TrimEnd('\\') + "\\";
            var newPrefix = newPath.TrimEnd('\\') + "\\";
            var keys = _activity.Keys.Where(k => k.StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var key in keys)
            {
                if (_activity.Remove(key, out var when))
                {
                    _activity[newPrefix + key[oldPrefix.Length..]] = when;
                    touched = true;
                }
            }

            if (_activity.Remove(oldPath)) touched = true;
            if (UsbRecentFiles.IsSupported(newPath))
            {
                _activity[newPath] = DateTime.Now;
                touched = true;
            }
        }
        if (touched) Schedule();
    }

    private void Schedule()
    {
        lock (_gate)
        {
            if (_disposed) return;
            try { _debounce.Change(DebounceMs, Timeout.Infinite); } catch { }
        }
    }

    private void RaiseChanged()
    {
        lock (_gate)
        {
            if (_disposed) return;
        }
        try { Changed?.Invoke(this); }
        catch (Exception ex) { AppLog.Warn("usb", "最近文档变动回调失败：" + ex.Message); }
    }

    public void Dispose()
    {
        List<FileSystemWatcher> watchers;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            watchers = new List<FileSystemWatcher>(_watchers);
            _watchers.Clear();
            _activity.Clear();
        }

        foreach (var watcher in watchers)
        {
            try { watcher.EnableRaisingEvents = false; } catch { }
            try { watcher.Dispose(); } catch { }
        }
        try { _debounce.Dispose(); } catch { }
    }
}
