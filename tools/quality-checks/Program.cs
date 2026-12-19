using System.Text.Json;
using ClassSoftwareHub.Desktop;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Shared.Updating;

var pass = 0;
var fail = 0;

void Check(bool ok, string what)
{
    if (ok) { pass++; Console.WriteLine($"  OK    {what}"); }
    else { fail++; Console.WriteLine($"  FAIL  {what}"); }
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

Console.WriteLine();
Console.WriteLine($"===== 通过 {pass} · 失败 {fail} =====");
return fail == 0 ? 0 : 1;
