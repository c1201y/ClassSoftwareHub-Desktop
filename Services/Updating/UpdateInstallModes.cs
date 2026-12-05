namespace ClassSoftwareHub.Desktop.Services.Updating;

/// <summary>
/// 下载完成之后的安装时机（2026-12-05 Nick 定）。
///
/// <para>
/// 三者只在「安装包已经下载并通过校验」之后才起作用；下载这一步由
/// <see cref="Services.SettingsStore.Current"/> 里的 <c>AutoDownloadUpdate</c> 控制。
/// </para>
/// <para>
/// ⛔ 存的是字符串常量而不是枚举序号：配置文件是纯文本，序号一旦重排，
/// 老配置会静默指到另一个选项上。
/// </para>
/// </summary>
public static class UpdateInstallModes
{
    /// <summary>只下载，装不装、什么时候装由用户点。</summary>
    public const string Manual = "manual";

    /// <summary>下载完就装：退出应用 → 静默安装 → 自动重开（重开时只进托盘，不抢前台）。</summary>
    public const string AfterDownload = "after-download";

    /// <summary>下载完先放着，下次启动时在显示主界面之前装掉。</summary>
    public const string OnNextLaunch = "on-next-launch";

    /// <summary>取不到或值不认识时按手动处理 —— 宁可不装，也不能替用户把应用重启掉。</summary>
    public static string Parse(string? value) => value switch
    {
        AfterDownload => AfterDownload,
        OnNextLaunch => OnNextLaunch,
        _ => Manual,
    };

    /// <summary>设置页下拉框的显示文字。</summary>
    public static string Text(string mode) => Parse(mode) switch
    {
        AfterDownload => "下载完成后自动安装",
        OnNextLaunch => "下次启动时安装",
        _ => "手动安装",
    };
}
