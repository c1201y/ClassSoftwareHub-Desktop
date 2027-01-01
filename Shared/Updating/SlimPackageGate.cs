using System;

namespace ClassSoftwareHub.Shared.Updating;

/// <summary>
/// 这台机器能不能装「不含运行时」的瘦包（2026-12-06；2026-12-13 补检测项）。
///
/// <para>
/// 瘦包是框架依赖发布：本机必须已经有 <b>.NET 基础运行时</b>、<b>ASP.NET Core 运行时</b>、
/// <b>Windows App Runtime 2.5+</b> 与 <b>VC++ x64 运行库</b>。缺任何一样装上去就是打不开 —— 而且是以
/// 「更新完应用起不来」的形式出现，比不更新更糟。
/// （2026-12-24 中午曾删掉 Windows App Runtime 这一项，当天晚上恢复：删掉后旧运行时的机器会被发到瘦包，
/// 启动弹英文的 Windows App Runtime 框。恢复范围只在这道选包闸与安装器前置检查，启动壳不查。）
/// </para>
/// <para>
/// 所以更新器选包之前先问这里：能跑才优先下瘦包，否则老老实实下完整包。
/// 只装了完整包的老用户机器上**通常没有**这些系统级运行时（完整包是自包含的，不写系统运行时），
/// 这里就会答"不能"，于是继续下完整包 —— 这正是期望行为。
/// </para>
/// <para>
/// ⛔ 具体检测项一律走 <see cref="RuntimeProbe"/>，本类不再自己实现。
/// </para>
/// </summary>
public static class SlimPackageGate
{
    /// <summary>本机是否满足瘦包的运行前提。</summary>
    public static bool CanRunSlim() => Explain().Ready;

    /// <summary>
    /// 同上，但把「为什么」一并带出来 —— 更新选包时写进日志，
    /// 以后排查「怎么老是下完整包」不用再猜。
    /// </summary>
    public static SlimDecision Explain()
    {
        try
        {
            if (System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "coreclr.dll")))
                return new SlimDecision(false, "完整包保持完整包更新，避免混装。");
            var report = RuntimeProbe.Check();
            return new SlimDecision(report.Ready, report.Describe());
        }
        catch (Exception ex)
        {
            // 判断不了就当不能 —— 宁可多下 40 MB，也不要让用户更新完打不开。
            return new SlimDecision(false, "检测运行环境时出错：" + ex.Message);
        }
    }
}

/// <summary>能否用瘦包 + 原因。</summary>
/// <param name="Ready">能跑瘦包。</param>
/// <param name="Reason">不能跑时缺什么；能跑时是各组件版本。</param>
public sealed record SlimDecision(bool Ready, string Reason);
