using ClassSoftwareHub.Desktop.Core.Dictionary;
using ClassSoftwareHub.Desktop.Data;
using ClassSoftwareHub.Desktop.Services.LocalProxy;
using System.Text.Json;
using ClassSoftwareHub.Desktop.Services.Usb;
using ClassSoftwareHub.Desktop.Services.HubAi;
using ClassSoftwareHub.Desktop;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Overlay;
using ClassSoftwareHub.Desktop.Services.Updating;
using ClassSoftwareHub.Shared.Updating;

[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

var pass = 0;
var fail = 0;

void Check(bool ok, string what)
{
    if (ok) { pass++; Console.WriteLine($"  OK    {what}"); }
    else { fail++; Console.WriteLine($"  FAIL  {what}"); }
}

{
    // 2027-01-02 上游新修复：直接链接产品规则，不操作进程、注册表或实际网络。
    var auditNow = new DateTime(2027, 1, 2, 8, 2, 0);
    var due = TimePointMatcher.DueToday(auditNow, ["08:02", "08:00", "08:02", "07:58", "08:03", "bad"]);
    var fired = new HashSet<string>();
    var claimed = TimePointMatcher.Claim(due, fired, " rule-a");
    Check(claimed.SequenceEqual([auditNow.AddMinutes(-2), auditNow]) && fired.Count == 2, "多个到点时刻同轮认领、去重、按时间顺序");
    Check(TimePointMatcher.Claim(due, fired, " rule-a").Count == 0, "同日同规则不重复认领");
    Check(TimePointMatcher.Claim(due, fired, " rule-b").Count == 2, "独立规则的记账互不影响");
    fired.Add("2027-01-01 08:00 old");
    for (int i = 0; i < 600; i++) fired.Add($"2027-01-02 08:00 fixture-{i}");
    TimePointMatcher.PruneOtherDays(fired, auditNow);
    Check(fired.Count == 604 && !fired.Any(k => k.StartsWith("2027-01-01")), "仅清除旧日期记账，超过512仍保留当前日");
    Check(SearchIndexText.Clip("  a\t\n  b  ") == "a b", "搜索文本压缩空白");
    Check(SearchIndexText.Clip("A😀B", 2) == "A…" && SearchIndexText.Clip("A😀B", 3) == "A😀…", "搜索摘要不拆 UTF-16 代理对");
    Check(SearchIndexText.Clip(null) == "" && SearchIndexText.Clip("a", 0) == "…", "搜索文本空输入及零长度上限");
    PageFilePlan[] duplicatePlans = [new("d:", PageFileMode.SystemManaged), new("c", PageFileMode.Custom, 1024, 2048), new("C:", PageFileMode.SystemManaged)];
    PageFilePlan[] expectedPlans = [new("C:", PageFileMode.Custom, 1024, 2048), new("D:", PageFileMode.SystemManaged)];
    Check(PageFileRules.SameAs(duplicatePlans, expectedPlans), "分页配置重复盘符按首条归一比较");
    Check(!PageFileRules.SameAs(duplicatePlans, [new("C:", PageFileMode.SystemManaged), new("D:", PageFileMode.SystemManaged)]), "同盘模式不同不可误判相等");
    Check(PageFileRules.Parse(PageFileRules.BuildEntries(duplicatePlans, "C:"), "C:").SequenceEqual(expectedPlans), "分页规则构造解析与首条归一一致（无注册表写入）");
    Check(QrFileShareServer.IsSafeHttpLink("https://example.invalid/中文 空格") && QrFileShareServer.IsSafeHttpLink("http://example.invalid/"), "二维码链接允许合法 http(s) 地址");
    Check(!QrFileShareServer.IsSafeHttpLink("ftp://example.invalid/") && !QrFileShareServer.IsSafeHttpLink("https://example.invalid/\n")
        && !QrFileShareServer.IsSafeHttpLink(null), "二维码链接拒绝其他协议、控制字符与空值（无网络请求）");
}

{
    var fixture = Directory.CreateTempSubdirectory("csh-settings-");
    try
    {
        var path = Path.Combine(fixture.FullName, "settings.json");
        var opts = new JsonSerializerOptions { WriteIndented = true };
        var fresh = SettingsFile.Read<SettingsFixture>(path, opts);
        Check(fresh.Primary == SettingsFile.State.Missing && fresh.Backup == SettingsFile.State.Missing && !fresh.Blocked, "新装缺主文件及备份可使用默认值");
        var saved = new SettingsFixture("kept", 42);
        SettingsFile.Write(path, saved, opts, preserveBackup: false);
        Check(SettingsFile.Read<SettingsFixture>(path, opts).Value == saved, "配置原子保存并读取");
        SettingsFile.Write(path, new SettingsFixture("latest", 43), opts, preserveBackup: false);
        Check(JsonSerializer.Deserialize<SettingsFixture>(File.ReadAllText(path + ".bak")) == saved, "正常保存保留上一份备份");
        File.Delete(path);
        var recovered = SettingsFile.Read<SettingsFixture>(path, opts);
        Check(recovered.Recovered && recovered.Value == saved, "主文件缺失时读取备份而非默认值");
        File.WriteAllText(path, "null");
        recovered = SettingsFile.Read<SettingsFixture>(path, opts);
        Check(recovered.Primary == SettingsFile.State.Corrupt && recovered.Value == saved, "JSON null 同样触发备份恢复");
        File.WriteAllText(path, "{");
        recovered = SettingsFile.Read<SettingsFixture>(path, opts);
        Check(recovered.Recovered && recovered.Value == saved, "损坏主文件从备份恢复");
        var baseline = JsonSerializer.Serialize(new SettingsFixture("default", 0), opts);
        var changed = JsonSerializer.Serialize(new SettingsFixture("new name", 0), opts);
        var merged = SettingsMerge.Merge(baseline, changed, recovered.Json);
        Check(JsonSerializer.Deserialize<SettingsFixture>(merged) == new SettingsFixture("new name", 42),
            "备份恢复与上游保护态合并兼容：保留会话改动及磁盘其他字段");
        SettingsFile.Write(path, new SettingsFixture("after recovery", 44), opts, preserveBackup: recovered.Recovered);
        Check(JsonSerializer.Deserialize<SettingsFixture>(File.ReadAllText(path + ".bak")) == saved,
            "恢复后首次保存不以损坏主文件覆盖好备份");
        SettingsFile.Write(path, new SettingsFixture("second save", 45), opts, preserveBackup: false);
        Check(JsonSerializer.Deserialize<SettingsFixture>(File.ReadAllText(path + ".bak")) == new SettingsFixture("after recovery", 44), "后续保存恢复正常备份轮换");
        Check(!Directory.EnumerateFiles(fixture.FullName, "*.tmp").Any(), "设置保存不遗留临时文件");
        if (OperatingSystem.IsWindows())
        {
            using var held = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var blocked = SettingsFile.Read<SettingsFixture>(path, opts);
            Check(blocked.Blocked && blocked.Value is null, "主文件被占用时不以备份或默认值覆盖");
        }
        else Console.WriteLine("  SKIP  Windows 配置文件独占锁（1 个检查）");
    }
    finally { fixture.Delete(true); }
}

{
    var fixture = Directory.CreateTempSubdirectory("csh-log-");
    try
    {
        var source = Path.Combine(fixture.FullName, "app.log");
        var zip = Path.Combine(fixture.FullName, "sessions.zip");
        File.WriteAllText(source, "本次运行");
        using var active = File.Open(source, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        int skipped = 0;
        var count = LogArchive.Write(zip, [("old/gone.log", source + ".gone"),
            ("current/app.log", source), ("legacy/app.log", source)], _ => skipped++);
        Check(count == 2 && skipped == 1, "跳过消失文件后仍可导出正在写入的日志");
        using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
        Check(archive.Entries.Count == 2 && archive.GetEntry("legacy/app.log") != null, "同名日志按会话分隔");
        using var reader = new StreamReader(archive.GetEntry("current/app.log")!.Open());
        Check(reader.ReadToEnd() == "本次运行", "日志内容往返一致");
    }
    finally { fixture.Delete(true); }
}

{
    var modern = "\uFEFF[2026-10-11 00:13:41.123] [警告] [tray] 检查\r\n  stack";
    var lines = LogReader.Parse(modern + "\n[2026-10-02 14:00:00] legacy", "app");
    Check(lines.Count == 2 && lines[0].IsMultiLine && lines[0].Module == "tray", "BOM、模块标签和堆栈续行");
    Check(lines[1].Module == "app" && lines[1].Time == "2026-10-02 14:00:00", "旧日志保留时间和默认模块");
    var matches = LogReader.Filter(lines, [LogLevel.Warning], "STACK");
    Check(matches.Count == 1 && matches[0].Index == 1, "按级别和续行过滤");
    var stats = LogReader.Compute(lines, matches.Count);
    Check(stats.Total == 2 && stats.Filtered == 1 && stats.Warning == 1 && stats.MultiLineCount == 1, "统计区分总数和过滤结果");
    Check(LogReader.IsExtensionOf(LogReader.Parse(modern,"app"), lines), "追加日志保留旧前缀");
    var detail = "[10:00:00] [信息] [A] head\n" + string.Join('\n', Enumerable.Repeat("  " + new string('x', 100), 512)) + "\n  Exception\n[10:00:01] end";
    long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
    var longStack = LogReader.Parse(detail, "app");
    long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
    Check(longStack.Count == 2 && longStack[0].Level == LogLevel.Error && longStack[0].Raw.EndsWith("  Exception")
        && longStack[1].Message == "end", "长堆栈聚合后保留原文、升级级别及下一条");
    Check(allocated < 8 * 1024 * 1024, "512 行续行不产生平方级临时字符串");
    var path = Path.GetTempFileName();
    try
    {
        File.WriteAllText(path, "one\ntwo\nthree");
        Check(LogReader.ReadTail(path, 100, 2) == ("two\nthree", true), "行数截断");
        Check(LogReader.ReadTail(path, 8, 10) == ("three", true), "字节截断舍弃半行");
        Check(LogReader.ReadTail(path, 9, 10) == ("two\nthree", true), "字节截断正好落在行首时保留完整首行");
        File.WriteAllText(path, "one\r\ntwo\r\nthree\r\n");
        Check(LogReader.ReadTail(path, 100, 2) == ("two\nthree", true), "末尾 CRLF 不挤掉一条完整日志");
        Check(LogReader.ReadTail(path, 100, 3) == ("one\ntwo\nthree", false), "行数恰好达到上限时不标记截断");
    }
    finally { File.Delete(path); }
}

{
    var hash = new string('A', 64);
    var entry = SubmissionRules.Download(" win ", "", " 2 ", " https://example.invalid ", "SHA-256: 0x" + hash, "");
    Check((string)entry["hash"]! == hash && !entry.ContainsKey("kind"), "下载项去除校验前缀，自动类型不写入");
    Check(SubmissionRules.IsHashLike(hash) && !SubmissionRules.IsHashLike(new string('g', 64))
        && !SubmissionRules.IsHashLike("abcd"), "投稿格式检查");
    var item = SubmissionRules.Download("", "", "", "link", "", "manual");
    Check(!item.ContainsKey("hash") && (string)item["kind"]! == "manual", "空校验值省略，保留下载类型");
    var payload = new Dictionary<string, object?> { ["id"] = " app " };
    var file = SubmissionRules.BuildSubmissionFile(payload, new DateTime(2026,12,1,2,3,4), id => id == "app")!.Value;
    using var json = JsonDocument.Parse(file.Text);
    Check(file.Name == "app-20261201-020304.json" && json.RootElement.GetProperty("_原始ID冲突").GetBoolean()
        && payload.Count == 1, "导出冲突标记不污染草稿");
    using var stub = new SubmissionStub();
    using var client = new HttpClient(stub);
    string[] routes = ["https://a.invalid","https://b.invalid"];
    stub.Bodies.Enqueue("html");
    stub.Bodies.Enqueue("""{"success":true,"message":"ok"}""");
    var accepted = await SubmissionTransport.PostAsync(client, routes, 5000, payload);
    Check(accepted.reply?.Success == true && accepted.endpoint == routes[1], "非接口响应切换到下一入口");
    stub.Bodies.Enqueue("""{"error":"invalid"}""");
    var rejected = await SubmissionTransport.PostAsync(client, routes, 5000, payload);
    Check(rejected.reply?.Error == "invalid" && stub.Calls == 3, "已明确拒绝不重复发送");
    var failed = await SubmissionTransport.PostAsync(client, routes, 5000, payload);
    Check(failed.reply == null && failed.endpoint == null && stub.Calls == 5, "超时后交给本地草稿兜底");
    using var explicitReject = new SubmissionStub();
    using var rejectClient = new HttpClient(explicitReject);
    explicitReject.Bodies.Enqueue("""{"success":false,"message":"rejected"}""");
    explicitReject.Bodies.Enqueue("""{"success":true}""");
    var notAccepted = await SubmissionTransport.PostAsync(rejectClient, routes, 5000, payload);
    Check(notAccepted.reply is { Success: false, Message: "rejected" } && notAccepted.endpoint == routes[0]
        && explicitReject.Calls == 1, "布尔 false 也是明确拒绝，不能切换服务器重复提交");
    using var badStatus = new SubmissionStub { Status = System.Net.HttpStatusCode.InternalServerError };
    using var badClient = new HttpClient(badStatus);
    badStatus.Bodies.Enqueue("""{"success":true}""");
    var inconsistent = await SubmissionTransport.PostAsync(badClient, routes, 5000, payload);
    Check(inconsistent.reply is { Success: false } && badStatus.Calls == 1, "HTTP 失败不能被正文的 success:true 当成提交成功");
}

{
    var bounds = new SidebarGeometry(-1920, -100, 1920, 1080);
    Check(bounds.Position("left", 20, 80, -1, 6) == (-1914, 400), "负坐标显示器左侧居中");
    Check(bounds.Position("right", 20, 80, 2, 6) == (-26, 900), "右侧越界限制");
    Check(bounds.Position("bottom", 80, 20, 0.5, 9) == (-1000, 951), "150% 缩放后的底边距");
    Check(bounds.Position("top", 2000, 20, 1, 0) == (-1920, -100), "宽度超限时可用距离归零");
    Check(bounds.Nearest(-960, -98, true) == "top" && bounds.Nearest(-960, -98, false) == "left", "自由贴边与左右限制");
    Check(bounds.Nearest(-2, 978, true) == "right", "等距保留左右优先级");
    Check(SidebarGeometry.Ratio(-1, 10) == 0 && SidebarGeometry.Ratio(20, 10) == 1
        && SidebarGeometry.Ratio(1, 0) == 0.5, "拖动越界与无空间兜底");
    Check(Enumerable.Range(1, 300).Count(SidebarGeometry.SampleDrag) == 13, "300 次移动只生成 13 条位置日志");
}

{
    Check(StartupRules.Window([], false, false, false, true) == (false, true), "新装首启延后显示主窗");
    Check(StartupRules.Window(["--MINIMIZED"], false, false, false, true) == (true, false)
        && !StartupRules.SkipSplash(["--minimized"]), "最小化保留原启动画面策略");
    Check(StartupRules.Window([], true, false, false, false).Hidden
        && StartupRules.Window([], false, true, false, false).Hidden
        && StartupRules.Window([], false, false, true, false).Hidden, "自动重启、审计与右键启动保持隐藏");
    Check(StartupRules.SkipSplash(["--palette"]) && StartupRules.SkipSplash(["--window=qr"])
        && !StartupRules.SkipSplash([]), "独立窗口跳过启动画面");
    const string next = UpdateInstallModes.OnNextLaunch;
    Check(UpdateResume.Decide("unknown", "a", "v2", "v1", _ => throw new Exception()) == PendingAction.Skip,
        "未知安装策略不触碰安装包");
    Check(UpdateResume.Decide(next, "a", "v1", "v1", _ => false) == PendingAction.AlreadyInstalled, "已安装不重复运行");
    Check(UpdateResume.Decide(next, "a", "v2", "v1", _ => false) == PendingAction.Missing, "缺失安装包继续启动");
    Check(UpdateResume.Decide(next, "a", "v2", "v1", _ => true) == PendingAction.Install, "仅可用待装包进入安装流程");
    var flag = Path.GetTempFileName();
    try
    {
        File.WriteAllText(flag, "v2");
        var stamp = File.GetLastWriteTimeUtc(flag);
        Check(!UpdateResume.Tray(flag, stamp.AddMinutes(15), "2", "v", false)
            && !UpdateResume.Tray(flag, stamp.AddSeconds(-1), "2", "v", false), "过期或未来标记不隐藏窗口");
        Check(!UpdateResume.Tray(flag, stamp, "1", "v", false)
            && UpdateResume.Tray(flag, stamp, "2", "v", false) && File.Exists(flag), "预读只认本版本且不消费标记");
        Check(UpdateResume.Tray(flag, stamp, "2", "v", true)
            && !UpdateResume.Tray(flag, stamp, "2", "v", true), "有效重启标记只生效一次");
    }
    finally { File.Delete(flag); }
}

{
    const string pac = "http://127.0.0.1:7000/proxy.pac";
    Check(NetworkRecovery.MatchesPac(pac, 7000) && !NetworkRecovery.MatchesPac(pac, 8000),
        "活动会话只清理同一端口");
    Check(!NetworkRecovery.MatchesPac("http://127.0.0.1:7000/other/proxy.pac", 0)
        && !NetworkRecovery.MatchesPac("https://example.invalid/proxy.pac", 0), "保留其他代理脚本路径");
    Check(!NetworkRecovery.MayRestore(pac, 0, null) && NetworkRecovery.MayRestore(pac, 0, pac),
        "未记录端口的脚本需确认原地址");
    Check(!NetworkRecovery.MayRestore(pac, 0, "http://127.0.0.1:9000/proxy.pac")
        && NetworkRecovery.MayRestore(pac, 7000, null), "授权仅对确认地址生效，活动端口可直接恢复");
    var simulated = pac;
    NetworkRecovery.WriteVerified(pac, "", () => simulated, value => simulated = value);
    Check(simulated == "", "恢复后重读确认");
    try { NetworkRecovery.WriteVerified(pac, "x", () => simulated, value => simulated = value); Check(false, "并发写入"); }
    catch (IOException) { Check(simulated == "", "并发更改后拒绝覆盖"); }
    try { NetworkRecovery.WriteVerified("", pac, () => simulated, _ => { }); Check(false, "静默失败"); }
    catch (IOException) { Check(true, "写入未生效时拒绝报告成功"); }
    var dir = Directory.CreateTempSubdirectory("csh-recovery-");
    try
    {
        var journal = Path.Combine(dir.FullName, "active.json");
        var hosts = Path.Combine(dir.FullName, "hosts");
        var before = "127.0.0.1 localhost"u8.ToArray();
        File.WriteAllBytes(hosts, ProxyHosts.Append(before, ["example.invalid"]));
        File.WriteAllText(journal, "{}");
        try { NetworkRecovery.RecoverHosts(journal, hosts, () => throw new IOException()); }
        catch (IOException) { }
        Check(File.Exists(journal) && File.ReadAllBytes(hosts).SequenceEqual(before), "DNS 刷新失败保留恢复记录");
        var calls = 0;
        NetworkRecovery.RecoverHosts(journal, hosts, () => calls++);
        NetworkRecovery.RecoverHosts(journal, hosts, () => calls++);
        Check(calls == 1 && !File.Exists(journal), "恢复重试成功后不重复执行");
    }
    finally { dir.Delete(true); }
}

{
    Check(MarkdownSyntax.IndentOf(" \t x") == 6, "Markdown 制表符缩进");
    Check(MarkdownSyntax.SplitRow("｜ a | | b ｜").SequenceEqual(["a", "", "b"]), "表格保留空单元格");
    Check(MarkdownSyntax.TryOrderedItem("12) item", out var marker, out var body)
        && marker == "12)" && body == "item" && !MarkdownSyntax.TryOrderedItem("1.2", out _, out _), "有序列表与小数区分");
    Check(ByteDisplay.HumanSize(1023) == "1023 B" && ByteDisplay.SizeText(1024) == "1 KB"
        && ByteDisplay.FormatSize(1048576) == $"{1:0.0#} MB", "文件大小分界及显示精度");
    var outcomes = new HashSet<string>();
    for (int a = 0; a < 3; a++)
        for (int b = 0; b < 2; b++)
            outcomes.Add(string.Join(",", NumberDraw.Draw(5, 3, 2, null, n => n == 3 ? a : b)!));
    Check(outcomes.Count == 6 && !outcomes.Any(x => x[0] == x[2]), "三抽二的六种有序结果等概率且不重复");
    int calls = 0;
    var drawSample = NumberDraw.Draw(-5, 1000000, 3, null, n => { calls++; return n - 1; })!;
    Check(calls == 3 && drawSample.Distinct().Count() == 3 && drawSample.All(x => x >= -5 && x < 999995), "百万号码抽三次只取三次随机数");
    Check(NumberDraw.Draw(1, 4, 2, [1, 1, 4, 9], _ => 0)!.SequenceEqual([2, 3]), "已抽号码去重且忽略范围外记录");
    Check(NumberDraw.Draw(1, 4, 3, [1, 4], _ => 0) == null && NumberDraw.Draw(1, 0, 1, null, _ => 0) == null, "余量不足不返回半组结果");
    var blockedOutcomes = new HashSet<string>();
    for (int i = 0; i < 3; i++)
        for (int j = 0; j < 2; j++)
            blockedOutcomes.Add(string.Join(",", NumberDraw.Draw(-2, 5, 2, [-1, 1, 1, 9], n => n == 3 ? i : j)!));
    Check(blockedOutcomes.Count == 6 && blockedOutcomes.All(x => x.Split(',').All(y => y is "-2" or "0" or "2")), "带已抽记录的三抽二覆盖六种等概率结果且跳过屏蔽号码");
    long beforeDraw = GC.GetAllocatedBytesForCurrentThread();
    var sparse = NumberDraw.Draw(1, 1000000, 3, [2, 8, 1000000], _ => 0)!;
    long drawAllocation = GC.GetAllocatedBytesForCurrentThread() - beforeDraw;
    Check(sparse.SequenceEqual([1,3,4]), "大范围带已抽记录仍按候选序号映射");
    Check(drawAllocation < 128 * 1024, "百万范围只抽三次且有排除项时不分配全量候选池");
    Check(NumberDraw.Draw(int.MaxValue - 2, 3, 3, [int.MaxValue - 1], _ => 0) == null
        && NumberDraw.Draw(int.MaxValue - 2, 3, 2, [int.MaxValue - 1], _ => 0)!.SequenceEqual([int.MaxValue - 2,int.MaxValue]), "int 上界过滤与余量检测");
    var testRandom = new Random(1729);
    bool equivalent = true;
    for (int trial = 0; trial < 400; trial++)
    {
        int lo = testRandom.Next(-30, 30), size = testRandom.Next(1, 60);
        var excluded = Enumerable.Range(0, testRandom.Next(0, size + 3))
            .Select(_ => testRandom.Next(lo - 2, lo + size + 2)).ToArray();
        var list = Enumerable.Range(lo, size).Where(n => !excluded.Contains(n)).ToList();
        int k = testRandom.Next(0, list.Count + 1), seed = testRandom.Next();
        var referenceRandom = new Random(seed);
        var actualRandom = new Random(seed);
        for (int i = 0; i < k; i++)
        {
            int j = i + referenceRandom.Next(list.Count - i);
            (list[i], list[j]) = (list[j], list[i]);
        }
        equivalent &= NumberDraw.Draw(lo, size, k, excluded, actualRandom.Next)!.SequenceEqual(list.Take(k));
    }
    Check(equivalent, "400 组随机输入与全候选池 Fisher-Yates 的选取顺序完全一致");
}

{
    var path = Path.GetTempFileName();
    try
    {
        const string first = "[10:01:00] [警告] [A] one";
        var all = LogReader.Parse(first, "app");
        var view = new List<LogEntry>();
        File.WriteAllText(path, first + "\n[10:01:01] [警告] [A] two\n[10:01:02] [警告] [A] three");
        Check(LogReader.TryAppend(path, 4096, 20, all, view, null, "two")
            && all.Select(e => e.Index).SequenceEqual([1, 2, 3]) && view.Single().Index == 2,
            "日志续读编号连续且新增行批量筛选");
        Check(!LogReader.TryAppend(path, 4096, 20, all, view, null, "") && all.Count == 3, "相同尾部不重复追加");
        File.AppendAllText(path, "\n[10:01:03] [警告] [A] four");
        Check(!LogReader.TryAppend(path, 4096, 2, all, view, null, "") && all.Count == 3, "截断后交给完整重读");
        File.WriteAllText(path, File.ReadAllText(path).Replace("one", "zero"));
        Check(!LogReader.TryAppend(path, 4096, 20, all, view, null, "") && view.Count == 1, "日志改写后不混入新旧记录");
    }
    finally { File.Delete(path); }
}

Dictionary<string, string> Map(params (string Key, string Value)[] items)
{
    var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    foreach (var (k, v) in items) d[k] = v;
    return d;
}

// ── 1. 功能开关规则 ────────────────────────────────────────────
Console.WriteLine("== 1. FeatureGate.Evaluate 规则 ==");
Check(!FeatureGate.Evaluate(null, FeatureGateKeys.SidebarV2), "空配置 → 全关");
Check(!FeatureGate.Evaluate(Map(), FeatureGateKeys.Master), "总开关缺失 → 关");
Check(!FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "off")), FeatureGateKeys.SidebarV2), "总开关 off → 子项全关");
Check(!FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "maybe")), FeatureGateKeys.SidebarV2), "总开关损坏值 → 关");
Check(FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "ON")), FeatureGateKeys.Master), "总开关大小写不敏感 → 开");
Check(FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "on")), FeatureGateKeys.SidebarV2), "总开 + 未单独设置 → 侧栏新版默认开");
Check(!FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "on")), FeatureGateKeys.Island), "总开 + 未单独设置 → 灵动岛默认关");
Check(FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "on"), (FeatureGateKeys.Island, "on")), FeatureGateKeys.Island), "总开 + 灵动岛 on → 开");
Check(!FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "on"), (FeatureGateKeys.SidebarV2, "off")), FeatureGateKeys.SidebarV2), "总开 + 侧栏新版显式 off → 关");
Check(!FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "on"), (FeatureGateKeys.Island, "garbage")), FeatureGateKeys.Island), "子项损坏值 → 关");
Check(!FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "on")), "no.such.key"), "未登记键 → 关");
Check(!FeatureGate.Evaluate(Map((FeatureGateKeys.Master, "on")), ""), "空键 → 关");
Check(FeatureGate.Evaluate(Map(("MASTER", "on")), FeatureGateKeys.Master), "键名大小写不敏感（MASTER 视为总开关）");

