using System.Text.Json;
using ClassSoftwareHub.Desktop;
using ClassSoftwareHub.Desktop.Core;
using ClassSoftwareHub.Desktop.Services;
using ClassSoftwareHub.Desktop.Services.Overlay;
using ClassSoftwareHub.Desktop.Services.Updating;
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
Check(RollbackCache.VersionFromFileName("x-DV1.0.0.EXE") == "1.0.0", "大小写不敏感");
Check(RollbackCache.VersionFromFileName("ClassSoftwareHub-Setup-1.2.4.exe") is null, "无 -dv 标记返回 null");
Check(RollbackCache.VersionFromFileName("ClassSoftwareHub-Setup-dv1.2.4.zip") is null, "非 exe 返回 null");
Check(RollbackCache.VersionFromFileName("") is null && RollbackCache.VersionFromFileName((string?)null) is null, "空名返回 null");

Check(RollbackCache.CompareVersions("1.2.4", "1.2.5") < 0, "回滚比较：1.2.4 旧于 1.2.5");
Check(RollbackCache.CompareVersions("1.2.5", "1.2.5") == 0, "回滚比较：同版本相等");
Check(RollbackCache.CompareVersions("1.2.5-insider1.1", "1.2.5") < 0, "回滚比较：预览旧于正式");
Check(RollbackCache.CompareVersions("1.2.5-insider1.1", "1.2.5-insider1.2") < 0, "回滚比较：预览迭代递增");
Check(RollbackCache.CompareVersions("1.2.5-insider1.10", "1.2.5-insider1.9") > 0, "回滚比较：迭代数字按数值比");
Check(RollbackCache.CompareVersions(null, "1.0.0") < 0 && RollbackCache.CompareVersions("1.2.4", null) > 0, "回滚比较：空值按 0 处理");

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

Console.WriteLine();
Console.WriteLine($"===== 通过 {pass} · 失败 {fail} =====");
return fail == 0 ? 0 : 1;
