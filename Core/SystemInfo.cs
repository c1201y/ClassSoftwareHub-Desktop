using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace ClassSoftwareHub.Desktop.Core;

/// <summary>
/// 首页「硬件信息 / 系统信息」用：抓一份**本机**快照。
/// 全是本机只读查询（注册表 + SMBIOS + Win32），不联网、不落盘、不轮询。
/// </summary>
public static class SystemInfo
{
    /// <summary>一行信息：左标签 + 右值。</summary>
    public sealed record InfoLine(string Label, string Value);

    /// <summary>硬件信息 + 系统信息两个板块。</summary>
    public sealed record QuickInfo(IReadOnlyList<InfoLine> Hardware, IReadOnlyList<InfoLine> System);

    private const string Dash = "—";

    public static QuickInfo Gather()
    {
        var hw = new List<InfoLine>
        {
            new("处理器", CpuText()),
            new("内存", MemoryText()),
            new("硬盘", DiskText()),
            new("触摸", TouchText()),
            new("显卡", GpuText()),
            new("显存", VramText()),
            new("显示器", MonitorText()),
        };

        var sys = new List<InfoLine>
        {
            new("操作系统", OsNameText()),
            new("系统版本", OsVersionText()),
            new("安装日期", InstallDateText()),
            new("虚拟内存", PageFileText()),
            new("虚拟化", VirtualizationText()),
            new("DirectX", DirectXText()),
        };

        return new QuickInfo(Clean(hw), Clean(sys));
    }

    private static IReadOnlyList<InfoLine> Clean(List<InfoLine> list) =>
        list.Select(x => new InfoLine(x.Label, Blank(x.Value) ? Dash : x.Value.Trim())).ToList();

    private static bool Blank(string? s) => string.IsNullOrWhiteSpace(s);

    // ══════════════════════════ 硬件信息 ══════════════════════════

