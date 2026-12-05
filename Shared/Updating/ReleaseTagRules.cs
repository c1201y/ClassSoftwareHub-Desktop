using System.IO;

namespace ClassSoftwareHub.Shared.Updating;

/// <summary>
/// 更新通道判定与资产名校验。纯函数，无状态、无 IO。
///
/// <para>
/// 为什么单独抽出来：这两条判据都出过事故，而且都与"发版时的人为疏忽"直接相关 ——
/// 一旦判错，客户端会把内部构建推给全体用户，或者把资产名当成路径拼进落盘目录。
/// 放在共享层，两个版本用同一套规则，不必各自维护一份。
/// </para>
/// </summary>
public static class ReleaseTagRules
{
    /// <summary>
    /// tag 名像不像预发布。
    ///
    /// <para>
    /// 与 GitHub 返回的 <c>prerelease</c> 字段**取或**使用，避免发版时忘了勾复选框：
    /// 只信复选框的话，<c>dv1.2.0-insider1.0</c> 会被当成正式版推给 stable 通道的所有用户，
    /// 而界面还会把它标成"正式版"，客户端无从察觉。
    /// </para>
    ///
    /// <para>
    /// ⚠️ 刻意**不**用"名字里有连字符就算预发布"：存在 <c>win7-dv1.0.0</c> 这种带前缀的
    /// 正式版 tag，那样会被误判。只认明确的预发布记号。
    /// </para>
    /// </summary>
    public static bool LooksPrerelease(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return false;

        return tag.Contains("insider", System.StringComparison.OrdinalIgnoreCase)
            || tag.Contains("-beta", System.StringComparison.OrdinalIgnoreCase)
            || tag.Contains("-rc", System.StringComparison.OrdinalIgnoreCase)
            || tag.Contains("-preview", System.StringComparison.OrdinalIgnoreCase)
            || tag.Contains("-pre", System.StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 资产名能不能安全地当文件名用。它会被 <c>Path.Combine</c> 拼成落盘路径、随后被执行，
    /// 所以拒绝：空名、超长名、非法字符、<c>..</c> 段、绝对路径。
    /// </summary>
    public static bool IsSafeAssetName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.Length > 180) return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
        if (name.Contains("..", System.StringComparison.Ordinal)) return false;
        if (Path.IsPathRooted(name)) return false;

        // 这个名字最终会被拼进 cmd 命令行（UpdateService.LaunchThroughCmd）：
        //  - '%' 是 cmd 在**引号里也照样展开**的（%PATH% 之类），会把路径替换掉；
        //  - '!' 在延迟扩展下会被吃掉（RunInstaller 为此做了降级，但能避免就避免）；
        //  - '"' 由 GetInvalidFileNameChars 挡住，剩下的 & | < > 因为整段被引号包住而无害。
        if (name.IndexOfAny(new[] { '%', '^', '!' }) >= 0) return false;

        return true;
    }
}
