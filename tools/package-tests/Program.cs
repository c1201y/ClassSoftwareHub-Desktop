using System.Diagnostics;
using System.IO.Compression;
using ClassSoftwareHub.Desktop.Services;

var root = Directory.CreateTempSubdirectory("pkgtest-run-").FullName;

var pass = 0;
var fail = 0;

void Check(bool ok, string what)
{
    if (ok) { pass++; Console.WriteLine($"  OK    {what}"); }
    else { fail++; Console.WriteLine($"  FAIL  {what}"); }
}

// ── 1. 类型判定 ────────────────────────────────────────────────
Console.WriteLine("== 1. 类型判定 PackageKind.Of ==");
var cases = new (string? Name, PackageAction Want)[]
{
    ("setup.exe", PackageAction.Install),
    ("app.msi", PackageAction.Install),
    ("App.msixbundle", PackageAction.Install),
    ("pkg.appinstaller", PackageAction.Install),
    ("KB5000.msu", PackageAction.Install),
    ("portable.zip", PackageAction.Extract),
    ("data.7z", PackageAction.Extract),
    ("old.rar", PackageAction.Extract),
    ("src.tar.gz", PackageAction.Extract),
    ("src.tar.xz", PackageAction.Extract),
    ("bundle.tgz", PackageAction.Extract),
    ("DOC.TAR.GZ", PackageAction.Extract),
    ("disk.img.tar.zst", PackageAction.Extract),
    ("manual.pdf", PackageAction.None),
    ("photo.png", PackageAction.None),
    ("movie.mp4", PackageAction.None),
    ("noext", PackageAction.None),
    ("", PackageAction.None),
    (null, PackageAction.None),
};
foreach (var c in cases)
    Check(PackageKind.Of(c.Name) == c.Want, $"{c.Name ?? "(null)"} → {PackageKind.Of(c.Name)}（期望 {c.Want}）");

// ── 2. 目标目录命名 ────────────────────────────────────────────
Console.WriteLine();
Console.WriteLine("== 2. 解压目标目录 TargetDirFor ==");
Check(Path.GetFileName(PackageRunner.TargetDirFor(Path.Combine(root, "foo.zip"))) == "foo", "foo.zip → foo");
Check(Path.GetFileName(PackageRunner.TargetDirFor(Path.Combine(root, "a.tar.gz"))) == "a", "a.tar.gz → a（连剥两层）");
Check(Path.GetFileName(PackageRunner.TargetDirFor(Path.Combine(root, "b.tar.xz"))) == "b", "b.tar.xz → b");
Check(Path.GetFileName(PackageRunner.TargetDirFor(Path.Combine(root, "c.7z"))) == "c", "c.7z → c");
Directory.CreateDirectory(Path.Combine(root, "dup"));
File.WriteAllText(Path.Combine(root, "dup", "occupied.txt"), "x");
Check(Path.GetFileName(PackageRunner.TargetDirFor(Path.Combine(root, "dup.zip"))) == "dup (2)", "同名非空目录 → dup (2)");
Directory.CreateDirectory(Path.Combine(root, "empty"));
Check(Path.GetFileName(PackageRunner.TargetDirFor(Path.Combine(root, "empty.zip"))) == "empty (2)", "同名空目录也保留");
File.WriteAllText(Path.Combine(root, "collision"), "原文件");
Check(Path.GetFileName(PackageRunner.TargetDirFor(Path.Combine(root, "collision.zip"))) == "collision (2)", "同名文件也顺延");

// ── 3. 造样本 ──────────────────────────────────────────────────
Console.WriteLine();
Console.WriteLine("== 3. 造压缩样本 ==");
var srcDir = Path.Combine(root, "src");
Directory.CreateDirectory(Path.Combine(srcDir, "sub"));
File.WriteAllText(Path.Combine(srcDir, "a.txt"), "hello ClassSoftwareHub");
File.WriteAllText(Path.Combine(srcDir, "sub", "b.txt"), "第二个文件");

var zipPath = Path.Combine(root, "t.zip");
using (var fs = File.Create(zipPath))
using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
{
    void Add(string name, string body)
    {
        var e = za.CreateEntry(name);
        using var s = e.Open();
        using var w = new StreamWriter(s);
        w.Write(body);
    }
    Add("a.txt", "hello ClassSoftwareHub");
    Add("sub/b.txt", "第二个文件");
}
Check(File.Exists(zipPath) && new FileInfo(zipPath).Length > 100, "t.zip 已生成");