Console.WriteLine();
Console.WriteLine("== 2. 开关清单与写入 ==");
var keys = FeatureGateCatalog.All.Select(d => d.Key).ToList();
Check(keys.Count == 8 && keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 8, $"清单 8 项且键唯一（实际 {keys.Count}）");
Check(FeatureGateCatalog.All.Count(d => d.DefaultOn) == 1
      && FeatureGateCatalog.All.Single(d => d.DefaultOn).Key == FeatureGateKeys.SidebarV2, "只有侧栏新版默认开");
Check(FeatureGateCatalog.All.All(d => d.Description.Length is > 0 and <= 20), "每项说明 ≤20 字");
Check(FeatureGateCatalog.All.All(d => d.Glyph.Length == 1 && d.Glyph[0] is >= '\uE700' and <= '\uE9FF'), "字形码均在 E7/E8/E9 段");
Check(FeatureGateCatalog.Find("SIDEBAR.V2")?.Key == FeatureGateKeys.SidebarV2, "Find 大小写不敏感");
Check(FeatureGateCatalog.Find("nope") is null, "Find 未知键返回 null");

App.Settings.Current.FeatureSwitches = null;
App.Settings.SaveCount = 0;
FeatureGate.SetEnabled(FeatureGateKeys.Island, true);
Check(App.Settings.Current.FeatureSwitches is { Count: 1 }
      && App.Settings.Current.FeatureSwitches[FeatureGateKeys.Island] == "on", "SetEnabled(true) 写入 on 并初始化字典");
