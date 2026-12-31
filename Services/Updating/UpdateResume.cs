using System;
using System.IO;

namespace ClassSoftwareHub.Desktop.Services.Updating;

internal enum PendingAction { Skip, AlreadyInstalled, Missing, Install }

internal static class UpdateResume
{
    // 启动画面只预读，主窗口消费一次。过期或未来的标记均不隐藏窗口。
    internal static bool Tray(string path, DateTime now, string version, string prefix, bool consume)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var age = now - File.GetLastWriteTimeUtc(path);
            var target = File.ReadAllText(path).Trim();
            if (consume) File.Delete(path);
            return age >= TimeSpan.Zero && age < TimeSpan.FromMinutes(15)
                && (target == version || target == prefix + version);
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    internal static PendingAction Decide(string? mode, string path, string? tag, string installedTag,
        Func<string, bool> usable)
    {
        if (UpdateInstallModes.Parse(mode) != UpdateInstallModes.OnNextLaunch || path.Length == 0)
            return PendingAction.Skip;
        if (tag == installedTag) return PendingAction.AlreadyInstalled;
        return usable(path) ? PendingAction.Install : PendingAction.Missing;
    }
}