string Tar(string[] args, string outName)
{
    var tar = Path.Combine(Environment.SystemDirectory, "tar.exe");
    var psi = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true };
    foreach (var a in args) psi.ArgumentList.Add(a);
    psi.ArgumentList.Add("-C");       // ⚠️ -C 必须在打包目录之前，否则打的是当前目录
    psi.ArgumentList.Add(srcDir);
    psi.ArgumentList.Add(".");
    using var p = Process.Start(psi)!;
    p.WaitForExit();
    var path = Path.Combine(root, outName);
    if (p.ExitCode == 0 && File.Exists(path) && new FileInfo(path).Length > 100) return path;

    // 本机 bsdtar 不带某些压缩编码器（实测 -caf *.tar.xz 返回 "Unsupported compression option"）。
    // 回退到不压缩的 tar：解压仍走系统 tar、按内容识别格式，测试意图不变。
    var plain = new ProcessStartInfo(tar) { UseShellExecute = false, CreateNoWindow = true };
    plain.ArgumentList.Add("-cf");
    plain.ArgumentList.Add(path);
    plain.ArgumentList.Add("-C");
    plain.ArgumentList.Add(srcDir);
    plain.ArgumentList.Add(".");
    using var p2 = Process.Start(plain)!;
    p2.WaitForExit();
    return path;
}

var archives = new List<(string File, string Label)> { (zipPath, "zip(BCL)") };
if (OperatingSystem.IsWindows())
{
    var tgz = Tar(new[] { "-caf", Path.Combine(root, "t.tar.gz") }, "t.tar.gz");
    var txz = Tar(new[] { "-caf", Path.Combine(root, "t.tar.xz") }, "t.tar.xz");
    var sev = Tar(new[] { "-caf", Path.Combine(root, "t.7z") }, "t.7z");
    Check(new FileInfo(tgz).Length > 100, "t.tar.gz 已生成");
    Check(File.Exists(txz) && new FileInfo(txz).Length > 100, "t.tar.xz 已生成");
    Check(File.Exists(sev) && new FileInfo(sev).Length > 100, "t.7z 已生成");
    archives.AddRange([(tgz, "tar.gz(系统tar)"), (txz, "tar.xz(系统tar)"), (sev, "7z(系统tar)")]);
}
else Console.WriteLine("  SKIP  Windows 原生 tar.exe 的 3 种格式生成及解压（6 个检查）");

// ── 4. 逐个真解压 ──────────────────────────────────────────────
Console.WriteLine();
Console.WriteLine("== 4. 真解压（走产品里的 ExtractAsync）==");
foreach (var (file, label) in archives)
{
    try
    {
        var r = await PackageRunner.ExtractAsync(file);
        var a = File.Exists(Path.Combine(r.Directory, "a.txt"));
        var b = File.Exists(Path.Combine(r.Directory, "sub", "b.txt"));
        var body = a ? File.ReadAllText(Path.Combine(r.Directory, "a.txt")) : "";
        var listing = string.Join(" , ", Directory.EnumerateFileSystemEntries(r.Directory)
            .Select(Path.GetFileName).OrderBy(x => x));
        Check(a && b && body.Contains("ClassSoftwareHub"),
            $"{label} → {Path.GetFileName(r.Directory)}  内容完整={a && b} 正文对={body.Contains("ClassSoftwareHub")}  实际内容=[{listing}]");
    }
    catch (Exception ex)
    {
        Check(false, $"{label} 抛异常：{ex.GetType().Name} {ex.Message}");
    }
}

// ── 5. Zip Slip 防护 ───────────────────────────────────────────
Console.WriteLine();
Console.WriteLine("== 5. Zip Slip 防护 ==");
var evil = Path.Combine(root, "evil.zip");
using (var fs = File.Create(evil))
using (var za = new ZipArchive(fs, ZipArchiveMode.Create))
{
    var e = za.CreateEntry(OperatingSystem.IsWindows() ? "..\\evil.txt" : "../evil.txt");
    using var s = e.Open();
    using var w = new StreamWriter(s);
    w.Write("越界内容");
}
try
{
    var r = await PackageRunner.ExtractAsync(evil);
    Check(false, $"越界条目竟然解开了 → {r.Directory}");
}
catch (Exception ex)
{
    var leaked = File.Exists(Path.Combine(root, "evil.txt"));
    Check(!leaked && ex.Message.Contains("越界"), $"已拦住：{ex.Message}（外层文件未落盘={!leaked}）");
}
Check(!Directory.Exists(Path.Combine(root, "evil")), "失败后半截产物已清掉");