Check(App.Settings.SaveCount == 1, "SetEnabled 触发一次保存");
FeatureGate.SetEnabled(FeatureGateKeys.Island, false);
Check(App.Settings.Current.FeatureSwitches![FeatureGateKeys.Island] == "off" && App.Settings.SaveCount == 2, "SetEnabled(false) 写入 off 并保存");

Console.WriteLine();
Console.WriteLine("== 3. FeatureSwitchMapConverter 容错 ==");
var opt = new JsonSerializerOptions { Converters = { new FeatureSwitchMapConverter() } };
var rt = JsonSerializer.Serialize(Map(("master", "on"), ("entry.island", "off")), opt);
var back = JsonSerializer.Deserialize<Dictionary<string, string>>(rt, opt)!;
Check(back["master"] == "on" && back["entry.island"] == "off", "往返读写正常");
Check(back.ContainsKey("MASTER") && back.ContainsKey("ENTRY.ISLAND"), "读回字典大小写不敏感");

var weird = JsonSerializer.Deserialize<Dictionary<string, string>>(
    """{"master":true,"sidebar.v2":false,"a":3,"b":{"x":1},"c":[1,2],"d":null,"": "on"}""", opt)!;
Check(weird["master"] == "on" && weird["sidebar.v2"] == "off", "布尔值映射为 on/off");
Check(weird["a"] == "off" && weird["b"] == "off" && weird["c"] == "off" && weird["d"] == "off", "数字/对象/数组/null 一律当 off");
Check(!weird.ContainsKey(""), "空键丢弃");
var arr = JsonSerializer.Deserialize<Dictionary<string, string>>("[1,2,3]", opt)!;
Check(arr.Count == 0, "整张表被写成数组 → 空表不抛");
var scalar = JsonSerializer.Deserialize<Dictionary<string, string>>("42", opt)!;
Check(scalar.Count == 0, "整张表被写成标量 → 空表不抛");

