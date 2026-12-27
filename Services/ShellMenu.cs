using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.Win32;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 资源管理器右键菜单。全部写在 HKCU 下，不需要管理员权限，开关关掉即整项删除。
///
/// <para>
/// 2026-11-27 改成**二级菜单**：原来「生成二维码」「校验编码」注册在 <c>*</c> 上，
/// 右键任何文件都会多两行，菜单被撑得很难看。现在主菜单只有一行
/// <c>ClassSoftwareHub ▸</c>，具体动作收进子菜单。
/// </para>
///
/// <para>
/// 实现用的是传统注册表级联：父键写 <c>MUIVerb</c> + <c>ExtendedSubCommandsKey=&lt;父键名&gt;</c>，
/// 子项放在 <c>HKCU\Software\Classes\&lt;父键名&gt;\shell\&lt;动作&gt;</c>。
/// ⛔ 不要改回 <c>SubCommands=""</c>（2026-11-28 实测 Win10）：空值只表示「没有子项」，
/// 资源管理器会画出展开箭头却查不到任何动作 —— 菜单点了没反应。官方口径里
/// <c>SubCommands</c> 要么写分号分隔的动词表（动词得注册到 HKLM 的 CommandStore），
/// 要么用 <c>ExtendedSubCommandsKey</c> 指向 HKCU 下的子项集合。后者不需要管理员权限。
/// ⛔ 不需要 IExplorerCommand / 打包标识，也仍然会被 Win11 收进「显示更多选项」——
/// 这是非打包应用的系统行为，改不了。
/// </para>
///
/// <para>
/// 文件与文件夹用**两个不同的父键名**（<c>ClassSoftwareHub</c> / <c>ClassSoftwareHub.Folder</c>），
/// 这样两边能装不同的子项；显示名都设成 "ClassSoftwareHub"，用户看到的是同一个入口。
/// </para>
/// </summary>
public static class ShellMenu
{
    /// <summary>子菜单里的一个动作。</summary>
    private sealed record Child(string Verb, string Label, string Argument);

    /// <summary>一个父菜单：位置 + 键名 + 子项。</summary>
    private sealed record Parent(string Location, string Key, string Label, Child[] Children);

    private static readonly Parent[] Parents =
    {
        // 任意文件
        new(@"Software\Classes\*\shell", "ClassSoftwareHub", "ClassSoftwareHub",
            new Child[]
            {
                new("PickColor", "图片取色", "--color"),
                new("QrShare", "生成二维码", "--qr"),
                new("Hash", "校验哈希", "--hash"),
            }),

        // 文件夹
        new(@"Software\Classes\Directory\shell", "ClassSoftwareHub.Folder", "ClassSoftwareHub",
            new Child[]
            {
                new("GhostClean", "清理幽灵文件", "--ghost"),
            }),
    };

    /// <summary>
    /// Markdown 保留独立一级项：它要的是「打开」，和上面那几个"处理一下"不是一类；
    /// 而且只对 .md 出现，不会污染其它文件的菜单。
    /// </summary>
    private const string MarkdownRoot = @"Software\Classes\SystemFileAssociations\.md\shell";
    private const string MarkdownVerb = "ClassSoftwareHub.Markdown";

    /// <summary>
    /// .md 的 ProgID（2026-11-29 加）。
    /// 右键菜单只是"处理一下"，用户要的是**双击就能用我们打开** —— 那必须注册 ProgID。
    /// ⚠️ Win10 起系统不允许应用静默抢默认程序，所以这里只把本应用挂成**候选**：
    ///    「打开方式」列表里能看到、「设置 → 默认应用」里能选中并设为默认。
    /// </summary>
    private const string MarkdownProgId = "ClassSoftwareHub.Markdown";

