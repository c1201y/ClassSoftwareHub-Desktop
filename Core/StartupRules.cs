using System;
using System.Linq;

namespace ClassSoftwareHub.Desktop.Core;

internal static class StartupRules
{
    internal static (bool Hidden, bool DeferForOobe) Window(string[] args, bool tray, bool audit,
        bool shellTarget, bool pending)
    {
        var hide = tray || audit || shellTarget || args.Any(a =>
            a.Equals("--minimized", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--palette", StringComparison.OrdinalIgnoreCase));
        return (hide, pending && !hide);
    }

    // 仅判断命令行。开机最小化仍沿用原有启动画面策略，设置与单实例检查在调用方。
    internal static bool SkipSplash(string[] args)
    {
        foreach (var a in args)
        {
            if (a.Equals("--palette", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("--window=", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--md", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--color", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--qr", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--hash", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--ghost", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--oobe-preview", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--crash-test", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--snip-test", StringComparison.OrdinalIgnoreCase)
                || a.Equals("--snip-test-scroll", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }
}