// ── 4. UrlGuard ───────────────────────────────────────────────
Console.WriteLine();
Console.WriteLine("== 4. UrlGuard 公网/内网判定 ==");
Check(UrlGuard.IsPublicHttp("https://example.com/a", out _), "公网 https 允许");
Check(UrlGuard.IsPublicHttp("http://8.8.8.8/x", out _), "公网 IP 允许");
Check(!UrlGuard.IsPublicHttp("http://localhost:8080", out _), "localhost 拒绝");
Check(!UrlGuard.IsPublicHttp("http://127.0.0.1/", out _), "127.0.0.1 拒绝");
Check(!UrlGuard.IsPublicHttp("http://10.0.0.1/", out _), "10/8 拒绝");
Check(!UrlGuard.IsPublicHttp("http://192.168.1.1/", out _), "192.168/16 拒绝");
Check(!UrlGuard.IsPublicHttp("http://172.16.0.1/", out _), "172.16/12 拒绝");
Check(UrlGuard.IsPublicHttp("http://172.32.0.1/", out _), "172.32 属公网允许");
Check(!UrlGuard.IsPublicHttp("ftp://example.com", out _), "非 http 协议拒绝");
Check(!UrlGuard.IsPublicHttp("", out _), "空地址拒绝");
Check(UrlGuard.IsLoopbackHttp("http://127.0.0.1:11434"), "127.0.0.1 可作本地回环");
Check(UrlGuard.IsLoopbackHttp("http://localhost:8080"), "localhost 可作本地回环");
Check(!UrlGuard.IsLoopbackHttp("http://192.168.1.2"), "内网地址不算回环");

// ── 5. ReleaseTagRules ────────────────────────────────────────
Console.WriteLine();
Console.WriteLine("== 5. ReleaseTagRules 发版规则 ==");
Check(ReleaseTagRules.LooksPrerelease("dv1.2.5-insider1.1"), "insider tag 判为预发布");
Check(ReleaseTagRules.LooksPrerelease("dv1.2.0-BETA1"), "beta 判为预发布");
Check(ReleaseTagRules.LooksPrerelease("dv1.2.0-rc.1"), "rc 判为预发布");
Check(!ReleaseTagRules.LooksPrerelease("dv1.2.5"), "正式 tag 不是预发布");
Check(!ReleaseTagRules.LooksPrerelease("win7-dv1.0.0"), "win7- 前缀不误判");
Check(!ReleaseTagRules.LooksPrerelease(null) && !ReleaseTagRules.LooksPrerelease(""), "空 tag 不是预发布");
Check(ReleaseTagRules.IsSafeAssetName("ClassSoftwareHub-Setup-1.2.5.exe"), "普通资产名允许");
Check(!ReleaseTagRules.IsSafeAssetName("..\\evil.exe") && !ReleaseTagRules.IsSafeAssetName("a/b.exe"), "路径穿越拒绝");
Check(!ReleaseTagRules.IsSafeAssetName("a%b.exe") && !ReleaseTagRules.IsSafeAssetName("a!b.exe") && !ReleaseTagRules.IsSafeAssetName("a^b.exe"), "cmd 元字符拒绝");
Check(!ReleaseTagRules.IsSafeAssetName("") && !ReleaseTagRules.IsSafeAssetName(new string('a', 200)), "空名/超长拒绝");