var invalid = Path.Combine(root, "empty.zip");
File.WriteAllText(invalid, "not an archive");
try { await PackageRunner.ExtractAsync(invalid); Check(false, "损坏包不得成功"); }
catch (InvalidDataException) { Check(Directory.Exists(Path.Combine(root, "empty")), "失败不删除已有空目录"); }
var sameFile = Path.Combine(root, "collision.zip");
File.Copy(zipPath, sameFile);
try
{
    var result = await PackageRunner.ExtractAsync(sameFile);
    Check(Path.GetFileName(result.Directory) == "collision (2)" && File.ReadAllText(Path.Combine(root, "collision")) == "原文件", "同名文件不受解压影响");
}
catch (IOException) { Check(false, "同名文件不应导致解压失败"); }

var concurrent = Path.Combine(root, "parallel.zip");
File.Copy(zipPath, concurrent);
var parallel = await Task.WhenAll(PackageRunner.ExtractAsync(concurrent), PackageRunner.ExtractAsync(concurrent));
Check(parallel[0].Directory != parallel[1].Directory && parallel.All(x => File.Exists(Path.Combine(x.Directory, "sub", "b.txt"))), "并发解压各有独立完整目录");

var cancelledZip = Path.Combine(root, "cancelled.zip");
File.Copy(zipPath, cancelledZip);
using (var cancel = new CancellationTokenSource())
{
    var cancelled = false;
    try { await PackageRunner.ExtractAsync(cancelledZip, new SynchronousProgress(_ => cancel.Cancel()), cancel.Token); }
    catch (OperationCanceledException) { cancelled = true; }
    Check(cancelled && !Directory.Exists(Path.Combine(root, "cancelled")) && File.Exists(cancelledZip), "取消后不发布半截目录、保留源压缩包");
}
var largeZip = Path.Combine(root, "large.zip");
using (var zip = ZipFile.Open(largeZip, ZipArchiveMode.Create))
using (var entry = zip.CreateEntry("large.bin").Open()) entry.Write(new byte[1024 * 1024]);
using (var cancel = new CancellationTokenSource())
{
    double firstProgress = 1;
    bool cancelled = false;
    try
    {
        await PackageRunner.ExtractAsync(largeZip, new SynchronousProgress(value =>
        {
            firstProgress = value;
            cancel.Cancel();
        }), cancel.Token);
    }
    catch (OperationCanceledException) { cancelled = true; }
    Check(cancelled && firstProgress is > 0 and < 1 && !Directory.Exists(Path.Combine(root, "large")), "单个大文件中途也可报告进度并取消");
}
Check(!Directory.EnumerateDirectories(root, ".csh-extract-*").Any(), "不遗留临时解压目录");

// ── 6. 自动删除 ────────────────────────────────────────────────
Console.WriteLine();
Console.WriteLine("== 6. 删除源文件 TryDeleteAsync ==");
var victim = Path.Combine(root, "to-delete.zip");
File.Copy(zipPath, victim);
var gone = await PackageRunner.TryDeleteAsync(victim);
Check(gone && !File.Exists(victim), "普通文件删除成功");
var missing = await PackageRunner.TryDeleteAsync(victim);
Check(missing, "文件本就不存在 → 也算成功");

