using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ClassSoftwareHub.Desktop.Services.Usb;

/// <summary>
/// USB 存储设备的枚举与安全弹出。
///
/// <para>
/// 枚举不只看「可移动磁盘」：不少 U 盘 / 移动硬盘经 USB-SATA 桥接后会被系统标成固定磁盘，
/// 所以这里按物理盘的 <c>BusType == BusTypeUsb</c> 认设备，再把盘符映射回去。
/// </para>
/// <para>
/// 弹出两条路：先走卷级（加锁 → 禁止介质移除 → 弹出介质，U 盘最常见），
/// 不行再走 PnP（<c>CM_Request_Device_Eject</c>，对移动硬盘有效，与系统托盘「安全删除硬件」同一条路）。
/// </para>
/// </summary>
public static class UsbDeviceService
{
    private const int BusTypeUsb = 7;
    private const uint CrSuccess = 0;
    private const uint CrRemoveVetoed = 23;
    private const uint CrAccessDenied = 51;

    /// <summary>列出当前接入的、有盘符可见的 USB 存储设备（按盘符排序）。</summary>
    public static List<UsbDevice> Enumerate()
    {
        var result = new List<UsbDevice>();
        var volumesByDisk = MapVolumesByDisk();
        if (volumesByDisk.Count == 0) return result;

        var guid = UsbNative.GUID_DEVINTERFACE_DISK;
        var hdev = UsbNative.SetupDiGetClassDevs(ref guid, null, IntPtr.Zero,
            UsbNative.DIGCF_PRESENT | UsbNative.DIGCF_DEVICEINTERFACE);
        if (hdev == UsbNative.INVALID_HANDLE_VALUE || hdev == IntPtr.Zero) return result;

        try
        {
            for (uint index = 0; ; index++)
            {
                var did = new UsbNative.SP_DEVICE_INTERFACE_DATA
                {
                    cbSize = Marshal.SizeOf<UsbNative.SP_DEVICE_INTERFACE_DATA>(),
                };
                if (!UsbNative.SetupDiEnumDeviceInterfaces(hdev, IntPtr.Zero, ref guid, index, ref did))
                    break;

                var devInfo = new UsbNative.SP_DEVINFO_DATA
                {
                    cbSize = Marshal.SizeOf<UsbNative.SP_DEVINFO_DATA>(),
                };
                var path = GetInterfacePath(hdev, ref did, ref devInfo);
                if (string.IsNullOrEmpty(path)) continue;

                var handle = UsbNative.CreateFile(path, 0,
                    UsbNative.FILE_SHARE_READ | UsbNative.FILE_SHARE_WRITE,
                    IntPtr.Zero, UsbNative.OPEN_EXISTING, 0, IntPtr.Zero);
                if (handle == UsbNative.INVALID_HANDLE_VALUE) continue;

                try
                {
                    var (busType, vendor, product) = QueryDescriptor(handle);
                    if (busType != BusTypeUsb) continue;

                    if (!TryGetDeviceNumber(handle, out var diskNumber)) continue;
                    if (!volumesByDisk.TryGetValue((int)diskNumber, out var volumes) || volumes.Count == 0) continue;
                    if (result.Any(d => d.DiskNumber == (int)diskNumber)) continue;

                    var name = ComposeName(vendor, product, volumes);
                    result.Add(new UsbDevice
                    {
                        DiskNumber = (int)diskNumber,
                        DevInst = devInfo.DevInst,
                        InstanceId = GetInstanceId(devInfo.DevInst),
                        Name = name,
                        Volumes = volumes,
                    });
                }
                finally
                {
                    UsbNative.CloseHandle(handle);
                }
            }
        }
        finally
        {
            UsbNative.SetupDiDestroyDeviceInfoList(hdev);
        }

        result.Sort((a, b) =>
        {
            var la = a.Volumes.Count > 0 ? a.Volumes[0].Letter : '\0';
            var lb = b.Volumes.Count > 0 ? b.Volumes[0].Letter : '\0';
            return la.CompareTo(lb);
        });
        return result;
    }

    /// <summary>在给定盘符里找第一个 USB 设备（插入事件用）。</summary>
    public static UsbDevice? FindByRoot(IReadOnlyList<string> roots)
    {
        var wanted = new HashSet<char>(
            roots.Where(r => r.Length > 0).Select(r => char.ToUpperInvariant(r[0])));
        if (wanted.Count == 0) return null;

        foreach (var device in Enumerate())
        {
            if (device.Volumes.Any(v => wanted.Contains(char.ToUpperInvariant(v.Letter))))
                return device;
        }
        return null;
    }