// ── 6. AppUri ─────────────────────────────────────────────────
Console.WriteLine();
Console.WriteLine("== 6. AppUri 应用链接解析 ==");
var u1 = AppUri.Parse("csh://settings/update");
Check(u1 is { Kind: AppUriKind.Settings, Target: "update" }, "csh://settings/update 解析");
var u2 = AppUri.Parse("CSH://Page/downloads");
Check(u2 is { Kind: AppUriKind.Page, Target: "downloads" }, "大小写不敏感");
var u3 = AppUri.Parse("csh:tool/function-plot");
Check(u3 is { Kind: AppUriKind.Tool, Target: "function-plot" }, "缺双斜杠也接受");
var u4 = AppUri.Parse("ms-settings:windowsupdate");
Check(u4 is { Kind: AppUriKind.System, Target: "windowsupdate" }, "系统设置链接原样交出");
Check(AppUri.Parse("https://example.com") is null, "非 csh:// 拒绝");
Check(AppUri.Parse("csh://unknown/abc") is null, "未知用途拒绝");
Check(AppUri.Parse("csh://settings/") is null, "缺标识拒绝");
Check(AppUri.Parse("") is null && AppUri.Parse(null) is null, "空串/null 拒绝");
Check(AppUri.Parse(AppUri.ForArticle("clear-c")) is { Kind: AppUriKind.Article, Target: "clear-c" }, "构造 → 解析往返一致");

// ── 7. LruCache（图标内存缓存容器，清单 05）────────────────────
Console.WriteLine();
Console.WriteLine("== 7. LruCache 有上限 LRU ==");
var lru = new LruCache<string, int>(3);
lru.Set("a", 1); lru.Set("b", 2); lru.Set("c", 3);
Check(lru.Count == 3, "容量内保留全部 3 项");
Check(lru.TryGet("a", out var va) && va == 1, "读取返回值");
lru.Set("d", 4);
Check(lru.Count == 3, "超出容量后仍为 3 项");
Check(!lru.TryGet("b", out _), "最久未用的 b 被淘汰");
Check(lru.TryGet("a", out _) && lru.TryGet("c", out _) && lru.TryGet("d", out _), "刚被访问过的 a 与较新的 c/d 保留");
lru.Set("c", 30);
Check(lru.TryGet("c", out var vc) && vc == 30 && lru.Count == 3, "覆盖已有键更新值且不增项");
Check(lru.Remove("c") && !lru.TryGet("c", out _), "Remove 删除指定项");
lru.Set("e", 5); lru.Set("f", 6);
var removedCount = lru.RemoveWhere(k => k == "e" || k == "f");
Check(removedCount == 2 && !lru.TryGet("e", out _) && !lru.TryGet("f", out _), "RemoveWhere 按条件批量删除");
lru.Clear();
Check(lru.Count == 0, "Clear 清空");
var stress = new LruCache<int, int>(64);
for (var i = 0; i < 5000; i++) stress.Set(i % 500, i);
Check(stress.Count == 64, $"大量写入后仍不超过容量（实际 {stress.Count}）");
Check(stress.TryGet(499, out _), "最近写入的项仍在缓存");
var threads = Enumerable.Range(0, 8).Select(t => Task.Run(() =>
{
    for (var i = 0; i < 2000; i++) stress.Set((t * 100 + i) % 300, i);
})).ToArray();
await Task.WhenAll(threads);
Check(stress.Count <= 64, $"8 线程并发写入后不超容量（实际 {stress.Count}）");

// ── 8. 版本比较与回滚候选（清单 05/更新链路共用）─────────────────
Console.WriteLine();
Console.WriteLine("== 8. VersionCompare / RollbackCache 版本规则 ==");
Check(VersionCompare.Compare("1.2.5", "1.2.5") == 0, "同版本相等");
Check(VersionCompare.Compare("1.2.5", "1.2.4") > 0, "1.2.5 > 1.2.4");
Check(VersionCompare.Compare("1.2.5-insider1.1", "1.2.5") < 0, "预览版 < 同号正式版");
Check(VersionCompare.Compare("1.2.5-insider1.1", "1.2.5-insider1.2") < 0, "预览迭代 1.1 < 1.2");
Check(VersionCompare.Compare("1.2.5-insider1.9", "1.2.5-insider1.10") < 0, "预览迭代按数字比（9 < 10）");
Check(VersionCompare.Compare("dv1.2.5-insider1.1", "1.2.5-insider1.1") == 0, "dv 前缀等价");
Check(VersionCompare.Compare("v1.2.3", "1.2.3") == 0, "v 前缀等价");
Check(VersionCompare.Compare("1.2", "1.2.0") == 0, "缺段补 0");
Check(VersionCompare.Compare("1.3", "1.2.9") > 0, "1.3 > 1.2.9");
Check(VersionCompare.IsNewer("1.2.5", "1.2.4") && !VersionCompare.IsNewer("1.2.4", "1.2.4"), "IsNewer 语义");
Check(VersionCompare.Compare("1.0.0", null) > 0 && VersionCompare.Compare(null, "1.0.0") < 0, "空版本按 0 处理");
Check(UpdateChannels.Parse("insider") == UpdateChannel.Insider && UpdateChannels.Parse("INSIDER") == UpdateChannel.Insider, "通道解析大小写不敏感");
Check(UpdateChannels.Parse("") == UpdateChannel.Stable && UpdateChannels.Parse(null) == UpdateChannel.Stable && UpdateChannels.Parse("bogus") == UpdateChannel.Stable, "未知通道回退正式版");
Check(UpdateChannels.ToText(UpdateChannel.Insider) == "insider" && UpdateChannels.ToText(UpdateChannel.Stable) == "stable", "通道序列化");

Check(RollbackCache.VersionFromFileName("ClassSoftwareHub-Setup-dv1.2.4.exe") == "1.2.4", "从完整包文件名取版本");
Check(RollbackCache.VersionFromFileName("ClassSoftwareHub-Setup-dv1.2.5-insider1.1.exe") == "1.2.5-insider1.1", "从预览包文件名取版本");
Check(RollbackCache.VersionFromFileName("ClassSoftwareHub-Setup-slim-dv1.2.4.exe") == "1.2.4", "瘦包文件名也取出版本");
Check(RollbackCache.VersionFromFileName("Setup-dv1.3.0-slim.exe") == "1.3.0" && RollbackCache.VersionFromFileName("Setup-slim-m1-dv1.3.0.exe") == "1.3.0", "本地与发布瘦包解析同一版本");
Check(RollbackCache.VersionFromFileName("x-DV1.0.0.EXE") == "1.0.0", "大小写不敏感");
Check(RollbackCache.VersionFromFileName("ClassSoftwareHub-Setup-1.2.4.exe") is null, "无 -dv 标记返回 null");
Check(RollbackCache.VersionFromFileName("ClassSoftwareHub-Setup-dv1.2.4.zip") is null, "非 exe 返回 null");
Check(RollbackCache.VersionFromFileName("") is null && RollbackCache.VersionFromFileName(null!) is null, "空名返回 null");

Check(RollbackCache.CompareVersions("1.2.4", "1.2.5") < 0, "回滚比较：1.2.4 旧于 1.2.5");
Check(RollbackCache.CompareVersions("1.2.5", "1.2.5") == 0, "回滚比较：同版本相等");
Check(RollbackCache.CompareVersions("1.2.5-insider1.1", "1.2.5") < 0, "回滚比较：预览旧于正式");
Check(RollbackCache.CompareVersions("1.2.5-insider1.1", "1.2.5-insider1.2") < 0, "回滚比较：预览迭代递增");
Check(RollbackCache.CompareVersions("1.2.5-insider1.10", "1.2.5-insider1.9") > 0, "回滚比较：迭代数字按数值比");
Check(RollbackCache.CompareVersions(null, "1.0.0") < 0 && RollbackCache.CompareVersions("1.2.4", null) > 0, "回滚比较：空值按 0 处理");

// ── 8.1 安装形态与更新选包候选（2027-01-01）────────────────────────
Console.WriteLine();
Console.WriteLine("== 8.1 安装形态（runtimeconfig）与更新候选清单 ==");
Check(InstallLayout.ClassifyRuntimeConfig("{\"runtimeOptions\":{\"includedFrameworks\":[{\"name\":\"Microsoft.NETCore.App\"}]}}") == InstallForm.Full,
    "runtimeconfig includedFrameworks 判完整包");
Check(InstallLayout.ClassifyRuntimeConfig("{\"runtimeOptions\":{\"frameworks\":[{\"name\":\"Microsoft.NETCore.App\"}]}}") == InstallForm.Slim,
    "runtimeconfig frameworks 判瘦包");
