using System.ComponentModel;
using System.Diagnostics;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Views;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using Windows.Graphics;
using Windows.UI;
using WinRT;
using WinRT.Interop;

namespace ClassSoftwareHub.Desktop;

public sealed partial class MainWindow
{

    private HotkeyService? _hotkeys;

    /// <summary>右键菜单与第二实例唤醒统一由 Services.ShellLauncher 处理，主窗口不再参与。</summary>
    private void InitHotkeys()
    {
        try
        {
            PinnedAppLauncher.EnsureIds();
            _hotkeys = new HotkeyService(this, OnGlobalHotkey);
            _hotkeys.Apply(_settings.Current);
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("hotkey", ex, "初始化全局快捷键");
        }
    }

    public void RefreshHotkeys()
    {
        try { _hotkeys?.Apply(_settings.Current); }
        catch (Exception ex) { Core.AppLog.Exception("hotkey", ex, "重新注册全局快捷键"); }
    }

    public void SuspendHotkeys()
    {
        try { _hotkeys?.Suspend(); }
        catch (Exception ex) { Core.AppLog.Exception("hotkey", ex, "挂起全局快捷键"); }
    }

    public void ResumeHotkeys() => RefreshHotkeys();

    public IReadOnlyList<string> HotkeyConflicts => _hotkeys?.Conflicts ?? Array.Empty<string>();

    private void OnGlobalHotkey(HotkeyAction action)
    {
        try
        {
            Core.AppLog.Info("hotkey", $"触发：{HotkeyService.ActionName(action)}");

            switch (action)
            {
                case HotkeyAction.ShowMain:
                    ShowFromTray();
                    break;

                case HotkeyAction.Announce:
                    ShowFromTray();
                    Shell?.NavigateTo("announce");
                    break;

                case HotkeyAction.PptTouch:
                    ShowFromTray();
                    Shell?.NavigateTo("ppttouch");
                    break;

                case HotkeyAction.Timer:
                    Views.ToolPaletteWindow.ShowTool("timer");
                    break;

                case HotkeyAction.FileSearch:
                    Views.FileSearchWindow.Show();
                    break;
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Exception("hotkey", ex, $"处理快捷键 {action}");
        }
    }

    private void ApplyAutoStart()
    {
        try
        {
            const string runKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
            const string valueName = "ClassSoftwareHubDesktop";
            using var key = Registry.CurrentUser.OpenSubKey(runKey, writable: true);
            if (key is null) return;

            if (_settings.Current.AutoStart)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return;

                
                
                
                if (exe.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase))
                {
                    var installed = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "Programs", "ClassSoftwareHub", "ClassSoftwareHub.exe");
                    if (File.Exists(installed)) exe = installed;
                }

                var cmd = _settings.Current.MinimizeOnStart ? $"\"{exe}\" --minimized" : $"\"{exe}\"";
                var current = key.GetValue(valueName) as string;
                if (!string.Equals(current, cmd, StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue(valueName, cmd);
                    Core.AppLog.Info("startup",
                        $"开机自启项已校正：{(string.IsNullOrEmpty(current) ? "(原本没有)" : current)} → {cmd}");
                }
            }
            else if (key.GetValue(valueName) is not null)
            {
                key.DeleteValue(valueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            Core.AppLog.Warn("shell", "开机自启设置失败（开关看着是开的，但注册表没写进去）：" + ex.Message);
        }
    }
}
