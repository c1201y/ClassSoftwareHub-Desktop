using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ClassSoftwareHub.Shared.Updating;

/// <summary>updates 目录里一个可用于回滚的安装包。</summary>
public sealed class RollbackCandidate
{
    public string FullPath { get; set; } = "";

    public string FileName { get; set; } = "";

    /// <summary>从文件名里解出的版本号，形如 <c>1.2.4</c> / <c>1.2.3-insider1.5</c>。</summary>
    public string Version { get; set; } = "";

    public long Length { get; set; }

    /// <summary>同目录有 <c>.md5</c> 且核对过。没有校验文件的包也算可用，这里如实记 false。</summary>
    public bool Verified { get; set; }

    public string SizeText
    {
        get
        {
            if (Length <= 0) return "";
            if (Length >= 1024L * 1024 * 1024) return (Length / 1024d / 1024 / 1024).ToString("0.##", CultureInfo.InvariantCulture) + " GB";
            if (Length >= 1024L * 1024) return (Length / 1024d / 1024).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
            return (Length / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " KB";
        }
    }
}

/// <summary>
/// 本地缓存回滚（2026-12-13，表2-5 的收尾）。
///
/// <para>
/// 场景：机器上有旧版（自包含，跑得起来），自动更新换上了不含运行时的瘦包，结果起不来。
/// 这时最要紧的不是"去网上下一个完整包"（教室网络不一定通，而且用户此刻已经很不满），
/// 而是<b>把上次更新时留在本地的那个能跑的安装包直接装回去</b>。
/// </para>
/// <para>
/// 缓存就是更新器自己的落地目录 <c>%LOCALAPPDATA%\ClassSoftwareHub\updates</c>，
/// 平时按「保留 3 个」清理（见 <c>InstallerCleanup</c>），正好留下回滚用的那一份。
/// </para>
/// <para>
/// ⛔ 只在本地找，**绝不联网**：找不到就如实告诉用户"无法自动重装"，由用户自己决定怎么办。
/// ⛔ 不认瘦包（<c>-slim</c>）：瘦包在这台机器上正是"跑不起来的那个"，拿它回滚等于原地踏步。
/// ⛔ 本文件被 <c>Bootstrapper</c>（net48）链接编译：⛔ 不用 record / 目标类型 new / 范围索引器，
///    也别用 <c>Contains(string, StringComparison)</c>（net48 没有这个重载）。
/// </para>
/// </summary>
public static class RollbackCache
{
    /// <summary>候选包的最小体积。低于这个数的多半是半截下载或占位文件。</summary>
    private const long MinPackageBytes = 5L * 1024 * 1024;

    /// <summary>回滚记录文件名（桌面版读它来跳过"已经把机器搞坏过一次"的版本）。</summary>
    public const string MarkerFileName = "rollback.txt";

    /// <summary>更新包落地目录。<c>%LOCALAPPDATA%\ClassSoftwareHub\updates</c>。</summary>
    public static string DefaultUpdatesDir
    {
        get
        {
            try
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(Path.Combine(local, "ClassSoftwareHub"), "updates");
            }
            catch
            {
                return "";
            }
        }
    }