    /// <summary>旧版本铺在 <c>*</c> / <c>image</c> 上的平铺项，升级后要清掉。</summary>
    private static readonly string[] LegacyKeys =
    {
        @"Software\Classes\*\shell\ClassSoftwareHub.QrShare",
        @"Software\Classes\*\shell\ClassSoftwareHub.Hash",
        @"Software\Classes\SystemFileAssociations\image\shell\ClassSoftwareHub.PickColor",
    };

    /// <summary>写入或删除右键菜单项。返回是否成功。</summary>
    public static bool Apply(bool enabled)
    {
        try
        {
            if (!enabled)
            {
                Remove();
                return true;
            }

            var exe = ExecutablePath();
            if (string.IsNullOrEmpty(exe)) return false;

            RemoveLegacy();

            foreach (var parent in Parents)
            {
                // 父菜单：只有名字、图标与「用子菜单」这一条
                using (var verb = Registry.CurrentUser.CreateSubKey(
                           $@"{parent.Location}\{parent.Key}", writable: true))
                {
                    if (verb is null) continue;

                    verb.SetValue("MUIVerb", parent.Label);
                    verb.SetValue("Icon", $"\"{exe}\",0");
                    verb.SetValue("MultiSelectModel", "Single");

                    // ⛔ 旧写法（跨键引用）留下的值必须清掉：Win11 解析不出来就整项不显示，
                    //    和新的嵌套 shell 同时存在时，资源管理器可能优先按它走。
                    verb.DeleteValue("ExtendedSubCommandsKey", throwOnMissingValue: false);
                    verb.DeleteValue("SubCommands", throwOnMissingValue: false);
                }

                foreach (var child in parent.Children)
                {
                    // 子项直接挂在父动词自己的 shell 子键下（2026-11-30 改）。
                    // ⚠️ 原来用 ExtendedSubCommandsKey 跨键指向 HKCU\Software\Classes\ClassSoftwareHub，
                    //    Win10 的菜单认，Win11 的「显示更多选项」不认 —— 整项直接不显示。
                    //    嵌套 shell 是同一层里的一级级联，两个系统都吃得下，也不需要管理员权限。
                    using var item = Registry.CurrentUser.CreateSubKey(
                        $@"{parent.Location}\{parent.Key}\shell\{child.Verb}", writable: true);
                    if (item is null) continue;

                    item.SetValue("MUIVerb", child.Label);
                    item.SetValue("Icon", $"\"{exe}\",0");

                    using var command = item.CreateSubKey("command", writable: true);
                    command?.SetValue(null, $"\"{exe}\" {child.Argument} \"%1\"");
                }
            }

            // Markdown 独立项
            using (var md = Registry.CurrentUser.CreateSubKey(
                       $@"{MarkdownRoot}\{MarkdownVerb}", writable: true))
            {
                if (md is not null)
                {
                    md.SetValue(null, "用 ClassSoftwareHub 打开");
                    md.SetValue("Icon", $"\"{exe}\",0");
                    md.SetValue("MultiSelectModel", "Single");

                    using var command = md.CreateSubKey("command", writable: true);
                    command?.SetValue(null, $"\"{exe}\" --md \"%1\"");
                }
            }

            RegisterMarkdownAssociation(exe);

            NotifyShell();
            AppLog.Step("shell", "右键菜单已注册（二级菜单）");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("shell", "注册右键菜单失败：" + ex.Message);
            return false;
        }
    }

    public static void Remove()
    {
        foreach (var parent in Parents)
        {
            TryDelete($@"{parent.Location}\{parent.Key}");
            TryDelete($@"Software\Classes\{parent.Key}");
        }

        TryDelete($@"{MarkdownRoot}\{MarkdownVerb}");
        UnregisterMarkdownAssociation();
        RemoveLegacy();

        NotifyShell();
        AppLog.Step("shell", "右键菜单已撤销");
    }

    // ── .md 文件关联（2026-11-29）──────────────────────────────