    /// <summary>安全弹出整台设备。调用方应放在后台线程（内部有重试等待）。</summary>
    public static UsbEjectResult Eject(UsbDevice device)
    {
        var errors = new List<string>();
        var handles = new List<IntPtr>();
        var lockFailed = false;
        var accessDenied = false;
        var allMediaEjected = true;
        var anyVolumeOpened = false;

        try
        {
            foreach (var volume in device.Volumes)
            {
                var volumePath = "\\\\.\\" + volume.Letter + ":";
                var handle = UsbNative.CreateFile(volumePath,
                    UsbNative.GENERIC_READ | UsbNative.GENERIC_WRITE,
                    UsbNative.FILE_SHARE_READ | UsbNative.FILE_SHARE_WRITE | UsbNative.FILE_SHARE_DELETE,
                    IntPtr.Zero, UsbNative.OPEN_EXISTING, 0, IntPtr.Zero);

                if (handle == UsbNative.INVALID_HANDLE_VALUE)
                {
                    var openError = Marshal.GetLastWin32Error();
                    allMediaEjected = false;
                    if (openError == UsbNative.ERROR_ACCESS_DENIED)
                    {
                        accessDenied = true;
                        lockFailed = true;
                    }
                    else if (openError is 2 or 3)
                    {
                        // 卷已经不在了（设备被拔掉或刚弹过）：这一卷跳过
                        continue;
                    }
                    else
                    {
                        lockFailed = true;
                        errors.Add($"{volume.Letter}: 打开卷失败（{openError}）");
                    }
                    continue;
                }

                handles.Add(handle);
                anyVolumeOpened = true;

                if (!LockVolumeWithRetry(handle, out var lockError))
                {
                    lockFailed = true;
                    allMediaEjected = false;
                    if (lockError == UsbNative.ERROR_ACCESS_DENIED) accessDenied = true;
                    errors.Add($"{volume.Letter}: 加锁失败（{lockError}）");
                    continue;
                }

                var prevent = new byte[1] { 1 };
                UsbNative.DeviceIoControl(handle, UsbNative.IOCTL_STORAGE_MEDIA_REMOVAL,
                    prevent, prevent.Length, null, 0, out _, IntPtr.Zero);

                if (!UsbNative.DeviceIoControl(handle, UsbNative.IOCTL_STORAGE_EJECT_MEDIA,
                        null, 0, null, 0, out _, IntPtr.Zero))
                {
                    var ejectError = Marshal.GetLastWin32Error();
                    allMediaEjected = false;
                    if (ejectError == UsbNative.ERROR_ACCESS_DENIED) accessDenied = true;
                    errors.Add($"{volume.Letter}: 弹出介质失败（{ejectError}）");
                }
            }
        }
        finally
        {
            foreach (var handle in handles) UsbNative.CloseHandle(handle);
        }

        if (lockFailed)
        {
            var occupants = UsbOccupancy.Find(device);
            if (accessDenied && occupants.Count == 0)
            {
                return new UsbEjectResult
                {
                    Status = UsbEjectStatus.AccessDenied,
                    Message = "系统拒绝了弹出操作。请以管理员身份重新打开本应用后再试。",
                    Occupants = occupants,
                    Technical = string.Join("；", errors),
                };
            }

            return new UsbEjectResult
            {
                Status = UsbEjectStatus.Occupied,
                Message = "设备正在被使用，暂时无法弹出。",
                Occupants = occupants,
                Technical = string.Join("；", errors),
            };
        }

        if (allMediaEjected && anyVolumeOpened)
        {
            return new UsbEjectResult
            {
                Status = UsbEjectStatus.Success,
                Message = "已安全弹出，可以拔下设备。",
            };
        }

        return EjectViaPnp(device, errors);
    }