    /// <summary>回滚记录文件：<c>%LOCALAPPDATA%\ClassSoftwareHub\rollback.txt</c>。</summary>
    public static string MarkerPath
    {
        get
        {
            try
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(Path.Combine(local, "ClassSoftwareHub"), MarkerFileName);
            }
            catch
            {
                return "";
            }
        }
    }

    /// <summary>安装尝试记录文件名：拉起安装器前写入目标版本，供下次启动判断失败版本。</summary>
    public const string AttemptFileName = "install-attempt.txt";

    /// <summary>「本版本改用完整包」标记文件名（瘦包安装失败后写，不阻止整个版本）。</summary>
    public const string PreferFullFileName = "prefer-full.txt";

    /// <summary>「改用完整包」标记文件：<c>%LOCALAPPDATA%\ClassSoftwareHub\prefer-full.txt</c>。</summary>
    public static string PreferFullPath
    {
        get
        {
            try
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(Path.Combine(local, "ClassSoftwareHub"), PreferFullFileName);
            }
            catch
            {
                return "";
            }
        }
    }

    /// <summary>安装尝试记录路径：<c>%LOCALAPPDATA%\ClassSoftwareHub\install-attempt.txt</c>。</summary>
    public static string AttemptPath
    {
        get
        {
            try
            {
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(Path.Combine(local, "ClassSoftwareHub"), AttemptFileName);
            }
            catch
            {
                return "";
            }
        }
    }

    /// <summary>
    /// 在拉起安装器之前记下这次要装的版本与包类型。安装失败时应用已经退出，写不了记录；
    /// 下次启动的 <c>UpdateService.ConsumeInstallOutcome</c> 读它来判断：
    /// 瘦包失败 = 该版本改用完整包（不阻止版本）；完整包失败 = 阻止该版本（2026-12-15，2027-01-01 加包类型）。
    /// </summary>
    internal static bool ShouldExpire(DateTime now, DateTime created) =>
        now - created > TimeSpan.FromHours(24);

    internal static string? ActiveAttemptId { get; private set; }

    internal static bool MatchesOutcome(string text, string? id, out int code)
    {
        code = 0;
        if (string.IsNullOrEmpty(id)) return int.TryParse(text, out code);
        return text.StartsWith(id + " ", StringComparison.Ordinal) &&
            int.TryParse(text.Substring(id!.Length + 1), out code);
    }

    internal static string? ReadAttemptId()
    {
        var path = AttemptPath;
        if (!File.Exists(path)) return null;
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
            if (line.StartsWith("id=", StringComparison.Ordinal)) return line.Substring(3);
        return null;
    }

    public static void WriteAttempt(string? version) => WriteAttempt(version, slim: false);

    /// <summary>同上，带包类型：<paramref name="slim"/> = true 表示这次拉的是瘦包。</summary>
    public static void WriteAttempt(string? version, bool slim)
    {
        ActiveAttemptId = Guid.NewGuid().ToString("N");
        try
        {
            var path = AttemptPath;
            if (string.IsNullOrEmpty(path)) return;

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            File.WriteAllText(path,
                "id=" + ActiveAttemptId + Environment.NewLine +
                "version=" + (version ?? "") + Environment.NewLine +
                "kind=" + (slim ? "slim" : "full") + Environment.NewLine +
                "at=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + Environment.NewLine,
                Encoding.UTF8);
        }
        catch (Exception)
        {
            // 记不下只是少一层保护，不拦安装
        }
    }

    /// <summary>这次安装尝试拉的是不是瘦包。没有记录或旧格式（无 kind 行）按完整包处理。</summary>
    public static bool ReadAttemptSlim()
    {
        try
        {
            var path = AttemptPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;

            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (!line.Substring(0, eq).Trim().Equals("kind", StringComparison.OrdinalIgnoreCase)) continue;

                return line.Substring(eq + 1).Trim().Equals("slim", StringComparison.OrdinalIgnoreCase);
            }

            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>读这次安装尝试的目标版本；没有记录返回 <c>null</c>。</summary>
    public static string? ReadAttemptVersion()
    {
        try
        {
            var path = AttemptPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (!line.Substring(0, eq).Trim().Equals("version", StringComparison.OrdinalIgnoreCase)) continue;

                var value = line.Substring(eq + 1).Trim();
                return value.Length == 0 ? null : value;
            }

            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>清掉安装尝试记录（消费一次即删，避免影响下一次判断）。</summary>
    public static void ClearAttempt()
    {
        try
        {
            var path = AttemptPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // 删不掉无妨
        }
    }

    /// <summary>
    /// 在缓存目录里找「比 <paramref name="currentVersion"/> 更旧、且是完整包」的最新一份。
    /// 找不到返回 <c>null</c>（调用方据此走"无法回滚"的分支，⛔ 不要退化成联网下载）。
    /// </summary>
    public static RollbackCandidate? Find(string? currentVersion)
    {
        return Find(currentVersion, DefaultUpdatesDir);
    }

    /// <summary>同上，目录可指定（测试与排障用）。</summary>
    public static RollbackCandidate? Find(string? currentVersion, string? updatesDir)
    {
        if (string.IsNullOrEmpty(updatesDir) || !Directory.Exists(updatesDir)) return null;

        string[] files;
        try
        {
            files = Directory.GetFiles(updatesDir, "*.exe");
        }
        catch (Exception)
        {
            return null;
        }

        RollbackCandidate? best = null;

        foreach (var path in files)
        {
            var name = Path.GetFileName(path);

            // 瘦包不能当回滚目标：它在这台机器上正是跑不起来的那个
            if (name.IndexOf("-slim", StringComparison.OrdinalIgnoreCase) >= 0) continue;
            if (name.IndexOf("setup", StringComparison.OrdinalIgnoreCase) < 0) continue;

            var version = VersionFromFileName(name);
            if (version is null) continue;

            // 只接受「比当前安装的版本更旧」：同版本回滚没有意义，更新的更不该拿来回退
            if (!string.IsNullOrEmpty(currentVersion) && CompareVersions(version, currentVersion!) >= 0) continue;

            long length;
            try
            {
                length = new FileInfo(path).Length;
            }
            catch (Exception)
            {
                continue;
            }

            if (length < MinPackageBytes) continue;

            var verified = VerifyMd5(path);
            if (verified == false) continue;   // 有校验文件但核对不上 = 文件坏了

            if (best is null || CompareVersions(version, best.Version) > 0)
            {
                best = new RollbackCandidate
                {
                    FullPath = path,
                    FileName = name,
                    Version = version,
                    Length = length,
                    Verified = verified == true,
                };
            }
        }

        return best;
    }

    /// <summary>
    /// 用缓存包回滚：静默安装（显示进度条、不弹问题）、装完由安装脚本自己把应用拉起来。
    /// 返回是否成功把安装程序启动起来。
    /// </summary>
    public static bool Launch(RollbackCandidate candidate, out string error)
    {
        error = "";
        if (candidate is null || string.IsNullOrEmpty(candidate.FullPath))
        {
            error = "没有可用的回滚安装包。";
            return false;
        }

        if (!File.Exists(candidate.FullPath))
        {
            error = "回滚安装包已不在：" + candidate.FullPath;
            return false;
        }

        try
        {
            var start = new ProcessStartInfo(candidate.FullPath)
            {
                // /SILENT 保留进度条（装 60 MB 要几十秒，全静默会看着像没反应）
                Arguments = "/SILENT /SP- /NORESTART /CLOSEAPPLICATIONS",
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(candidate.FullPath) ?? "",
            };

            Process.Start(start);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>
    /// 记一笔「这个版本在本机跑不起来」。桌面版检查更新时会跳过它 ——
    /// 否则回滚到旧版后，下一个更新周期又会把同一个坏包装回来，形成死循环。
    /// </summary>
    public static void WriteBlockMarker(string version, string reason)
    {
        try
        {
            var path = MarkerPath;
            if (string.IsNullOrEmpty(path)) return;

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir!);

            var text = new StringBuilder()
                .AppendLine("blocked=" + (version ?? ""))
                .AppendLine("at=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                .AppendLine("reason=" + (reason ?? ""))
                .ToString();

            File.WriteAllText(path, text, Encoding.UTF8);
        }
        catch (Exception)
        {
            // 记不下来只是少一层保护，不该拦住回滚本身
        }
    }

    /// <summary>读回滚记录里被挡的版本号；没有记录返回 <c>null</c>。</summary>
    public static string? ReadBlockedVersion()
    {
        try
        {
            var path = MarkerPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (!line.Substring(0, eq).Trim().Equals("blocked", StringComparison.OrdinalIgnoreCase)) continue;

                var value = line.Substring(eq + 1).Trim();
                return value.Length == 0 ? null : value;
            }

            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>清掉回滚记录（用户装好运行库、或新版本换掉之后由调用方决定是否清）。</summary>
    public static void ClearBlockMarker()
    {
        try
        {
            var path = MarkerPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // 删不掉就留着，只影响"再多跳过一个版本"
        }
    }

    /// <summary>
    /// 记一笔「这个版本在本机瘦包装失败，下次改用完整包重试」（2027-01-01）。
    /// 与 <see cref="WriteBlockMarker"/> 不同：不跳版本，只让选包时丢掉瘦包、保留完整包。
    /// </summary>
    public static void WritePreferFull(string version, string reason)
    {
        try
        {
            var path = PreferFullPath;
            if (string.IsNullOrEmpty(path)) return;

            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir!);

            var text = new StringBuilder()
                .AppendLine("full=" + (version ?? ""))
                .AppendLine("at=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                .AppendLine("reason=" + (reason ?? ""))
                .ToString();

            File.WriteAllText(path, text, Encoding.UTF8);
        }
        catch (Exception)
        {
            // 记不下只是少一层保护，不拦流程
        }
    }

    /// <summary>读「改用完整包」标记里的版本号；没有记录返回 <c>null</c>。</summary>
    public static string? ReadPreferFullVersion()
    {
        try
        {
            var path = PreferFullPath;
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;

            foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var eq = line.IndexOf('=');
                if (eq <= 0) continue;
                if (!line.Substring(0, eq).Trim().Equals("full", StringComparison.OrdinalIgnoreCase)) continue;

                var value = line.Substring(eq + 1).Trim();
                return value.Length == 0 ? null : value;
            }

            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // 兼容旧版回滚时同时留下的两个标记。完整包失败时先清除同版本重试标记。
    public static bool ShouldBlock(string? blocked, string target, string? preferFull) =>
        !string.IsNullOrEmpty(blocked) && CompareVersions(blocked, target) == 0 &&
        (string.IsNullOrEmpty(preferFull) || CompareVersions(preferFull, target) != 0);

    public static void ClearPreferFull()
    {
        try
        {
            var path = PreferFullPath;
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path);
        }
        catch (Exception)
        {
            // 删不掉无妨：只影响恰好同版本的下一次选包
        }
    }

    /// <summary>从安装包文件名里取版本号：<c>ClassSoftwareHub-Setup-dv1.2.4.exe</c> → <c>1.2.4</c>。</summary>
    public static string? VersionFromFileName(string fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return null;
        if (!fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;

        var idx = fileName.IndexOf("-dv", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;

        var version = fileName.Substring(idx + 3, fileName.Length - idx - 3 - 4);
        if (version.EndsWith("-slim", StringComparison.OrdinalIgnoreCase))
            version = version.Substring(0, version.Length - 5);
        return version.Length == 0 ? null : version;
    }

    /// <summary>
    /// 比较两个版本串（<c>1.2.4</c> / <c>1.2.3-insider1.5</c>）：负数表示 a 更旧。
    /// 主版本逐段按数字比；主版本相同时，带 <c>-insider</c> 的算旧，两侧都带就比标签里的数字。
    /// </summary>
    public static int CompareVersions(string? a, string? b)
    {
        var (na, la) = SplitVersion(a);
        var (nb, lb) = SplitVersion(b);

        var len = Math.Max(na.Count, nb.Count);
        for (var i = 0; i < len; i++)
        {
            var x = i < na.Count ? na[i] : 0;
            var y = i < nb.Count ? nb[i] : 0;
            if (x != y) return x.CompareTo(y);
        }

        if (la.Length == 0 && lb.Length == 0) return 0;
        if (la.Length == 0) return 1;     // a 是正式版
        if (lb.Length == 0) return -1;

        var sa = la.Split('.');
        var sb = lb.Split('.');
        var slen = Math.Max(sa.Length, sb.Length);
        for (var i = 0; i < slen; i++)
        {
            if (i >= sa.Length) return -1;
            if (i >= sb.Length) return 1;

            var x = ParseLeadingNumber(sa[i]);
            var y = ParseLeadingNumber(sb[i]);
            if (x != y) return x.CompareTo(y);

            var cx = string.Compare(sa[i], sb[i], StringComparison.OrdinalIgnoreCase);
            if (cx != 0) return cx;
        }

        return 0;
    }

    /// <summary>拆成「主版本数字段」与「- 之后的标签」。空串/非法串按 0 处理。</summary>
    private static (List<int> Numbers, string Label) SplitVersion(string? text)
    {
        var numbers = new List<int>();
        if (string.IsNullOrEmpty(text)) return (numbers, "");

        var value = text!.Trim();
        if (value.StartsWith("dv", StringComparison.OrdinalIgnoreCase)) value = value.Substring(2);
        else if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase)) value = value.Substring(1);

        var dash = value.IndexOf('-');
        var main = dash < 0 ? value : value.Substring(0, dash);
        var label = dash < 0 ? "" : value.Substring(dash + 1);

        foreach (var part in main.Split('.'))
        {
            numbers.Add(ParseLeadingNumber(part));
        }

        return (numbers, label);
    }

    /// <summary>取字符串开头连续的数字（<c>insider12</c> → 12、<c>1.5</c> 由调用方先按 . 拆开）。</summary>
    private static int ParseLeadingNumber(string? part)
    {
        if (string.IsNullOrEmpty(part)) return 0;

        var end = 0;
        while (end < part!.Length && part[end] >= '0' && part[end] <= '9') end++;

        if (end == 0) return 0;
        if (int.TryParse(part.Substring(0, end), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)) return value;
        return 0;
    }

    /// <summary>
    /// 有 <c>.md5</c> 就核对：true=对上了、false=对不上（文件坏了）、null=没有校验文件。
    /// 认两种命名（发版脚本的 <c>X.exe.md5</c> 与老的 <c>X.md5</c>）。
    /// </summary>
    private static bool? VerifyMd5(string packagePath)
    {
        var sidecar = packagePath + ".md5";
        if (!File.Exists(sidecar))
        {
            var replaced = Path.ChangeExtension(packagePath, ".md5");
            if (File.Exists(replaced)) sidecar = replaced;
            else return null;
        }

        string expected;
        try
        {
            expected = ReadExpectedMd5(sidecar);
        }
        catch (Exception)
        {
            return null;   // 校验文件读不了，按"没有校验"处理，别把可用的包判死
        }

        if (expected.Length != 32) return null;

        try
        {
            using (var md5 = MD5.Create())
            using (var stream = File.OpenRead(packagePath))
            {
                var hash = md5.ComputeHash(stream);
                var actual = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
                return string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception)
        {
            return null;   // 文件被占用之类：不武断判定坏包
        }
    }

    /// <summary>校验文件内容形如 <c>&lt;md5&gt;  &lt;文件名&gt;</c>，取第一个 32 位十六进制串。</summary>
    private static string ReadExpectedMd5(string sidecarPath)
    {
        var text = File.ReadAllText(sidecarPath).Trim();
        foreach (var token in text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var clean = token.Trim().ToLowerInvariant();
            if (clean.Length != 32) continue;

            var hex = true;
            foreach (var ch in clean)
            {
                if ((ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f')) continue;
                hex = false;
                break;
            }

            if (hex) return clean;
        }

        return "";
    }
}