Check(InstallLayout.ClassifyRuntimeConfig(null) == InstallForm.Unknown && InstallLayout.ClassifyRuntimeConfig("{}") == InstallForm.Unknown,
    "无法识别的 runtimeconfig 返回 Unknown");
{
    var layoutDir = Directory.CreateTempSubdirectory("csh-layout-");
    try
    {
        File.WriteAllText(Path.Combine(layoutDir.FullName, InstallLayout.RuntimeConfigName), "{\"runtimeOptions\":{\"frameworks\":[]}}");
        File.WriteAllText(Path.Combine(layoutDir.FullName, "coreclr.dll"), "");
        File.WriteAllText(Path.Combine(layoutDir.FullName, "hostfxr.dll"), "");
        File.WriteAllText(Path.Combine(layoutDir.FullName, "hostpolicy.dll"), "");
        Check(InstallLayout.Detect(layoutDir.FullName) == InstallForm.Unknown, "混装目录不可继续瘦包更新");
        File.Delete(Path.Combine(layoutDir.FullName, InstallLayout.RuntimeConfigName));
        Check(InstallLayout.IsSelfContained(layoutDir.FullName), "缺 runtimeconfig 时三件套齐全回退判完整包");
        File.Delete(Path.Combine(layoutDir.FullName, "coreclr.dll"));
        Check(InstallLayout.Detect(layoutDir.FullName) == InstallForm.Unknown, "残缺目录不误判为完整包");
    }
    finally { layoutDir.Delete(true); }
}

UpdatePackage Pkg(string name) => new(name, new Uri("https://example.com/" + name), 100, "", "");
UpdatePackage slimPkg = Pkg("ClassSoftwareHub-Setup-slim-m1-dv1.3.0.exe");
UpdatePackage fullPkg = Pkg("ClassSoftwareHub-Setup-dv1.3.0.exe");
UpdatePackage[] bothPkgs = [slimPkg, fullPkg];
Check(UpdateCandidatePicker.IsSlimName("a-slim-b.exe") && !UpdateCandidatePicker.IsSlimName("ClassSoftwareHub-Setup-dv1.3.0.exe"), "瘦包按文件名 -slim 识别");
var cand = UpdateCandidatePicker.Pick(bothPkgs, runtimeReady: true, currentIsSelfContained: false, migrationAllowed: true, preferFull: false);
Check(cand.Count == 2 && cand[0] == slimPkg && cand[1] == fullPkg, "瘦包机 + 运行库齐 → 瘦包 → 完整包");
cand = UpdateCandidatePicker.Pick(bothPkgs, runtimeReady: false, currentIsSelfContained: false, migrationAllowed: true, preferFull: false);
Check(cand.Count == 1 && cand[0] == fullPkg, "运行库不齐 → 只给完整包");
cand = UpdateCandidatePicker.Pick(bothPkgs, runtimeReady: true, currentIsSelfContained: true, migrationAllowed: true, preferFull: false);
Check(cand.Count == 2 && cand[0] == slimPkg && cand[1] == fullPkg, "完整包机 + 运行库齐 + 新版本 → 瘦包在前（迁移）");
cand = UpdateCandidatePicker.Pick(bothPkgs, runtimeReady: true, currentIsSelfContained: true, migrationAllowed: false, preferFull: false);
Check(cand.Count == 1 && cand[0] == fullPkg, "完整包机 + 旧版本 → 不迁移，只给完整包");
cand = UpdateCandidatePicker.Pick(bothPkgs, runtimeReady: true, currentIsSelfContained: false, migrationAllowed: true, preferFull: true);
Check(cand.Count == 1 && cand[0] == fullPkg, "标记改用完整包 → 只给完整包");
cand = UpdateCandidatePicker.Pick([slimPkg], runtimeReady: false, currentIsSelfContained: true, migrationAllowed: true, preferFull: false);
Check(cand.Count == 0, "只有瘦包且本机跑不了 → 空清单（不能报已是最新）");
cand = UpdateCandidatePicker.Pick([slimPkg], runtimeReady: true, currentIsSelfContained: false, migrationAllowed: true, preferFull: false);
Check(cand.Count == 1 && cand[0] == slimPkg, "瘦包机 + 只有瘦包 → 仍可用");
cand = UpdateCandidatePicker.Pick([fullPkg], runtimeReady: false, currentIsSelfContained: true, migrationAllowed: true, preferFull: false);
Check(cand.Count == 1 && cand[0] == fullPkg, "只有完整包 → 总是可用");
cand = UpdateCandidatePicker.Pick([], runtimeReady: true, currentIsSelfContained: true, migrationAllowed: true, preferFull: false);
Check(cand.Count == 0, "无安装包 → 空清单");
var oldSlim = Pkg("Setup-slim-dv1.4.0.exe");
Check(!UpdateCandidatePicker.Pick([oldSlim], true, true, true, false).Any(), "完整包拒绝旧迁移器");
Check(UpdateCandidatePicker.Pick([oldSlim], true, false, true, false).Single() == oldSlim, "瘦包升级保留旧命名兼容");
Check(UpdateCandidatePicker.Pick([slimPkg,fullPkg], true, true, true, true).Single() == fullPkg, "迁移失败保留同版本完整包");
var cpu = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture;
var other = cpu == System.Runtime.InteropServices.Architecture.X64 ? "arm64" : "x64";
Check(!UpdateCandidatePicker.Pick([Pkg($"Setup-{other}.exe")], true, false, true, false).Any(), "拒绝纯异架构发布");
var nativeSlim = Pkg($"Setup-{cpu}-slim-m1-dv1.3.0.exe");
Check(UpdateCandidatePicker.Pick([fullPkg,nativeSlim], true, true, true, false).SequenceEqual(new[]{nativeSlim,fullPkg}), "同架构瘦包保留中性完整包");
Check(RollbackCache.MatchesOutcome("id 37", "id", out var resultCode) && resultCode == 37, "安装结果匹配本次 ID");
Check(!RollbackCache.MatchesOutcome("old 1", "id", out _) && !RollbackCache.MatchesOutcome("2", "id", out _), "忽略迟到或无 ID 的旧结果");
Check(RollbackCache.MatchesOutcome("3010", null, out var legacyCode) && legacyCode == 3010, "旧安装结果兼容");
Check(!RollbackCache.MatchesOutcome("id invalid", "id", out _), "无效结果不封锁版本");
var instant = DateTime.UtcNow;
Check(!RollbackCache.ShouldBlock("2.0", "2.0", "2.0") && RollbackCache.ShouldBlock("2.0", "2.0", "2.1") && RollbackCache.ShouldBlock("2.0", "2.0", null), "同版本重试优先，完整包失败后恢复跳过");
Check(!RollbackCache.ShouldExpire(instant, instant.AddMinutes(-2)) && RollbackCache.ShouldExpire(instant, instant.AddDays(-2)), "安装中的记录保留，超时记录过期");


// ── 9. 边界补充（AppUri / UrlGuard / 转换器）────────────────────
Console.WriteLine();
Console.WriteLine("== 9. 解析与守卫边界 ==");
Check(AppUri.Parse("  csh://settings/update  ") is { Kind: AppUriKind.Settings, Target: "update" }, "首尾空白被裁掉");
Check(AppUri.Parse("\"csh://page/downloads\"") is { Kind: AppUriKind.Page, Target: "downloads" }, "双引号包裹也认");
Check(AppUri.Parse("csh://settings/appearance/theme") is { Kind: AppUriKind.Settings, Target: "appearance/theme" }, "两级标识保留");
Check(AppUri.Parse("csh://settings") is null, "缺标识返回 null");
Check(AppUri.Parse("MS-SETTINGS:display") is { Kind: AppUriKind.System, Target: "display" }, "系统设置协议大小写不敏感");
Check(AppUri.Parse("ms-settings:") is { Kind: AppUriKind.System, Target: "" }, "空系统标识原样交出（由系统判断）");
Check(AppUri.Parse("csh://page/downloads/extra") is { Kind: AppUriKind.Page, Target: "downloads/extra" }, "页面标识可带额外段");
Check(AppUri.Parse("http://example.com") is null && AppUri.Parse("csh:") is null, "非应用链接与空协议拒绝");

Check(!UrlGuard.IsPublicHttp("https://127.0.0.1:8080/x", out _), "回环 IP 带端口仍拒绝");
Check(!UrlGuard.IsPublicHttp("https://[::1]/", out _), "IPv6 回环拒绝");
Check(!UrlGuard.IsPublicHttp("https://[fe80::1]/", out _), "IPv6 链路本地拒绝");
Check(!UrlGuard.IsPublicHttp("https://[fd00::1]/", out _), "IPv6 ULA 拒绝");
Check(UrlGuard.IsPublicHttp("https://[2001:4860:4860::8888]/", out _), "IPv6 公网允许");
Check(!UrlGuard.IsPublicHttp("https://169.254.1.1/", out _), "169.254/16 拒绝");
Check(!UrlGuard.IsPublicHttp("https://100.64.0.1/", out _), "100.64/10 拒绝");
Check(!UrlGuard.IsPublicHttp("https://172.31.255.255/", out _), "172.31 拒绝");
Check(UrlGuard.IsPublicHttp("https://172.32.0.1/", out _), "172.32 允许");
Check(UrlGuard.IsPublicHttp("https://223.5.5.5/", out _), "公网 DNS 允许");
Check(!UrlGuard.IsPublicHttp("https://224.0.0.1/", out _), "组播拒绝");
Check(!UrlGuard.IsPublicHttp("https://0.0.0.0/", out _), "0.0.0.0 拒绝");
Check(!UrlGuard.IsPublicHttp("https://198.18.0.1/", out _), "198.18/15 基准网拒绝");
Check(UrlGuard.IsLoopbackHttp("https://[::1]:3000") && !UrlGuard.IsLoopbackHttp("ftp://127.0.0.1"), "回环判断含 IPv6 与协议限制");