    /// <summary>
    /// 卷级弹出不行时走 PnP：对 U 盘对应的 USB 设备节点发移除请求，
    /// 与系统托盘「安全删除硬件」同一条路径，对移动硬盘、USB-SATA 桥接盘同样有效。
    /// </summary>
    private static UsbEjectResult EjectViaPnp(UsbDevice device, List<string> errors)
    {
        var target = FindUsbTarget(device);
        var vetoName = new StringBuilder(256);
        var cr = (uint)UsbNative.CM_Request_Device_Eject(target, out var vetoType, vetoName, vetoName.Capacity, 0);

        if (cr == CrSuccess)
        {
            return new UsbEjectResult
            {
                Status = UsbEjectStatus.Success,
                Message = "已安全弹出，可以拔下设备。",
            };
        }

        if (cr == CrAccessDenied)
        {
            return new UsbEjectResult
            {
                Status = UsbEjectStatus.AccessDenied,
                Message = "系统拒绝了弹出操作。请以管理员身份重新打开本应用后再试。",
                Technical = "CM_Request_Device_Eject 返回访问被拒绝",
            };
        }

        var veto = vetoName.ToString();
        var technical = string.Join("；", errors);
        if (technical.Length > 0) technical += "；";
        technical += $"CM_Request_Device_Eject={cr} vetoType={vetoType} veto={veto}";

        if (cr == CrRemoveVetoed)
        {
            var occupants = UsbOccupancy.Find(device);
            if (veto.Length > 0 && occupants.All(o => !o.Display.Contains(veto, StringComparison.OrdinalIgnoreCase)))
            {
                occupants.Add(new UsbOccupant { Display = veto });
            }
            return new UsbEjectResult
            {
                Status = UsbEjectStatus.Occupied,
                Message = "设备正在被使用，暂时无法弹出。",
                Occupants = occupants,
                Technical = technical,
            };
        }

        if (cr == 13 || cr == 36) // CR_NO_SUCH_DEVINST / CR_DEVICE_NOT_THERE
        {
            return new UsbEjectResult
            {
                Status = UsbEjectStatus.Success,
                Message = "设备已经移除，可以拔下。",
            };
        }

        return new UsbEjectResult
        {
            Status = UsbEjectStatus.Failed,
            Message = "系统未能弹出这台设备。",
            Technical = technical,
        };
    }

