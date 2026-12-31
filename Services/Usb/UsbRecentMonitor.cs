using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Linq;
using System.Threading;
using ClassSoftwareHub.Desktop.Core;

namespace ClassSoftwareHub.Desktop.Services.Usb;

public sealed class UsbRecentMonitor : IDisposable
{
    private const int DebounceMs = 700;

    private readonly object _gate = new();
    private readonly Dictionary<string, DateTime> _activity = new(StringComparer.OrdinalIgnoreCase);
    // 仅订阅 Shell 变更通知，不在可移动盘上保持目录句柄。非 Shell 写入在下次展开时刷新。
    private readonly string[] _roots;
    private readonly IntPtr _hwnd;
    private uint _registration;
    private bool _suspended;
    private readonly Timer _debounce;
    private bool _disposed;
    private const uint ShellChanged = 0x8000 + 0x574;
    private static readonly Dictionary<IntPtr, UsbRecentMonitor> Instances = new();
    private static readonly WindowProc Callback = Receive;
    public event Action<UsbRecentMonitor>? Changed;

    public UsbRecentMonitor(IntPtr hwnd, IReadOnlyList<string> roots)
    {
        _hwnd = hwnd;
        _roots = roots.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.TrimEnd('\\') + "\\").ToArray();
        _debounce = new Timer(_ => RaiseChanged(), null, Timeout.Infinite, Timeout.Infinite);
        if (!SetWindowSubclass(hwnd, Callback, ShellChanged, 0)) return;
        Instances[hwnd] = this;
        if (SHGetSpecialFolderLocation(0, 0, out var desktop) != 0) return;
        try
        {
            var entry = new Entry { Pidl = desktop, Recursive = 1 };
            // SHCNRF_ShellLevel | SHCNRF_NewDelivery，仅文件及目录事件。
            _registration = SHChangeNotifyRegister(hwnd, 0x8002, 0x2301F, ShellChanged, 1, ref entry);
        }
        finally { Marshal.FreeCoTaskMem(desktop); }
    }

    private static IntPtr Receive(IntPtr hwnd, uint message, IntPtr w, IntPtr l, nuint id, IntPtr data)
    {
        if (message == ShellChanged && Instances.TryGetValue(hwnd, out var instance))
        {
            try { instance.ReadChange(w, unchecked((uint)l.ToInt64())); }
            catch (Exception ex) { AppLog.Warn("usb", ex.Message); }
            return 0;
        }
        return DefSubclassProc(hwnd, message, w, l);
    }

    private void ReadChange(IntPtr handle, uint processId)
    {
        var token = SHChangeNotification_Lock(handle, processId, out var items, out int kind);
        if (token == 0) return;
        try
        {
            if (_disposed || _suspended || items == 0) return;
            string? GetPath(int index)
            {
                var pidl = Marshal.ReadIntPtr(items, index * IntPtr.Size);
                var buffer = new StringBuilder(260);
                if (pidl == 0 || !SHGetPathFromIDListW(pidl, buffer)) return null;
                var name = buffer.ToString();
                return _roots.Any(root => name.StartsWith(root, StringComparison.OrdinalIgnoreCase)) ? name : null;
            }
            var path = GetPath(0);
            if ((kind & 0x20001) != 0)
            {
                var next = GetPath(1);
                if (path != null && next != null) OnRenamed(path, next);
                else if (path != null) OnDeleted(path);
                else if (next != null) OnCreated(next);
            }
            else if (path != null)
            {
                if ((kind & 0x14) != 0) OnDeleted(path);
                else if ((kind & 0x1008) != 0) Schedule();
                else OnCreated(path);
            }
        }
        finally { SHChangeNotification_Unlock(token); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Entry { public IntPtr Pidl; public int Recursive; }
    private delegate IntPtr WindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l, nuint id, IntPtr data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(IntPtr h, WindowProc proc, nuint id, IntPtr data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(IntPtr h, WindowProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern IntPtr DefSubclassProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("shell32.dll")] private static extern int SHGetSpecialFolderLocation(IntPtr h, int folder, out IntPtr pidl);
    [DllImport("shell32.dll")] private static extern uint SHChangeNotifyRegister(IntPtr h, int flags, int events, uint msg, int count, ref Entry entry);
    [DllImport("shell32.dll")] private static extern bool SHChangeNotifyDeregister(uint id);
    [DllImport("shell32.dll")] private static extern IntPtr SHChangeNotification_Lock(IntPtr data, uint pid, out IntPtr items, out int kind);
    [DllImport("shell32.dll")] private static extern bool SHChangeNotification_Unlock(IntPtr token);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool SHGetPathFromIDListW(IntPtr pidl, StringBuilder buffer);

    public IReadOnlyDictionary<string, DateTime> ActivitySnapshot()
    {
        lock (_gate) return new Dictionary<string, DateTime>(_activity, StringComparer.OrdinalIgnoreCase);
    }
    public void Suspend() { lock (_gate) { _suspended = true; _debounce.Change(Timeout.Infinite, Timeout.Infinite); } }
    public void Resume() { lock (_gate) _suspended = false; }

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
            if (_disposed || _suspended) return;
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
            if (_disposed || _suspended) return;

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
            if (_disposed || _suspended) return;
            try { _debounce.Change(DebounceMs, Timeout.Infinite); } catch { }
        }
    }

    private void RaiseChanged()
    {
        lock (_gate)
        {
            if (_disposed || _suspended) return;
        }
        try { Changed?.Invoke(this); }
        catch (Exception ex) { AppLog.Warn("usb", "最近文档变动回调失败：" + ex.Message); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _activity.Clear();
        }
        if (_registration != 0) SHChangeNotifyDeregister(_registration);
        if (Instances.Remove(_hwnd)) RemoveWindowSubclass(_hwnd, Callback, ShellChanged);
        _debounce.Dispose();
    }
}