var dup = JsonSerializer.Deserialize<Dictionary<string, string>>(
    "{\"master\":\"on\",\"MASTER\":\"off\"}", opt)!;
Check(dup.Count == 1 && dup["master"] == "off", "大小写重复键后者覆盖前者");
var spaced = JsonSerializer.Deserialize<Dictionary<string, string>>(
    "{\"master\":\" on \"}", opt)!;
Check(!FeatureGate.Evaluate(spaced, FeatureGateKeys.Master), "带空格的 on 不视为开启（宁缺勿开）");

// ── 10. 灵动岛：锚点与长按闸门（清单 17、18）────────────────────
Console.WriteLine();
Console.WriteLine("== 10. 灵动岛定位与长按 ==");
Check(IslandAnchors.Place("top-center", 0, 0, 1920, 1040, 120, 34) == (900, 0), "顶部居中");
Check(IslandAnchors.Place("left-center", 0, 0, 1920, 1040, 120, 34) == (0, 503), "左侧居中");
Check(IslandAnchors.Place("right-center", 0, 0, 1920, 1040, 120, 34) == (1800, 503), "右侧居中");
Check(IslandAnchors.Place("top-left", 0, 0, 1920, 1040, 120, 34) == (0, 0), "左上角");
Check(IslandAnchors.Place("top-right", 0, 0, 1920, 1040, 120, 34) == (1800, 0), "右上角");
Check(IslandAnchors.Place("nonsense", 0, 0, 1920, 1040, 120, 34) == (900, 0), "认不出的锚点回顶部居中");
Check(IslandAnchors.Place("top-right", 100, 50, 1920, 1040, 120, 34) == (1900, 50), "带偏移的工作区（任务栏在左侧）也算对");
Check(IslandAnchors.Clamp(-50, -50, 120, 34, 0, 0, 1920, 1040) == (0, 0), "夹回左上");
Check(IslandAnchors.Clamp(5000, 5000, 120, 34, 0, 0, 1920, 1040) == (1800, 1006), "夹回右下");

long now = 1000;
var gate = new LongPressGate(() => now);
gate.Down(10, 10);
now += 400;
Check(gate.Up(), "1.25 秒内松手 = 单击");

gate.Down(10, 10);
now += 1249;
Check(!gate.Due(), "差 1ms 还不算长按");
now += 1;
Check(gate.Due(), "满 1250ms 触发长按");
Check(!gate.Due(), "长按只触发一次");
Check(!gate.Up(), "长按后的松手不算单击");

gate.Down(10, 10);
gate.Move(40, 10);
Check(!gate.Due() && !gate.Up(), "移出阈值就取消（既不长按也不单击）");

gate.Down(10, 10);
Check(gate.Move(14, 14), "阈值内的小抖动仍算按住");
now += 1300;
Check(gate.Due(), "抖过之后到点仍能长按");

gate.Down(10, 10);
gate.Cancel();
Check(!gate.Up() && !gate.Due(), "取消后什么都不算");

Check(InteractionRules.CanDeliver(1, 1, 10, false), "前台放映轻点有效");
Check(!InteractionRules.CanDeliver(1, 2, 10, false), "切换窗口后丢弃旧动作");
Check(!InteractionRules.CanDeliver(1, 1, 181, false), "丢弃过期手势");
Check(!InteractionRules.CanDeliver(1, 1, 20, true), "画笔模式禁止补发");
Check(!InteractionRules.CanDeliver(0, 0, 20, false), "空窗口禁止补发");
Check(InteractionRules.NextPoll(250, false) == 500 && InteractionRules.NextPoll(2000, false) == 2000, "COM 失败退避封顶");
Check(InteractionRules.NextPoll(2000, true) == 250, "COM 成功后恢复频率");
Check(InteractionRules.Crop(10, 20, 1.5, 3840) == (15, 30), "150% 缩放");
Check(InteractionRules.Crop(0, 6144, 1.25, 7680) == (0, 7680), "双 4K 虚拟桌面");
Check(InteractionRules.Crop(-10, 25, 1, 100) == (0, 15), "左界越界裁剪");
Check(InteractionRules.Crop(99, 40, 1, 100) == (99, 1), "右界裁剪");
Check(InteractionRules.Crop(0.4, 0.4, 1, 30).Size == 1, "保留亚像素窄区");
Check(InteractionRules.FitsFrame(7680, 4320) && !InteractionRules.FitsFrame(20000, 20000), "8K 可用与超大图预算");
Check(!InteractionRules.FitsFrame(0, 1080), "零宽拒绝");
var usbPath = Directory.CreateTempSubdirectory("hub-volume-").FullName;
var usbNames = new[] { "讲义.docx", "~$讲义.docx", "note.pptx", "ignore.tmp" };
try
{
    foreach (var name in usbNames) File.WriteAllText(Path.Combine(usbPath, name), "fixture");
    var entries = UsbRecentFiles.Scan([usbPath], DateTime.MinValue);
    Check(entries.Count == 2 && entries.All(e => !e.Name.StartsWith("~$")), "文档扫描忽略锁文件");
    Check(UsbRecentFiles.Scan([usbPath], DateTime.MinValue, 1).Count == 1, "文档数量上限");
    var otherRoot = Directory.CreateTempSubdirectory("hub-volume-2-").FullName;
    try
    {
        var sharedTime = DateTime.Now.AddDays(2);
        var activity = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < 120; i++)
        {
            var path = Path.Combine(i % 2 == 0 ? usbPath : otherRoot, $"recent-{i:000}.pdf");
            File.WriteAllText(path, "test");
            File.SetLastWriteTime(path, sharedTime.AddMinutes(i / 3));
            activity[path] = sharedTime.AddHours(i % 12);
        }
        var allRecent = UsbRecentFiles.Scan([usbPath, otherRoot], DateTime.MinValue, 200, activity: activity);
        var top = UsbRecentFiles.Scan([usbPath, otherRoot], DateTime.MinValue, 30, activity: activity);
        Check(top.Select(f => f.FullPath).SequenceEqual(allRecent.Take(30).Select(f => f.FullPath)), "跨卷 top K 与完整稳定排序一致");
        var expectedTop = new[] { usbPath, otherRoot }.SelectMany(r => Directory.EnumerateFiles(r, "recent-*.pdf"))
            .OrderByDescending(f => activity[f]).ThenByDescending(File.GetLastWriteTime).Take(30);
        Check(top.Select(f => f.FullPath).SequenceEqual(expectedTop), "跨卷排名与独立全排序结果一致");
        Check(top.Count == 30 && top[0].ActivityTime == sharedTime.AddHours(11), "优先保留较新活动的文件，严格限制结果数");
        Check(UsbRecentFiles.Scan([usbPath, otherRoot], sharedTime.AddDays(1), 30, activity: activity).Count == 0, "时间窗口之外的文件不入榜");
    }
    finally
    {
        Directory.Delete(otherRoot, true);
        foreach (var file in Directory.EnumerateFiles(usbPath, "recent-*.pdf")) File.Delete(file);
    }
    using var stopped = new CancellationTokenSource();
    stopped.Cancel();
    bool cancelled = false;
    try { UsbRecentFiles.Scan([usbPath], DateTime.MinValue, cancellationToken: stopped.Token); }
    catch (OperationCanceledException) { cancelled = true; }
    Check(cancelled, "弹出时响应取消");
    using var exclusive = File.Open(Path.Combine(usbPath, usbNames[0]), FileMode.Open, FileAccess.Read, FileShare.None);
    Check(exclusive.CanRead, "完成扫描后文件可独占打开");
}
finally
{
    foreach (var name in usbNames) File.Delete(Path.Combine(usbPath, name));
    Directory.Delete(usbPath);
}
Check(!UrlGuard.IsPublic(System.Net.IPAddress.Parse("::ffff:127.0.0.1")), "映射回环地址拒绝");
Check(!UrlGuard.IsPublic(System.Net.IPAddress.Parse("239.1.1.1")), "组播地址拒绝");
foreach (var test in new[] { ("/ok", true), ("https://localhost/", false), ("http://example.org/", false), ("/cycle", false) })
{
    using var simulated = new HttpClient(new RedirectFixture(test.Item1));
    bool allowed;
    try { using var reply = await PublicPages.GetAsync(simulated, new Uri("https://example.org/"), default); allowed = reply.IsSuccessStatusCode; }
    catch (HttpRequestException) { allowed = false; }
    Check(allowed == test.Item2, "离线跳转策略 " + test.Item1);
}