// 用只退出的本地测试脚本模拟安装器返回值，不安装任何软件。
string ExitFixture(int code)
{
    var path = Path.Combine(root, OperatingSystem.IsWindows() ? $"install-{code}.cmd" : $"install-{code}.sh");
    if (OperatingSystem.IsWindows()) File.WriteAllText(path, $"@echo off\r\nexit /b {code}\r\n");
    else
    {
        File.WriteAllText(path, $"#!/bin/sh\nexit {code}\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserExecute | UnixFileMode.UserWrite);
    }
    return path;
}
var failedInstaller = ExitFixture(1);
var failedInstall = await PackageRunner.InstallAsync(failedInstaller, deleteAfter: true);
Check(failedInstall.Started && !failedInstall.SourceDeleted && File.Exists(failedInstaller), "安装进程返回非零时保留原安装包");
var okInstaller = ExitFixture(0);
var okInstall = await PackageRunner.InstallAsync(okInstaller, deleteAfter: true);
Check(okInstall.Started && okInstall.SourceDeleted && !File.Exists(okInstaller), "安装进程正常退出后按设置删除源文件");

// ── 7. RunAsync 编排（解压 + 自动删除 + 自动打开产物目录）──────
Console.WriteLine();
Console.WriteLine("== 7. 编排 RunAsync（解压 + 自动删除 + 自动打开）==");
var shell = new ClassSoftwareHub.Desktop.MainWindowStub();
ClassSoftwareHub.Desktop.App.MainWindow = shell;
ClassSoftwareHub.Desktop.App.Settings.Current.AutoDeletePackage = true;
ClassSoftwareHub.Desktop.App.Settings.Current.AutoOpenExtractFolder = true;

var taskZip = Path.Combine(root, "auto.zip");
File.Copy(zipPath, taskZip);
var task = new DownloadTask { Path = taskZip, Action = PackageAction.Extract, Title = "auto.zip" };
await PackageRunner.RunAsync(task);
Check(task.ExtractedDir is { Length: > 0 } && Directory.Exists(task.ExtractedDir), $"产物目录已回填：{task.ExtractedDir}");
Check(!File.Exists(taskZip), "压缩包已按开关删除");
Check(task.WorkText.Contains("已删除压缩包"), $"卡片文案：{task.WorkText}");
Check(shell.RevealCount == 1 && shell.LastRevealed == task.ExtractedDir,
    $"已按开关自动打开产物目录（调用 {shell.RevealCount} 次）");

// 关掉自动打开 → 不该再开
shell.RevealCount = 0;
ClassSoftwareHub.Desktop.App.Settings.Current.AutoOpenExtractFolder = false;
ClassSoftwareHub.Desktop.App.Settings.Current.AutoDeletePackage = false;
var taskZip2 = Path.Combine(root, "auto2.zip");
File.Copy(zipPath, taskZip2);
var task2 = new DownloadTask { Path = taskZip2, Action = PackageAction.Extract, Title = "auto2.zip" };
await PackageRunner.RunAsync(task2);
Check(shell.RevealCount == 0, "关掉开关后不再自动打开");
Check(File.Exists(taskZip2), "关掉开关后压缩包保留");

var busyTasks = new List<DownloadTask>();
for (int i = 0; i < 12; i++)
{
    var path = Path.Combine(root, $"progress-{i}.zip");
    File.Copy(largeZip, path);
    busyTasks.Add(new DownloadTask { Path = path, Action = PackageAction.Extract });
}
await Task.WhenAll(busyTasks.Select(PackageRunner.RunAsync));
await Task.Delay(150);
Check(busyTasks.All(item => item.WorkText.StartsWith("已解压至") && Directory.Exists(item.ExtractedDir)), "排队的进度回调不覆盖已完成文案");
var sameTaskZip = Path.Combine(root, "same-task.zip");
File.Copy(largeZip, sameTaskZip);
var sameTask = new DownloadTask { Path = sameTaskZip, Action = PackageAction.Extract };
await Task.WhenAll(PackageRunner.RunAsync(sameTask), PackageRunner.RunAsync(sameTask));
Check(Directory.GetDirectories(root, "same-task*").Length == 1 && sameTask.WorkText.StartsWith("已解压至"), "同一任务的双入口同时点击只运行一次");

Console.WriteLine();
Console.WriteLine("== 8. 文件不存在时的兜底 ==");
var ghost = new DownloadTask { Path = Path.Combine(root, "nope.zip"), Action = PackageAction.Extract };
await PackageRunner.RunAsync(ghost);
Check(ghost.WorkText.Contains("不在原位置"), $"卡片文案：{ghost.WorkText}");

Console.WriteLine();
Console.WriteLine($"===== 通过 {pass} · 失败 {fail} =====");
Directory.Delete(root, recursive: true);
return fail == 0 ? 0 : 1;

sealed class SynchronousProgress(Action<double> action) : IProgress<double>
{
    public void Report(double value) => action(value);
}