    // ── 处理器：型号 + 核心数 / 线程数 + 频率 ───────────────────
    private static string CpuText()
    {
        try
        {
            string name = "";
            int mhz = 0;
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            {
                name = (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "";
                if (k?.GetValue("~MHz") is int i && i > 0) mhz = i;
            }

            name = name.Replace("(R)", "").Replace("(TM)", "").Replace("CPU", "").Replace("  ", " ").Trim();
            // 型号串里常自带 "@ 2.60GHz"；我们自己算频率，去掉它免得重复
            name = System.Text.RegularExpressions.Regex.Replace(name, @"@\s*[\d.]+\s*GHz", "").Trim();

            var (cores, threads) = CpuCoreCounts();
            if (threads <= 0) threads = Environment.ProcessorCount;

            var parts = new List<string>();
            if (name.Length > 0) parts.Add(name);
            if (cores > 0) parts.Add($"{cores} 核 / {threads} 线程");
            else if (threads > 0) parts.Add($"{threads} 线程");
            if (mhz > 0) parts.Add((mhz / 1000d).ToString("0.00") + " GHz");
            return string.Join(" · ", parts);
        }
        catch { return ""; }
    }

    /// <summary>用 GetLogicalProcessorInformation 数物理核（Relationship 0 = ProcessorCore）。</summary>
    private static (int cores, int threads) CpuCoreCounts()
    {
        try
        {
            uint len = 0;
            GetLogicalProcessorInformation(IntPtr.Zero, ref len);
            if (len == 0) return (0, 0);

            var ptr = Marshal.AllocHGlobal((int)len);
            try
            {
                if (!GetLogicalProcessorInformation(ptr, ref len)) return (0, 0);
                var size = Marshal.SizeOf<SlpiEntry>();
                if (size <= 0) return (0, 0);
                var count = (int)(len / (uint)size);
                var cores = 0;
                for (var i = 0; i < count; i++)
                {
                    var e = Marshal.PtrToStructure<SlpiEntry>(ptr + i * size);
                    if (e.Relationship == 0) cores++;   // RelationProcessorCore
                }
                return (cores, Environment.ProcessorCount);
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        catch { return (0, 0); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CacheDescriptor
    {
        public byte Level;
        public byte Associativity;
        public ushort LineSize;
        public uint CacheSize;
        public int Type;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct SlpiUnion
    {
        [FieldOffset(0)] public CacheDescriptor Cache;
        [FieldOffset(0)] public uint NodeNumber;
        [FieldOffset(0)] public ulong Reserved0;
        [FieldOffset(8)] public ulong Reserved1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SlpiEntry
    {
        public UIntPtr ProcessorMask;
        public int Relationship;
        public SlpiUnion U;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint length);

    // ── 内存：厂家 + 型号 + 类型 + 频率 + 插槽（SMBIOS Type 17） ──
    private static string MemoryText()
    {
        try
        {
            var modules = MemoryModules();
            var used = modules.Where(m => m.SizeMb > 0).ToList();

            if (used.Count > 0)
            {
                var totalMb = used.Sum(m => m.SizeMb);
                var distinct = used.Select(m => m.SizeMb).Distinct().OrderBy(x => x).ToList();
                var head = distinct.Count == 1 && used.Count > 1
                    ? $"{Mb(distinct[0])} × {used.Count}"
                    : Mb(totalMb);

                var parts = new List<string> { head };

                var type = used.Select(m => m.TypeName).FirstOrDefault(t => t.Length > 0) ?? "";
                var speed = used.Select(m => m.Speed).FirstOrDefault(s => s > 0);
                var ts = new List<string>();
                if (type.Length > 0) ts.Add(type);
                if (speed > 0) ts.Add(speed + " MT/s");
                if (ts.Count > 0) parts.Add(string.Join(" ", ts));

                var withBrand = used.FirstOrDefault(m => m.Manufacturer.Length > 0 || m.PartNumber.Length > 0);
                if (withBrand is not null)
                {
                    var brand = (VendorZh(withBrand.Manufacturer) + " " + withBrand.PartNumber).Trim();
                    if (brand.Length > 0) parts.Add(brand);
                }

                if (modules.Count > 0) parts.Add($"插槽 {used.Count}/{modules.Count}");

                return string.Join(" · ", parts);
            }

            // SMBIOS 解不出来：退回总量（至少容量是对的）
            var mstat = new MemoryStatus();
            if (GlobalMemoryStatusEx(mstat) && mstat.TotalPhys > 0) return Size((long)mstat.TotalPhys);
            return "";
        }
        catch { return ""; }
    }

    private sealed record MemoryModule(long SizeMb, int Speed, string TypeName, string Manufacturer, string PartNumber);

    private static List<MemoryModule> MemoryModules()
    {
        var list = new List<MemoryModule>();
        var table = RawSmbios();
        if (table is null) return list;

        var pos = 8;   // 头 8 字节：4 字节（含主版本）+ 4 字节长度
        while (pos + 4 <= table.Length)
        {
            var type = table[pos];
            var length = table[pos + 1];
            if (length < 4) break;
            if (type == 127) break;   // End-of-table

            if (type == 17 && length >= 0x15 && pos + length <= table.Length)
            {
                var sizeRaw = (ushort)(table[pos + 0x0C] | (table[pos + 0x0D] << 8));
                long sizeMb;
                if ((sizeRaw & 0x8000) != 0) sizeMb = (sizeRaw & 0x7FFF) / 1024;          // 最高位 = KB
                else if (sizeRaw == 0 && length >= 0x20)                                   // Extended Size
                    sizeMb = BitConverter.ToUInt32(table, pos + 0x1C) & 0x7FFFFFFF;
                else sizeMb = sizeRaw;

                var memType = table[pos + 0x12];

                int speed = length >= 0x17 ? (table[pos + 0x15] | (table[pos + 0x16] << 8)) : 0;
                if (speed == 0 && length >= 0x58)
                    speed = (int)(BitConverter.ToUInt32(table, pos + 0x54) & 0x7FFFFFFF);   // Extended Speed

                var manufacturer = length > 0x17 ? SmbiosString(table, pos, length, table[pos + 0x17]) : "";
                var partNumber = length > 0x1A ? SmbiosString(table, pos, length, table[pos + 0x1A]) : "";

                list.Add(new MemoryModule(sizeMb, speed, MemoryTypeName(memType), Clean(manufacturer), Clean(partNumber)));
            }

            // 跳过本结构：先跳格式化区，再跳字符串区（以 00 00 结束）
            pos += length;
            while (pos + 1 < table.Length && !(table[pos] == 0 && table[pos + 1] == 0)) pos++;
            pos += 2;
        }
        return list;
    }

    private static string Clean(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
            if (c >= 0x20 && c < 0x7F) sb.Append(c);
        return sb.ToString().Trim();
    }

    /// <summary>取 SMBIOS 结构字符串区里的第 index 个字符串（1 起）。</summary>
    private static string SmbiosString(byte[] table, int formattedStart, int formattedLen, int index)
    {
        if (index <= 0) return "";
        var pos = formattedStart + formattedLen;
        var current = 1;
        while (pos < table.Length && table[pos] != 0)
        {
            var end = pos;
            while (end < table.Length && table[end] != 0) end++;
            if (current == index) return Encoding.ASCII.GetString(table, pos, end - pos);
            current++;
            pos = end + 1;
        }
        return "";
    }

    /// <summary>SMBIOS 规范 Table 7.18.2（Memory Device）的 Memory Type 取值。</summary>
    private static string MemoryTypeName(byte code) => code switch
    {
        0x03 => "DRAM",
        0x0F => "SDRAM",
        0x11 => "RDRAM",
        0x12 => "DDR",
        0x13 => "DDR2",
        0x14 => "DDR2 FB-DIMM",
        0x18 => "DDR3",
        0x19 => "FBD2",
        0x1A => "DDR4",
        0x1B => "LPDDR",
        0x1C => "LPDDR2",
        0x1D => "LPDDR3",
        0x1E => "LPDDR4",
        0x1F => "逻辑非易失内存",
        0x20 => "HBM",
        0x21 => "HBM2",
        0x22 => "DDR5",
        0x23 => "LPDDR5",
        0x24 => "HBM3",
        0x25 => "LPDDR5X",
        _ => "",
    };

    private static string VendorZh(string v) => v switch
    {
        "Samsung" => "三星",
        "SK Hynix" => "SK 海力士",
        "Hynix" => "海力士",
        "Hynix Semiconductor" => "海力士",
        "Micron" => "美光",
        "Micron Technology" => "美光",
        "Crucial" => "英睿达",
        "Kingston" => "金士顿",
        "Corsair" => "海盗船",
        "ADATA" => "威刚",
        "Nanya" => "南亚",
        "Ramaxel" => "记忆科技",
        "Transcend" => "创见",
        "G.Skill" => "芝奇",
        "Kingbank" => "金百达",
        _ => v,
    };

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(uint signature, uint tableId, IntPtr buffer, uint size);

    private static byte[]? RawSmbios()
    {
        try
        {
            const uint RSMB = 0x52534D42;   // 'RSMB'
            var size = GetSystemFirmwareTable(RSMB, 0, IntPtr.Zero, 0);
            if (size == 0 || size > 8 * 1024 * 1024) return null;
            var buf = new byte[size];
            var handle = GCHandle.Alloc(buf, GCHandleType.Pinned);
            try
            {
                if (GetSystemFirmwareTable(RSMB, 0, handle.AddrOfPinnedObject(), size) == 0) return null;
            }
            finally { handle.Free(); }
            return buf;
        }
        catch { return null; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private class MemoryStatus
    {
        public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
        public uint Load;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus buffer);

    // ── 硬盘：型号（注册表 disk Enum，无需管理员）+ 已用 / 总容量 ──
    private static string DiskText()
    {
        try
        {
            var models = PhysicalDiskModels();

            long total = 0, free = 0;
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    total += d.TotalSize;
                    free += d.TotalFreeSpace;
                }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SystemInfo", "Core/SystemInfo.cs:359", __ex); }
            }
            if (total <= 0) return models.Count > 0 ? string.Join(" + ", models) : "";

            var modelPart = models.Count > 0 ? string.Join(" + ", models.Take(2)) + " · " : "";
            return $"{modelPart}已用 {Size(total - free)} / 共 {Size(total)}";
        }
        catch { return ""; }
    }

    /// <summary>
    /// HKLM\SYSTEM\CurrentControlSet\Services\disk\Enum 里的值形如
    /// <c>SCSI\Disk&amp;Ven_NVMe&amp;Prod_Samsung_SSD_980_PRO_1TB&amp;Rev_...</c>；拆成厂家 + 型号。
    /// </summary>
    private static List<string> PhysicalDiskModels()
    {
        var result = new List<string>();
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\disk\Enum");
            if (k is null) return result;
            foreach (var name in k.GetValueNames().Where(n => n.All(char.IsDigit)).OrderBy(n => n.Length).ThenBy(n => n))
            {
                var raw = k.GetValue(name) as string;
                if (Blank(raw)) continue;

                var ven = Token(raw!, "Ven_");
                var prod = Token(raw!, "Prod_");
                var bus = new[] { "NVMe", "ATA", "SCSI", "USB", "SATA", "RAID", "Virtual", "Msft" };
                string model;
                if (bus.Contains(ven, StringComparer.OrdinalIgnoreCase) || ven.Length == 0)
                    model = prod;
                else
                    model = (ven + " " + prod).Trim();

                if (model.Length > 0 && !result.Contains(model)) result.Add(model);
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SystemInfo", "Core/SystemInfo.cs:397", __ex); }
        return result;
    }

    private static string Token(string s, string marker)
    {
        var i = s.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (i < 0) return "";
        i += marker.Length;
        var e = s.IndexOfAny(new[] { '&', '\\' }, i);
        var v = e < 0 ? s.Substring(i) : s.Substring(i, e - i);
        return v.Replace('_', ' ').Trim();
    }

    // ── 触摸：最大触控点数 ────────────────────────────────────
    private static string TouchText()
    {
        try
        {
            var n = GetSystemMetrics(95);   // SM_MAXIMUMTOUCHES
            return n > 0 ? $"{n} 点触控" : "不支持触控";
        }
        catch { return ""; }
    }

    // ── 显卡 ────────────────────────────────────────────────────
    //
    // ⛔⛔ 2026-10-21 修：**不能只看注册表 Class\{4d36e968...}**。
    //    那里每个子键是一个"装过的显示适配器驱动"，**卸载后仍会留下残骸** ——
    //    用户反馈：实际是 Radeon R7 430 / 2 GB，我们却读成「RTX 3060 ｜ Radeon 520」和 12 GB
    //    （那台机器以前装过 3060，驱动残留还在注册表里，而 VramText 又取了所有子键的**最大值**）。
    //    现在先用 WMI `Win32_VideoController` 拿到**当前真实存在**的适配器，再据此筛选。
    private static List<(string Name, string Pnp)> RealAdapters()
    {
        var list = new List<(string, string)>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, PNPDeviceID, ConfigManagerErrorCode FROM Win32_VideoController");

            foreach (ManagementObject item in searcher.Get())
            {
                using var _ = item;

                var name = (item["Name"] as string)?.Trim() ?? "";
                if (Blank(name)) continue;

                // 有故障码的设备（掉驱动、被禁用）不算
                var error = item["ConfigManagerErrorCode"] is uint code ? code : 0u;
                if (error != 0) continue;

                if (IsVirtualAdapter(name)) continue;
                if (name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Contains("Basic Render", StringComparison.OrdinalIgnoreCase)) continue;

                var pnp = (item["PNPDeviceID"] as string)?.Trim() ?? "";
                list.Add((name, pnp));
            }
        }
        catch { /* WMI 不可用时退回注册表（见下） */ }

        return list;
    }

    private static string GpuText()
    {
        try
        {
            var real = RealAdapters();
            if (real.Count > 0)
                return string.Join(" ｜ ", real.Select(r => r.Name).Distinct().Take(2));

            // 兜底：WMI 不可用（极少数精简系统）时才回退注册表
            using var cls = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls is null) return "";

            var names = new List<string>();
            foreach (var sub in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)).OrderBy(n => n))
            {
                using var k = cls.OpenSubKey(sub);
                var d = (k?.GetValue("DriverDesc") as string)?.Trim();
                if (!Blank(d) && !names.Contains(d!)) names.Add(d!);
            }

            var filtered = names.Where(n => !IsVirtualAdapter(n)).ToList();
            return string.Join(" ｜ ", (filtered.Count > 0 ? filtered : names).Take(2));
        }
        catch { return ""; }
    }

    private static bool IsVirtualAdapter(string name) =>
        name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Mirror", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Remote", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Parsec", StringComparison.OrdinalIgnoreCase);

    // ── 显存 ────────────────────────────────────────────────────
    //
    // ⛔ 只统计**真实适配器对应**的子键。以前遍历所有子键取最大值，
    //    结果被卸载显卡的残留记录带偏（12 GB 的 3060 盖住了实际的 2 GB）。
    // ⚠️ AdapterRAM（WMI）是 uint32，>4 GB 会溢出，所以显存一律走注册表的 qwMemorySize。
    private static string VramText()
    {
        try
        {
            var real = RealAdapters().Select(a => a.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            using var cls = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls is null) return "";

            long best = 0;

            foreach (var sub in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
            {
                using var k = cls.OpenSubKey(sub);
                if (k is null) continue;

                // 没有 WMI 结果时（real 为空）退化成"全部子键"，至少还有个数
                var desc = (k.GetValue("DriverDesc") as string)?.Trim();
                if (real.Count > 0 && (desc is null || !real.Contains(desc))) continue;

                long v = k.GetValue("HardwareInformation.qwMemorySize") switch
                {
                    long l => l,
                    int i => (uint)i,
                    _ => 0,
                };

                if (v <= 0 && k.GetValue("HardwareInformation.MemorySize") is byte[] b && b.Length >= 4)
                    v = BitConverter.ToUInt32(b, 0);

                if (v > best) best = v;
            }

            return best > 0 ? Size(best) : "";
        }
        catch { return ""; }
    }

    // ── 显示器：厂家 + 型号 + 分辨率 + 刷新率 ──────────────────
    private static string MonitorText()
    {
        try
        {
            var name = MonitorModel();

            var devName = PrimaryDisplayName();
            var dm = new DevMode { dmSize = (ushort)Marshal.SizeOf<DevMode>() };
            if (devName.Length == 0 || !EnumDisplaySettings(devName, -1, ref dm))
                return name;

            var parts = new List<string>();
            if (name.Length > 0) parts.Add(name);
            if (dm.dmPelsWidth > 0 && dm.dmPelsHeight > 0) parts.Add($"{dm.dmPelsWidth} × {dm.dmPelsHeight}");
            if (dm.dmDisplayFrequency > 1) parts.Add(dm.dmDisplayFrequency + " Hz");
            return string.Join(" · ", parts);
        }
        catch { return ""; }
    }

    private static string PrimaryDisplayName()
    {
        var dd = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref dd, 0); i++)
        {
            const int attachedToDesktop = 0x00000001, primaryDevice = 0x00000004;
            if ((dd.StateFlags & attachedToDesktop) != 0 && (dd.StateFlags & primaryDevice) != 0)
                return dd.DeviceName ?? "";
            dd = new DisplayDevice { cb = Marshal.SizeOf<DisplayDevice>() };
        }
        return @"\\.\DISPLAY1";
    }

    /// <summary>从注册表里第一个有效 EDID 拿「厂家简称 + 型号」。</summary>
    private static string MonitorModel()
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\DISPLAY");
            if (root is null) return "";
            foreach (var mfg in root.GetSubKeyNames())
            {
                using var mk = root.OpenSubKey(mfg);
                if (mk is null) continue;
                foreach (var inst in mk.GetSubKeyNames())
                {
                    using var ik = mk.OpenSubKey(inst + @"\Device Parameters");
                    if (ik?.GetValue("EDID") is not byte[] edid || edid.Length < 128) continue;

                    var vendor = EdidVendor(edid);
                    var model = EdidModel(edid);
                    if (model.Length == 0) model = mfg;   // 退回注册表键名（如 DEL4098）

                    var text = (vendor + " " + model).Trim();
                    if (text.Length > 0) return text;
                }
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SystemInfo", "Core/SystemInfo.cs:602", __ex); }
        return "";
    }

    private static readonly Dictionary<string, string> MonitorVendorZh = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DEL"] = "Dell", ["AUS"] = "ASUS", ["SAM"] = "Samsung", ["ACR"] = "Acer",
        ["LEN"] = "Lenovo", ["HPN"] = "HP", ["HWP"] = "HP", ["GSM"] = "LG",
        ["BNQ"] = "BenQ", ["MSI"] = "MSI", ["PHL"] = "Philips", ["VSC"] = "ViewSonic",
        ["HKC"] = "HKC", ["AOC"] = "AOC", ["CMN"] = "京东方", ["BOE"] = "京东方",
        ["AUO"] = "友达光电", ["INL"] = "InnoLux", ["SDC"] = "三星显示", ["LGD"] = "LG Display",
        ["CSO"] = "华星光电", ["HEC"] = "HEC", ["SHP"] = "夏普",
    };

    private static string EdidVendor(byte[] edid)
    {
        var v = (edid[8] << 8) | edid[9];
        var c1 = (char)(((v >> 10) & 0x1F) + 'A' - 1);
        var c2 = (char)(((v >> 5) & 0x1F) + 'A' - 1);
        var c3 = (char)((v & 0x1F) + 'A' - 1);
        var code = new string(new[] { c1, c2, c3 });
        return MonitorVendorZh.TryGetValue(code, out var zh) ? zh : code;
    }

    private static string EdidModel(byte[] edid)
    {
        foreach (var off in new[] { 54, 72, 90, 108 })
        {
            if (off + 18 > edid.Length) continue;
            if (edid[off] != 0 || edid[off + 1] != 0 || edid[off + 3] != 0xFC) continue;
            var sb = new StringBuilder();
            for (var i = off + 5; i < off + 18; i++)
            {
                if (edid[i] == 0x0A) break;
                if (edid[i] >= 0x20 && edid[i] < 0x7F) sb.Append((char)edid[i]);
            }
            var s = sb.ToString().Trim();
            if (s.Length > 0) return s;
        }
        return "";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DisplayDevice
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType;
        public uint dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DisplayDevice lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DevMode lpDevMode);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    // ══════════════════════════ 系统信息 ══════════════════════════

    // ── 反馈中心「本机信息」要的三样（2026-09-30 Nick 指定）：型号 / 版本名 / 具体内部版本号 ──

    /// <summary>
    /// 处理器**型号**：只要型号串，不带核数、不带频率（如「13th Gen Intel(R) Core(TM) i7-13700H」）。
    /// 与首页那张「处理器」行刻意不同 —— 反馈正文里维护者要看的是"什么型号"，不是"几核几线程"。
    /// </summary>
    public static string CpuModel()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var name = (k?.GetValue("ProcessorNameString") as string)?.Trim() ?? "";
            // 型号串常自带 "@ 2.60GHz"，删掉 —— 那是当前频率，跟型号无关
            name = System.Text.RegularExpressions.Regex.Replace(name, @"\s*@\s*[\d.]+\s*GHz", "").Trim();
            // Intel 的串尾巴上多半还挂一个 " CPU"（"…i7-9750H CPU"）—— 反馈正文里是噪声，去掉。
            // ⚠️ 只删**结尾**那个，别全局替换：Xeon 的正式型号是 "Xeon(R) CPU E5-2670 v2"，
            //    全局替换会把型号本身改掉。
            name = System.Text.RegularExpressions.Regex.Replace(name, @"\s+CPU$", "",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            return name;
        }
        catch { return ""; }
    }

    /// <summary>操作系统的完整显示名（如「Windows 11 专业版 25H2」）—— 反馈正文里用。</summary>
    public static string OsDisplay() => OsNameText();

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    /// <summary>
    /// 一行「显示器 / DPI」摘要（2026-10-11 加，日志横幅用）。
    ///
    /// ⚠️ 为什么要它：界面"错位 / 被截断 / 缩放发虚"这类问题**十有八九跟 DPI 和显示器数有关**，
    ///    而这两个数用户从来不主动说 —— 每次启动自己记一行，出问题时就不用再问一遍。
    /// </summary>
    public static string DisplaySummary()
    {
        try
        {
            var monitors = GetSystemMetrics(80);   // SM_CMONITORS：当前接了几台
            var w = GetSystemMetrics(0);           // SM_CXSCREEN
            var h = GetSystemMetrics(1);           // SM_CYSCREEN
            var dpi = GetDpiForSystem();
            var scale = dpi > 0 ? dpi * 100 / 96 : 0;
            return $"{monitors} 台／{w}x{h}／缩放 {scale}%";
        }
        catch { return "—"; }
    }

    /// <summary>
    /// **具体**的内部版本号：<c>CurrentBuildNumber</c> + <c>UBR</c>（如 <c>26220.1234</c>）。
    /// ⚠️ 只给 <c>CurrentBuildNumber</c>（26220）是不够的 —— 同一个 build 上装没装某个累积更新
    ///    就靠 UBR 区分，排查"打了某补丁之后才出问题"时缺了它根本对不上。
    /// </summary>
    public static string OsBuildEx()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = (k?.GetValue("CurrentBuildNumber") as string)?.Trim() ?? "";
            if (build.Length == 0) return "";

            // UBR 是 REG_DWORD；个别阉割系统上可能读不到，那就只给 build
            var ubr = (k?.GetValue("UBR"))?.ToString()?.Trim() ?? "";
            return ubr.Length > 0 ? $"{build}.{ubr}" : build;
        }
        catch { return ""; }
    }

    private static int? _osBuild;

    /// <summary>
    /// 系统 build 号（22000 是 Win11 的门槛）。读不到就给 0（= 当 Win10 处理）。
    ///
    /// ⛔⛔ 别用 <c>Environment.OSVersion.Version.Build</c> 判 Win11：.NET 5+ 上它返回的是
    ///    **按应用清单声明支持的那个最高版本** —— 清单里没写 Win10/Win11 的 supportedOS，
    ///    它就一直报 6.2（build 9200），判 Win11 会**恒为 false**，而且在本机根本试不出来
    ///    （Win11 上跑也是 9200，看着"没启用"还以为是别的问题）。
    ///    这里读注册表 <c>CurrentBuildNumber</c>（跟 <see cref="OsBuildEx"/> 同源），不受清单影响。
    /// </summary>
    public static int OsBuild()
    {
        if (_osBuild.HasValue) return _osBuild.Value;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var s = (k?.GetValue("CurrentBuildNumber") as string)?.Trim() ?? "";
            _osBuild = int.TryParse(s, out var b) ? b : 0;
        }
        catch { _osBuild = 0; }
        return _osBuild.Value;
    }

    /// <summary>
    /// Win11 及以上（build ≥ 22000）。认不出（读到 0）时**保守按 Win10 算** ——
    /// 走"自己给窗口裁圆角"那条路，最坏也只是圆角来源和 DWM 重复一次，不会缺圆角。
    /// </summary>
    public static bool IsWin11 => OsBuild() >= 22000;

    // ── 操作系统：名称 + 大版本号（如 Windows 11 专业版 24H2） ──
    private static string OsNameText()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var product = (k?.GetValue("ProductName") as string)?.Trim() ?? "Windows";
            var build = k?.GetValue("CurrentBuildNumber") as string ?? "";
            var display = (k?.GetValue("DisplayVersion") as string)?.Trim()
                          ?? (k?.GetValue("ReleaseId") as string)?.Trim() ?? "";
            var editionId = (k?.GetValue("EditionID") as string)?.Trim() ?? "";

            // 注册表里 Win11 的 ProductName 仍写 Windows 10，按 build 纠正
            var win = int.TryParse(build, out var b) && b >= 22000 ? "Windows 11" : "Windows 10";

            var edition = EditionZh(editionId);
            if (edition.Length == 0)   // 认不出 EditionID：退回 ProductName 去掉 "Windows xx" 的部分
                edition = product.Replace("Windows 10", "").Replace("Windows 11", "").Trim();

            return $"{win} {edition} {display}".Trim();
        }
        catch { return ""; }
    }

    /// <summary>ProductName 在本机可能是英文，按 EditionID 换成中文版名。</summary>
    private static string EditionZh(string id) => id switch
    {
        "Professional" => "专业版",
        "ProfessionalN" => "专业版 N",
        "Core" => "家庭版",
        "CoreN" => "家庭版 N",
        "CoreSingleLanguage" => "家庭单语言版",
        "CoreCountrySpecific" => "家庭中文版",
        "Enterprise" => "企业版",
        "EnterpriseN" => "企业版 N",
        "EnterpriseS" => "企业版 LTSC",
        "EnterpriseSN" => "企业版 LTSC N",
        "Education" => "教育版",
        "EducationN" => "教育版 N",
        "ProfessionalEducation" => "专业教育版",
        "ProfessionalWorkstation" => "专业工作站版",
        "ProfessionalWorkstationN" => "专业工作站版 N",
        "IoTEnterprise" => "IoT 企业版",
        "IoTEnterpriseS" => "IoT 企业版 LTSC",
        "Starter" => "入门版",
        _ => "",
    };

    // ── 操作系统版本：10.0.26100.4188（64 位） ─────────────────
    private static string OsVersionText()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var major = k?.GetValue("CurrentMajorVersionNumber")?.ToString() ?? "10";
            var minor = k?.GetValue("CurrentMinorVersionNumber")?.ToString() ?? "0";
            var build = k?.GetValue("CurrentBuildNumber") as string ?? "";
            var ubr = k?.GetValue("UBR")?.ToString() ?? "";
            var version = $"{major}.{minor}.{build}";
            if (ubr.Length > 0) version += "." + ubr;
            var bits = Environment.Is64BitOperatingSystem ? "64 位" : "32 位";
            return $"{version}（{bits}）";
        }
        catch { return ""; }
    }

    // ── 安装日期 ─────────────────────────────────────────────
    private static string InstallDateText()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (k?.GetValue("InstallDate") is int secs && secs > 0)
                return DateTimeOffset.FromUnixTimeSeconds(secs).ToLocalTime().ToString("yyyy-MM-dd");
            if (k?.GetValue("InstallTime") is long ft && ft > 0)
                return DateTime.FromFileTime(ft).ToString("yyyy-MM-dd");
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SystemInfo", "Core/SystemInfo.cs:859", __ex); }
        return "";
    }

    // ── 虚拟内存 / 分页文件 ───────────────────────────────────
    // Windows 口径：虚拟内存总量 = 物理内存 + 分页文件（＝提交上限 CommitLimit）。
    private static string PageFileText()
    {
        try
        {
            if (!GetPerformanceInfo(out var pi, (uint)Marshal.SizeOf<PerformanceInformation>())) return "";
            var page = (long)pi.PageSize;
            if (page <= 0) return "";

            var limitBytes = (long)pi.CommitLimit * page;                  // 虚拟内存总量
            var pageFileBytes = ((long)pi.CommitLimit - (long)pi.PhysicalTotal) * page;   // 分页文件大小

            var parts = new List<string> { $"共 {Size(limitBytes)}" };
            parts.Add(pageFileBytes > 0 ? $"分页文件 {Size(pageFileBytes)}" : "分页文件 未启用");
            return string.Join(" · ", parts);
        }
        catch { return ""; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformation
    {
        public uint cb;
        public UIntPtr CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable;
        public UIntPtr SystemCache, KernelTotal, KernelPaged, KernelNonPaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetPerformanceInfo(out PerformanceInformation info, uint size);

    // ── 虚拟化是否开启 ────────────────────────────────────────
    // 注意：Hyper-V / VBS 跑起来后，固件层的虚拟化位会被监控程序挡住
    // （此时 IsProcessorFeaturePresent(PF_VIRT_FIRMWARE_ENABLED) 与 WMI 的
    //  VirtualizationFirmwareEnabled 都会报 false，但机器实际是开着的，
    //  任务管理器也会显示「已启用」）→ 所以要再把「监控程序在跑」当作已启用。
    private static string VirtualizationText()
    {
        try
        {
            if (IsProcessorFeaturePresent(21)) return "已启用";                     // PF_VIRT_FIRMWARE_ENABLED
            if (VbsEnabled() || HypervisorServicePresent()) return "已启用（Hyper-V 运行中）";
            return "未启用";
        }
        catch { return ""; }
    }

    private static bool VbsEnabled()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceGuard");
            if (k is null) return false;
            if (k.GetValue("EnableVirtualizationBasedSecurity") is int v && v == 1) return true;

            using var s = k.OpenSubKey(@"Scenarios\HypervisorEnforcedCodeIntegrity");
            return s?.GetValue("Enabled") is int e && e == 1;
        }
        catch { return false; }
    }

    /// <summary>Hyper-V 监控程序在跑时，VMBus / 虚拟化平台驱动是存在的。</summary>
    private static bool HypervisorServicePresent()
    {
        try
        {
            foreach (var name in new[] { "VMBus", "vmbusr", "HvHost" })
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
                if (k is not null) return true;
            }
        }
        catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("SystemInfo", "Core/SystemInfo.cs:936", __ex); }
        return false;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessorFeaturePresent(uint feature);

    // ── DirectX 版本 ─────────────────────────────────────────
    private static string DirectXText()
    {
        try
        {
            var dir = Environment.SystemDirectory;
            if (File.Exists(Path.Combine(dir, "d3d12.dll")) || File.Exists(Path.Combine(dir, "d3d12core.dll")))
                return "DirectX 12";
            if (File.Exists(Path.Combine(dir, "d3d11.dll")))
                return "DirectX 11";

            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\DirectX");
            var v = (k?.GetValue("Version") as string)?.Trim();
            return Blank(v) ? "" : "DirectX " + v;
        }
        catch { return ""; }
    }

    // ── 数值格式化 ────────────────────────────────────────────
    private static string Mb(long mb) => mb >= 1024 ? (mb / 1024d).ToString("0.#") + " GB" : mb + " MB";

    private static string Size(long bytes)
    {
        const double gb = 1024d * 1024d * 1024d;
        var g = bytes / gb;
        return g >= 1000 ? (g / 1024d).ToString("0.##") + " TB" : g.ToString("0.#") + " GB";
    }
}