    /// <summary>
    /// 把本应用注册成 .md 的**候选**打开方式。
    /// 三处缺一不可：ProgID 本体（双击时要执行什么）、扩展名的 OpenWithProgids（"打开方式"列表）、
    /// RegisteredApplications + Capabilities（"设置 → 默认应用"里能被选中）。
    /// ⛔ 别尝试直接写 HKCU\Software\Classes\.md 的默认值 —— Win10 起会被系统判定为"篡改"并重置。
    /// </summary>
    private static void RegisterMarkdownAssociation(string exe)
    {
        try
        {
            using (var prog = Registry.CurrentUser.CreateSubKey(
                       $@"Software\Classes\{MarkdownProgId}", writable: true))
            {
                if (prog is not null)
                {
                    prog.SetValue(null, "Markdown 文档");
                    prog.SetValue("FriendlyTypeName", "Markdown 文档");
                    prog.SetValue("DefaultIcon", $"\"{exe}\",0");

                    using var command = prog.CreateSubKey(@"shell\open\command", writable: true);
                    command?.SetValue(null, $"\"{exe}\" --md \"%1\"");
                }
            }

            // REG_NONE + 空值：资源管理器只认"值存在"，内容无所谓
            using (var ext = Registry.CurrentUser.CreateSubKey(
                       @"Software\Classes\.md\OpenWithProgids", writable: true))
            {
                ext?.SetValue(MarkdownProgId, Array.Empty<byte>(), RegistryValueKind.None);
            }

            using (var capabilities = Registry.CurrentUser.CreateSubKey(
                       @"Software\ClassSoftwareHub\Capabilities", writable: true))
            {
                if (capabilities is not null)
                {
                    capabilities.SetValue("ApplicationName", "ClassSoftwareHub");
                    capabilities.SetValue("ApplicationDescription", "教室与机房常用的软件下载与课堂工具");

                    using var files = capabilities.CreateSubKey("FileAssociations", writable: true);
                    files?.SetValue(".md", MarkdownProgId);
                }
            }

            using var registered = Registry.CurrentUser.CreateSubKey(
                @"Software\RegisteredApplications", writable: true);
            registered?.SetValue("ClassSoftwareHub", @"Software\ClassSoftwareHub\Capabilities");

            AppLog.Step("shell", ".md 已注册为候选打开方式");
        }
        catch (Exception ex)
        {
            AppLog.Warn("shell", "注册 .md 文件关联失败：" + ex.Message);
        }
    }

    /// <summary>撤销关联。⚠️ 只删自己写的那几个值，别把整片 .md 键端掉。</summary>
    private static void UnregisterMarkdownAssociation()
    {
        TryDelete($@"Software\Classes\{MarkdownProgId}");
        TryDelete(@"Software\ClassSoftwareHub");

        try
        {
            using (var ext = Registry.CurrentUser.OpenSubKey(
                       @"Software\Classes\.md\OpenWithProgids", writable: true))
            {
                ext?.DeleteValue(MarkdownProgId, throwOnMissingValue: false);
            }

            using var registered = Registry.CurrentUser.OpenSubKey(
                @"Software\RegisteredApplications", writable: true);
            registered?.DeleteValue("ClassSoftwareHub", throwOnMissingValue: false);
        }
        catch (Exception ex)
        {
            AppLog.Warn("shell", "撤销 .md 文件关联失败：" + ex.Message);
        }
    }

    // ── Win11 经典右键菜单（2026-11-29）────────────────────────

    /// <summary>
    /// Win11 用来判断"要不要用经典菜单"的那个 COM 类。把它的 InprocServer32 默认值写成空串，
    /// 资源管理器就退回 Win10 那套完整菜单；删掉整个键即恢复新菜单。
    ///
    /// ⛔ 这是**全局**设置，影响所有应用的右键菜单，所以做成开关且默认关。
    /// ⛔ 别指望用注册表把菜单项塞进新菜单 —— 系统只认 IExplorerCommand + 包标识 + 签名证书。
    /// </summary>
    private const string ClassicMenuClsid =
        @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";