    /// <summary>从磁盘设备节点往上找到它所属的 USB 设备节点（如 USB\VID_XXXX...）。</summary>
    private static uint FindUsbTarget(UsbDevice device)
    {
        var current = device.DevInst;
        for (var depth = 0; depth < 8; depth++)
        {
            var id = GetInstanceId(current);
            if (id.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase)
                && !id.StartsWith("USB\\ROOT_HUB", StringComparison.OrdinalIgnoreCase))
            {
                return current;
            }

            if (UsbNative.CM_Get_Parent(out var parent, current, 0) != 0 || parent == 0) break;
            current = parent;
        }
        return device.DevInst;
    }

    private static bool LockVolumeWithRetry(IntPtr handle, out int lastError)
    {
        lastError = 0;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            if (UsbNative.DeviceIoControl(handle, UsbNative.FSCTL_LOCK_VOLUME,
                    null, 0, null, 0, out _, IntPtr.Zero))
                return true;

            lastError = Marshal.GetLastWin32Error();
            if (attempt < 7) Thread.Sleep(200);
        }

        // ⛔ 不要在这里「强行卸载卷再锁」：没锁上就 DISMOUNT，会把别人正开着的文件句柄一起打断，
        //    有数据丢失风险。锁不上交给 PnP 路径判断占用 / 提示用户关闭即可。
        return false;
    }

    // ── 枚举辅助 ─────────────────────────────────────────────────

    private static Dictionary<int, List<UsbVolume>> MapVolumesByDisk()
    {
        var map = new Dictionary<int, List<UsbVolume>>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                if (drive.DriveType is not (DriveType.Removable or DriveType.Fixed)) continue;
                if (drive.Name.Length < 2 || drive.Name[1] != ':') continue;

                var letter = char.ToUpperInvariant(drive.Name[0]);
                var path = "\\\\.\\" + letter + ":";
                var handle = UsbNative.CreateFile(path, 0,
                    UsbNative.FILE_SHARE_READ | UsbNative.FILE_SHARE_WRITE,
                    IntPtr.Zero, UsbNative.OPEN_EXISTING, 0, IntPtr.Zero);
                if (handle == UsbNative.INVALID_HANDLE_VALUE) continue;

                try
                {
                    var buffer = new byte[1024];
                    if (!UsbNative.DeviceIoControl(handle, UsbNative.IOCTL_VOLUME_GET_VOLUME_DISK_EXTENTS,
                            null, 0, buffer, buffer.Length, out var returned, IntPtr.Zero)
                        || returned < 8)
                        continue;

                    var count = BitConverter.ToUInt32(buffer, 0);
                    var added = new HashSet<int>();
                    for (var i = 0; i < count; i++)
                    {
                        var offset = 8 + i * 24;
                        if (offset + 4 > returned) break;
                        var disk = BitConverter.ToInt32(buffer, offset);
                        if (!added.Add(disk)) continue;

                        string label;
                        try { label = drive.VolumeLabel ?? ""; } catch { label = ""; }

                        if (!map.TryGetValue(disk, out var list))
                        {
                            list = new List<UsbVolume>();
                            map[disk] = list;
                        }

                        list.Add(new UsbVolume
                        {
                            RootPath = drive.Name,
                            Letter = letter,
                            Label = label,
                            TotalBytes = SafeTotal(drive),
                            FreeBytes = SafeFree(drive),
                        });
                    }
                }
                finally
                {
                    UsbNative.CloseHandle(handle);
                }
            }
            catch
            {
                // 单个卷读不到不影响其他设备
            }
        }
        return map;
    }

    private static long SafeTotal(DriveInfo drive)
    {
        try { return drive.TotalSize; } catch { return 0; }
    }

    private static long SafeFree(DriveInfo drive)
    {
        try { return drive.AvailableFreeSpace; } catch { return 0; }
    }

    private static string? GetInterfacePath(IntPtr hdev, ref UsbNative.SP_DEVICE_INTERFACE_DATA did,
        ref UsbNative.SP_DEVINFO_DATA devInfo)
    {
        UsbNative.SetupDiGetDeviceInterfaceDetail(hdev, ref did, IntPtr.Zero, 0, out var required, ref devInfo);
        if (required <= 0) return null;

        var buffer = IntPtr.Zero;
        try
        {
            buffer = Marshal.AllocHGlobal(required);
            // SP_DEVICE_INTERFACE_DETAIL_DATA_W 的 cbSize：x64 = 8，x86 = 6
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!UsbNative.SetupDiGetDeviceInterfaceDetail(hdev, ref did, buffer, required, out _, ref devInfo))
                return null;
            return Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
        }
    }

    private static (int BusType, string Vendor, string Product) QueryDescriptor(IntPtr handle)
    {
        var query = new byte[12]; // STORAGE_PROPERTY_QUERY：PropertyId=0（设备描述），QueryType=0
        var buffer = new byte[1024];
        if (!UsbNative.DeviceIoControl(handle, UsbNative.IOCTL_STORAGE_QUERY_PROPERTY,
                query, query.Length, buffer, buffer.Length, out var returned, IntPtr.Zero)
            || returned < 36)
            return (0, "", "");

        var busType = BitConverter.ToInt32(buffer, 28);
        var vendorOffset = BitConverter.ToUInt32(buffer, 12);
        var productOffset = BitConverter.ToUInt32(buffer, 16);
        return (busType, ReadAnsiZ(buffer, vendorOffset), ReadAnsiZ(buffer, productOffset));
    }

    private static string ReadAnsiZ(byte[] buffer, uint offset)
    {
        if (offset == 0 || offset >= buffer.Length) return "";
        var end = (int)offset;
        while (end < buffer.Length && buffer[end] != 0) end++;
        return Encoding.ASCII.GetString(buffer, (int)offset, end - (int)offset).Trim();
    }

    private static bool TryGetDeviceNumber(IntPtr handle, out uint diskNumber)
    {
        diskNumber = 0;
        var buffer = new byte[16];
        if (!UsbNative.DeviceIoControl(handle, UsbNative.IOCTL_STORAGE_GET_DEVICE_NUMBER,
                null, 0, buffer, buffer.Length, out var returned, IntPtr.Zero)
            || returned < 12)
            return false;

        diskNumber = BitConverter.ToUInt32(buffer, 4);
        return true;
    }

    private static string GetInstanceId(uint devInst)
    {
        var sb = new StringBuilder(512);
        return UsbNative.CM_Get_Device_ID(devInst, sb, sb.Capacity, 0) == 0 ? sb.ToString() : "";
    }

    private static string ComposeName(string vendor, string product, List<UsbVolume> volumes)
    {
        var raw = (vendor + " " + product).Trim();
        if (raw.Length > 0)
        {
            var parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return string.Join(' ', parts);
        }

        var label = volumes.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v.Label))?.Label;
        return string.IsNullOrWhiteSpace(label) ? "USB 存储设备" : label.Trim();
    }
}