var wordsForLookup = new List<string> { "Book", "pen" };
var timeForLookup = new List<string>();
var lookupNow = DateTimeOffset.UnixEpoch;
LookupRules.Record(wordsForLookup, timeForLookup, "book", lookupNow);
Check(wordsForLookup.SequenceEqual(["book","pen"]), "查词大小写去重及置顶");
Check(timeForLookup.Count == 2 && timeForLookup.All(t => t == lookupNow.ToString("O")), "旧记录补齐时间");
var orphanWords = new List<string> { "one", "two" };
var orphanTimes = new List<string> { "first", "second", "orphan" };
LookupRules.Record(orphanWords, orphanTimes, "two", lookupNow);
Check(orphanWords.SequenceEqual(["two", "one"]) && orphanTimes.SequenceEqual([lookupNow.ToString("O"), "first"]), "旧配置多余时间不会跟随历史记录累积");
for (int i = 0; i < 12; i++) LookupRules.Record(wordsForLookup, timeForLookup, i.ToString(), lookupNow.AddMinutes(i));
Check(wordsForLookup.Count == 10 && wordsForLookup[^1] == "2" && timeForLookup[^1] == lookupNow.AddMinutes(2).ToString("O"), "历史上限及时间配对");
Check(LookupRules.BuildCopyText(null) == "", "空词条");
var copied = LookupRules.BuildCopyText(new DictEntry
{
    Word = "book", Phonetic = "/bʊk/", Senses = [new() { Pos = "n.", Text = "书" }],
    Forms = [new() { Name = "复数", Value = "books" }],
    Derivatives = [new() { Word = "booklet" }], Phrases = [new() { En = "a book", Zh = "一本书" }],
    Examples = [new() { En = "My book.", Zh = "我的书。" }]
});
Check(copied.ReplaceLineEndings("\n") == "book /bʊk/\nn. 书\n\n复数：books\n\n派生词\nbooklet\n\n短语\na book  一本书\n\nMy book.\n我的书。", "复制全文及空行");
foreach (var (mode, query, expected) in new[] { (0,"  ",""), (0," 中文 ","zh中文"), (0,"中文。", QueryModes.Auto+"中文。"), (1," a ",QueryModes.Word+"a"), (2,"a b",QueryModes.Word+"a b"), (3,"字","zh字"), (4,"句","tr句"), (5,"ok","trok") })
{
    string actual = "";
    Task Hit(string s) { actual += s; return Task.CompletedTask; }
    await LookupRules.Submit(mode, query, (t,m) => Hit(m+t), t => Hit("zh"+t), t => Hit("tr"+t));
    Check(actual == expected, $"查词分派 {mode} {query}");
}

var fxSample = Path.Combine(Path.GetTempPath(), "hub-fx-" + Guid.NewGuid().ToString("N"));
var markers = new List<string>();
void PlaceFx(string root, bool isCore, string version)
{
    var dir = Path.Combine(fxSample, root, isCore ? "Microsoft.NETCore.App" : "Microsoft.AspNetCore.App", version);
    Directory.CreateDirectory(dir);
    var dll = Path.Combine(dir, isCore ? "coreclr.dll" : "Microsoft.AspNetCore.dll");
    File.WriteAllText(dll, "fixture");
    markers.Add(dll);
}
bool PairReady()
{
    RuntimeProbe.FindPair(new[] { Path.Combine(fxSample, "one"), Path.Combine(fxSample, "two") }, out var core, out var asp);
    return core != null && asp != null;
}
try
{
    Check(!PairReady(), "无运行库");
    PlaceFx("one", true, "10.0.16");
    Check(!PairReady(), "仅有基础运行库");
    PlaceFx("two", false, "10.0.16");
    Check(!PairReady(), "不同安装目录不可拼接");
    PlaceFx("one", false, "11.0.0");
    Check(!PairReady(), "高主版本不可替代 10");
    PlaceFx("one", false, "10.0.0-preview");
    Check(!PairReady(), "忽略预览版目录");
    PlaceFx("two", true, "10.0.16");
    Check(PairReady(), "第二个目录有完整配套");
}
finally
{
    foreach (var dll in markers) File.Delete(dll);
    foreach (var dir in markers.Select(Path.GetDirectoryName).Distinct()) Directory.Delete(dir!);
    foreach (var dir in markers.Select(p => Path.GetDirectoryName(Path.GetDirectoryName(p))).Distinct()) Directory.Delete(dir!);
    foreach (var root in new[] { "one", "two" }) if (Directory.Exists(Path.Combine(fxSample, root))) Directory.Delete(Path.Combine(fxSample, root));
    if (Directory.Exists(fxSample)) Directory.Delete(fxSample);
}

var certDir = Path.Combine(Path.GetTempPath(), "csh-cert-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(certDir);
try
{
    using var first = ProxyCertificateStore.EnsureRoot(certDir, false);
    using var second = ProxyCertificateStore.EnsureRoot(certDir, false);
    Check(first.HasPrivateKey && first.Thumbprint != second.Thumbprint, "每次会话独立密钥");
    Check(!Directory.EnumerateFiles(certDir).Any(), "未启用信任时不落盘任何密钥或证书");
}
finally { Directory.Delete(certDir); }

const string prefix = "Microsoft.WindowsAppRuntime.";
foreach (var arch in new[] { "x64", "x86", "arm64", "neutral" })
    Check((RuntimeProbe.ParseAppRuntimeVersion(prefix + "2_2.5.1.0_" + arch + "__example", prefix) != null)
        == (arch == "x64"), "Windows App Runtime 架构 " + arch);
var sample = Path.Combine(Path.GetTempPath(), "csh-check-" + Guid.NewGuid().ToString("N"));
try
{
    foreach (var content in new[] { "", "# 备注\n", "127.0.0.1 localhost\r\n", "# 无换行" })
    {
        var original = System.Text.Encoding.UTF8.GetBytes(content);
        File.WriteAllBytes(sample, original);
        for (int round = 0; round < 3; round++)
        {
            ProxyHosts.Change(sample, b => ProxyHosts.Append(b, new[] { "example.invalid" }));
            ProxyHosts.Change(sample, ProxyHosts.Clean);
        }
        Check(File.ReadAllBytes(sample).SequenceEqual(original), "三轮还原逐字节相同，长度 " + original.Length);
    }
    var active = ProxyHosts.Append([], new[] { "example.invalid" });
    File.WriteAllBytes(sample, active);
    if (OperatingSystem.IsWindows())
    {
        using var held = File.Open(sample, FileMode.Open, FileAccess.Read, FileShare.Read);
        bool rejected = false;
        try { ProxyHosts.Change(sample, ProxyHosts.Clean); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rejected = true; }
        Check(rejected && File.ReadAllBytes(sample).SequenceEqual(active), "占用时上报错误并保留原文件");
    }
    else Console.WriteLine("  SKIP  Windows 文件共享锁下的原子替换（1 个检查）");
    ProxyHosts.Change(sample, ProxyHosts.Clean);
    Check(File.ReadAllBytes(sample).Length == 0, "解除锁定后可重试");
    foreach (var invalid in new[] { active[..^10], active.Concat(active).ToArray() })
    {
        bool rejected = false;
        try { ProxyHosts.Clean(invalid); } catch (IOException) { rejected = true; }
        Check(rejected, "标记不完整或重复时拒绝改写");
    }
}
finally { File.Delete(sample); }

Console.WriteLine();
Console.WriteLine($"===== 通过 {pass} · 失败 {fail} =====");
return fail == 0 ? 0 : 1;

sealed class RedirectFixture(string location) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (request.RequestUri!.AbsolutePath == "/ok") return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK));
        var reply = new HttpResponseMessage(System.Net.HttpStatusCode.Redirect);
        reply.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return Task.FromResult(reply);
    }
}

internal sealed class SubmissionStub : HttpMessageHandler
{
    public readonly Queue<string> Bodies = new();
    public int Calls;
    public System.Net.HttpStatusCode Status = System.Net.HttpStatusCode.OK;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        Calls++;
        if (!Bodies.TryDequeue(out var body)) throw new TaskCanceledException();
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body) });
    }
}

sealed record SettingsFixture(string Name, int Number);