    public static bool ApplyClassicMenu(bool enabled)
    {
        try
        {
            if (enabled)
            {
                using var key = Registry.CurrentUser.CreateSubKey(
                    $@"{ClassicMenuClsid}\InprocServer32", writable: true);
                key?.SetValue(null, "", RegistryValueKind.String);
            }
            else
            {
                TryDelete(ClassicMenuClsid);
            }

            NotifyShell();
            AppLog.Step("shell", enabled ? "已切换到经典右键菜单" : "已恢复 Win11 新右键菜单");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn("shell", "切换右键菜单样式失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>
    /// 重启资源管理器让菜单样式生效。桌面会闪一下、所有文件夹窗口会关掉 —— 调用前必须问过用户。
    /// </summary>
    public static void RestartExplorer()
    {
        try
        {
            foreach (var process in Process.GetProcessesByName("explorer"))
            {
                try { process.Kill(); }
                catch (System.Exception __ex) { global::ClassSoftwareHub.Desktop.Core.AppLog.Swallow("ShellMenu", "Services/ShellMenu.cs:310", __ex); }
                finally { process.Dispose(); }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn("shell", "结束资源管理器失败：" + ex.Message);
        }

        // Win11 上 explorer 被杀掉之后不会自己回来，得手动拉一把
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Warn("shell", "重新拉起资源管理器失败：" + ex.Message);
        }
    }

    private static void RemoveLegacy()
    {
        foreach (var key in LegacyKeys) TryDelete(key);
    }

    private static void TryDelete(string path)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
        catch (Exception ex)
        {
            AppLog.Warn("shell", "撤销右键菜单失败：" + ex.Message);
        }
    }

    // ── 通知 shell 刷新（2026-11-30）──────────────────────────

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    /// <summary>
    /// ⛔⛔ 写完注册表**必须**调这个，否则资源管理器一直用缓存里的旧菜单 ——
    /// 注册表看着全对、右键却怎么都不出现，2026-11-30 就是卡在这里（手动重启 explorer 立刻就好）。
    /// 它只是丢一个"关联变了"的通知，不重启桌面、不影响任何已打开的窗口。
    /// </summary>
    private static void NotifyShell()
    {
        try
        {
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppLog.Debug("shell", "通知 shell 刷新失败：" + ex.Message);
        }
    }

    /// <summary>检查当前注册的项是否指向这个 exe，用于判断要不要重写。</summary>
    public static bool IsAppliedToCurrentExe()
    {
        try
        {
            var exe = ExecutablePath();
            if (string.IsNullOrEmpty(exe)) return false;

            // 两处都要看：右键菜单 + .md 的 ProgID。
            // 只看前者的话，从没有文件关联的旧版本升上来会一直以为"已经对好了"，ProgID 永远写不进去。
            // ⛔ 2026-11-30 起子项挂在父键自己的 shell 下，旧版跨键路径 Software\Classes\ClassSoftwareHub\shell\...
            //    已在 Remove() 中删除，别再拿它做判断。
            return PointsToExe(exe, @"Software\Classes\*\shell\ClassSoftwareHub\shell\QrShare\command")
                && PointsToExe(exe, @"Software\Classes\Directory\shell\ClassSoftwareHub.Folder\shell\GhostClean\command")
                && PointsToExe(exe, $@"Software\Classes\{MarkdownProgId}\shell\open\command");
        }
        catch
        {
            return false;
        }
    }

    private static bool PointsToExe(string exe, string commandKey)
    {
        using var command = Registry.CurrentUser.OpenSubKey(commandKey, writable: false);
        return command?.GetValue(null) is string value
               && value.Contains(exe, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ExecutablePath()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path)) return path;

            using var proc = Process.GetCurrentProcess();
            return proc.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }
}
