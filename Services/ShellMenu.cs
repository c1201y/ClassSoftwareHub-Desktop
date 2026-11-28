using System;
using System.Diagnostics;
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
                new("Hash", "校验编码", "--hash"),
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
                    verb.SetValue("ExtendedSubCommandsKey", parent.Key);
                    verb.SetValue("MultiSelectModel", "Single");

                    // 旧版本写过 SubCommands=""，留着会和 ExtendedSubCommandsKey 打架
                    verb.DeleteValue("SubCommands", throwOnMissingValue: false);
                }

                foreach (var child in parent.Children)
                {
                    // 子项挂在 HKCU\Software\Classes\<父键名>\shell\<verb> 下
                    using var item = Registry.CurrentUser.CreateSubKey(
                        $@"Software\Classes\{parent.Key}\shell\{child.Verb}", writable: true);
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
        RemoveLegacy();

        AppLog.Step("shell", "右键菜单已撤销");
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

    /// <summary>检查当前注册的项是否指向这个 exe，用于判断要不要重写。</summary>
    public static bool IsAppliedToCurrentExe()
    {
        try
        {
            var exe = ExecutablePath();
            if (string.IsNullOrEmpty(exe)) return false;

            using var command = Registry.CurrentUser.OpenSubKey(
                $@"Software\Classes\ClassSoftwareHub\shell\QrShare\command", writable: false);

            return command?.GetValue(null) is string value
                   && value.Contains(exe, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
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
