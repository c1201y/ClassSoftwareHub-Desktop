using System;
using System.Linq;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services.Updating;

namespace ClassSoftwareHub.Shared.Updating;

/// <summary>一次检查里机器状态的快照（运行库、形态、标记），避免每个版本/每条包各查一遍。</summary>
public sealed class UpdateSelectionContext
{
    public UpdateSelectionContext(bool runtimeReady, string runtimeReason, bool currentIsSelfContained,
        string preferFullVersion, string currentVersion)
    {
        RuntimeReady = runtimeReady;
        RuntimeReason = runtimeReason;
        CurrentIsSelfContained = currentIsSelfContained;
        PreferFullVersion = preferFullVersion;
        CurrentVersion = currentVersion;
    }

    public bool RuntimeReady { get; }
    public string RuntimeReason { get; }
    public bool CurrentIsSelfContained { get; }
    public string PreferFullVersion { get; }
    public string CurrentVersion { get; }
}

/// <summary>
/// 把纯规则 <see cref="UpdateCandidatePicker"/> 接到真实机器状态：
/// 运行库判定（<see cref="SlimPackageGate"/>）、当前形态（<see cref="InstallLayout"/>）与本版本标记（<see cref="RollbackCache"/>）。
///
/// <para>
/// 检查更新时调 <see cref="Prepare"/>：它会把该发布的候选包按顺序筛好并写进行日志；
/// 历史版本列表（版本记录、仓库回滚）共用同一套规则，只是不迁移旧版本，也不逐条打日志。
/// </para>
/// </summary>
public static class UpdateSelection
{
    /// <summary>采样一次机器状态。</summary>
    public static UpdateSelectionContext Capture(string? currentVersion)
    {
        var decision = SlimPackageGate.Explain();
        var dir = AppContext.BaseDirectory;
        var form = InstallLayout.Detect(dir);
        if (form == InstallForm.Unknown || System.IO.Directory.Exists(System.IO.Path.Combine(dir, ".runtime-backup")))
            decision = new SlimDecision(false, "安装形态不明或上次迁移备份尚未处理");
        var self = form == InstallForm.Full;
        var prefer = RollbackCache.ReadPreferFullVersion() ?? "";
        return new UpdateSelectionContext(decision.Ready, decision.Reason, self, prefer, currentVersion ?? "");
    }

    /// <summary>按机器状态把发布里的候选包排好序；返回的发布只含本次可用的候选。</summary>
    public static UpdateRelease Apply(UpdateRelease release, UpdateSelectionContext context, bool log = false)
    {
        var preferFull = context.PreferFullVersion.Length > 0
            && RollbackCache.CompareVersions(context.PreferFullVersion, release.Version) == 0;
        var migrationAllowed = VersionCompare.IsNewer(release.Version, context.CurrentVersion);
        var picked = UpdateCandidatePicker.Pick(
            release.Packages, context.RuntimeReady, context.CurrentIsSelfContained, migrationAllowed, preferFull);

        if (log)
        {
            var names = picked.Count == 0 ? "无" : string.Join(" → ", picked.Select(p => p.Name));
            var basis =
                $"形态={(context.CurrentIsSelfContained ? "完整包" : "瘦包")}｜" +
                $"运行库={(context.RuntimeReady ? "齐备" : "不齐（" + context.RuntimeReason + "）")}｜" +
                $"迁移={(context.CurrentIsSelfContained && context.RuntimeReady ? (migrationAllowed ? "允许" : "旧版本不迁移") : "不需要")}｜" +
                $"改用完整包={(preferFull ? "是" : "否")}";
            AppLog.Info("update", $"选包｜候选={names}｜{basis}");
        }

        return release with { Packages = picked };
    }

    /// <summary>检查更新场景的一步到位：采样、筛选并写一行选包日志。</summary>
    public static UpdateRelease Prepare(UpdateRelease release, string? currentVersion, bool log = true) =>
        Apply(release, Capture(currentVersion), log);

    /// <summary>
    /// 一个已经下载好的安装包（待装包 / 本地包）在动手安装前再核对一次：
    /// 瘦包在「运行库不齐 / 本版本标记改用完整包 / 完整包形态且该版本不是新版本」下不该再装。
    /// 完整包不受限制。
    /// </summary>
    public static bool ShouldUsePackage(string? releaseVersion, string? packageFileName, string? currentVersion)
    {
        if (string.IsNullOrEmpty(packageFileName) || !UpdateCandidatePicker.Compatible(packageFileName)) return false;
        if (!UpdateCandidatePicker.IsSlimName(packageFileName)) return true;
        if (string.IsNullOrWhiteSpace(releaseVersion)) return false;
        var context = Capture(currentVersion);
        return UpdateCandidatePicker.Eligible(packageFileName, context.RuntimeReady, context.CurrentIsSelfContained,
            VersionCompare.IsNewer(releaseVersion, context.CurrentVersion),
            context.PreferFullVersion.Length > 0 && RollbackCache.CompareVersions(context.PreferFullVersion, releaseVersion) == 0);
    }
}
