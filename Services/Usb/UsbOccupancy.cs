using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace ClassSoftwareHub.Desktop.Services.Usb;

/// <summary>
/// 弹出失败时，尽量列出「谁在用这台设备」。不提升权限只能做到这个程度：
/// <list type="bullet">
///   <item>打开着该盘路径的资源管理器窗口（Shell.Application 的窗口集合，只读）；</item>
///   <item>程序本体或已加载模块落在该盘上的进程。</item>
/// </list>
/// 拿不到完整句柄表（那需要管理员权限），所以结论是「可能占用」，最终以弹出接口的结果为准。
/// </summary>
public static class UsbOccupancy
{
    private const int MaxItems = 12;

    public static List<UsbOccupant> Find(UsbDevice device)
    {
        var letters = new HashSet<char>(device.Volumes.Select(v => char.ToUpperInvariant(v.Letter)));
        if (letters.Count == 0) return new List<UsbOccupant>();

        var items = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string display)
        {
            if (display.Length > 0 && seen.Add(display)) items.Add(display);
        }

        foreach (var window in FindExplorerWindows(letters)) Add(window);
        foreach (var process in FindProcesses(letters)) Add(process);

        if (items.Count > MaxItems)
        {
            var extra = items.Count - MaxItems;
            items = items.Take(MaxItems).ToList();
            items.Add($"另有 {extra} 项未列出");
        }

        return items.Select(text => new UsbOccupant { Display = text }).ToList();
    }

    private static IEnumerable<string> FindExplorerWindows(HashSet<char> letters)
    {
        var found = new List<string>();
        object? shell = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType is null) return found;
            shell = Activator.CreateInstance(shellType);
            if (shell is null) return found;

            dynamic windows = ((dynamic)shell).Windows();
            int count = windows.Count;
            for (var i = 0; i < count; i++)
            {
                object? window = null;
                try
                {
                    window = windows.Item(i);
                    if (window is null) continue;

                    var url = ((dynamic)window).LocationURL as string ?? "";
                    if (!url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) continue;

                    var path = uri.LocalPath;
                    if (!IsOnLetters(path, letters)) continue;

                    found.Add($"资源管理器窗口 · {path}");
                }
                catch
                {
                    // 单个窗口读不到就跳过
                }
                finally
                {
                    if (window is not null && Marshal.IsComObject(window))
                    {
                        try { Marshal.ReleaseComObject(window); } catch { }
                    }
                }
            }
        }
        catch
        {
            // 资源管理器没在跑或 COM 不可用：退化成只列进程
        }
        finally
        {
            if (shell is not null && Marshal.IsComObject(shell))
            {
                try { Marshal.ReleaseComObject(shell); } catch { }
            }
        }

        return found;
    }

    private static IEnumerable<string> FindProcesses(HashSet<char> letters)
    {
        var found = new List<string>();
        var self = Environment.ProcessId;

        Process[] processes;
        try { processes = Process.GetProcesses(); }
        catch { return found; }

        foreach (var process in processes)
        {
            try
            {
                if (process.Id == self || process.Id <= 4) continue;

                var onDrive = false;

                try
                {
                    var image = process.MainModule?.FileName;
                    if (IsOnLetters(image, letters)) onDrive = true;
                }
                catch
                {
                    // 系统 / 受保护进程取不到路径：跳过，不当作占用
                }

                if (!onDrive)
                {
                    try
                    {
                        foreach (ProcessModule module in process.Modules)
                        {
                            if (IsOnLetters(module.FileName, letters))
                            {
                                onDrive = true;
                                break;
                            }
                        }
                    }
                    catch
                    {
                        // 同上
                    }
                }

                if (onDrive)
                {
                    var name = "";
                    try { name = process.ProcessName; } catch { }
                    if (name.Length > 0) found.Add($"{name}（PID {process.Id}）");
                }
            }
            finally
            {
                process.Dispose();
            }
        }

        return found;
    }

    private static bool IsOnLetters(string? path, HashSet<char> letters)
    {
        if (string.IsNullOrEmpty(path) || path.Length < 2 || path[1] != ':') return false;
        return letters.Contains(char.ToUpperInvariant(path[0]));
    }
}
