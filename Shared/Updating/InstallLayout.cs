using System;
using System.IO;

namespace ClassSoftwareHub.Shared.Updating;

/// <summary>当前安装形态（看已装目录里的 runtimeconfig，不再靠嗅探单个 DLL）。</summary>
public enum InstallForm
{
    Unknown = 0,
    /// <summary>完整包：自包含发布，runtimeconfig 里是 includedFrameworks。</summary>
    Full = 1,
    /// <summary>瘦包：框架依赖发布，runtimeconfig 里是 frameworks。</summary>
    Slim = 2,
}

/// <summary>
/// 判断一个安装目录是「完整包」（自包含）还是「瘦包」（框架依赖）。
///
/// <para>
/// 权威信号是 <c>ClassSoftwareHub.runtimeconfig.json</c>：
/// <c>includedFrameworks</c> = 自包含（完整包），<c>frameworks</c> = 框架依赖（瘦包）。
/// 不再只看 <c>coreclr.dll</c> —— 混装残留的单个文件会把瘦包误判成完整包，
/// 反过来只删掉 coreclr 的脏目录也会被误判成瘦包。
/// </para>
/// <para>
/// ⚠️ 本文件被 <c>Bootstrapper</c>（net48）链接编译：保持 net48 兼容写法（不用 record / 范围索引）。
/// </para>
/// </summary>
public static class InstallLayout
{
    public const string RuntimeConfigName = "ClassSoftwareHub.runtimeconfig.json";

    public static InstallForm Detect(string? dir) => Detect(dir, RuntimeConfigName);

    public static InstallForm Detect(string? dir, string? runtimeConfigName)
    {
        if (string.IsNullOrEmpty(dir)) return InstallForm.Unknown;
        try
        {
            if (!Directory.Exists(dir)) return InstallForm.Unknown;

            var rc = Path.Combine(dir!, string.IsNullOrEmpty(runtimeConfigName) ? RuntimeConfigName : runtimeConfigName!);
            if (File.Exists(rc))
            {
                var form = ClassifyRuntimeConfig(File.ReadAllText(rc));
                if (form != InstallForm.Unknown) return form;
            }

            // runtimeconfig 缺失/读不出：退回三件套同时存在才算完整包，避免把残缺目录当自包含。
            if (File.Exists(Path.Combine(dir!, "coreclr.dll"))
                && File.Exists(Path.Combine(dir!, "hostfxr.dll"))
                && File.Exists(Path.Combine(dir!, "hostpolicy.dll")))
                return InstallForm.Full;

            return InstallForm.Unknown;
        }
        catch (Exception)
        {
            return InstallForm.Unknown;
        }
    }

    public static bool IsSelfContained(string? dir) => Detect(dir) == InstallForm.Full;

    /// <summary>按 runtimeconfig 文本判断形态；认不出返回 Unknown。</summary>
    public static InstallForm ClassifyRuntimeConfig(string? json)
    {
        if (string.IsNullOrEmpty(json)) return InstallForm.Unknown;
        if (json!.IndexOf("\"includedFrameworks\"", StringComparison.OrdinalIgnoreCase) >= 0)
            return InstallForm.Full;
        if (json.IndexOf("\"frameworks\"", StringComparison.OrdinalIgnoreCase) >= 0)
            return InstallForm.Slim;
        return InstallForm.Unknown;
    }
}
