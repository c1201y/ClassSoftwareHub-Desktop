using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 功能开关的键名（2026-12-19，v1.3 开发清单 01）。
/// 只在这里集中定义，界面、设置页与后续各新功能的入口判断都引用这里。
/// </summary>
public static class FeatureGateKeys
{
    /// <summary>总开关。默认关闭；关闭时所有新功能一律不可用，界面与旧版保持一致。</summary>
    public const string Master = "master";

    /// <summary>侧边栏新版入口。总开关打开后，这一项是唯一默认开启的。</summary>
    public const string SidebarV2 = "sidebar.v2";

    /// <summary>灵动岛入口，默认关闭。</summary>
    public const string Island = "entry.island";

    /// <summary>悬浮按钮入口，默认关闭。</summary>
    public const string FloatingButton = "entry.floating-button";

    /// <summary>主页改版，默认关闭。</summary>
    public const string HomeV2 = "home.v2";

    /// <summary>本地反代，默认关闭。</summary>
    public const string LocalProxy = "net.local-proxy";

    /// <summary>插件系统，默认关闭。</summary>
    public const string PluginSystem = "plugin.system";

    /// <summary>智教联动，默认关闭。</summary>
    public const string EduLink = "edu.link";

    /// <summary>智能助手写入通道，默认关闭。</summary>
    public const string AgentWrite = "agent.write";
}

/// <summary>一条功能开关的定义（设置页按清单逐项生成卡片，加功能只改清单）。</summary>
public sealed class FeatureGateDef
{
    public string Key { get; init; } = "";

    /// <summary>设置页卡片标题（2–4 字的词）。</summary>
    public string Name { get; init; } = "";

    /// <summary>设置页卡片说明（≤20 字，讲后果不讲原理）。</summary>
    public string Description { get; init; } = "";

    /// <summary>SEGOEICONS 字形码（只取 E7 / E8 / E9 段）。</summary>
    public string Glyph { get; init; } = "";

    /// <summary>总开关已打开、用户尚未单独设置时，这一项的默认状态。</summary>
    public bool DefaultOn { get; init; }

    public override string ToString() => Name;
}

public static class FeatureGateCatalog
{
    /// <summary>
    /// 总开关之外的功能开关清单（2026-12-19）。
    /// 默认口径来自开发清单 01：总开关打开后侧栏新版默认开启，灵动岛、悬浮按钮默认关闭，
    /// 其余新功能各自默认关闭。三入口之间互不依赖，可任意组合。
    /// </summary>
    public static readonly IReadOnlyList<FeatureGateDef> All = new List<FeatureGateDef>
    {
        new()
        {
            Key = FeatureGateKeys.SidebarV2, Name = "侧栏新版",
            Description = "使用新版侧边栏布局。",
            Glyph = "\uE8A0", DefaultOn = true,
        },
        new()
        {
            Key = FeatureGateKeys.Island, Name = "灵动岛",
            Description = "在屏幕上显示灵动岛入口。",
            Glyph = "\uE7F4",
        },
        new()
        {
            Key = FeatureGateKeys.FloatingButton, Name = "悬浮按钮",
            Description = "在桌面显示可拖动的悬浮按钮。",
            Glyph = "\uE7C4",
        },
        new()
        {
            Key = FeatureGateKeys.HomeV2, Name = "主页新版",
            Description = "主页改用新的双栏布局。",
            Glyph = "\uE80F",
        },
        new()
        {
            Key = FeatureGateKeys.LocalProxy, Name = "本地反代",
            Description = "通过本机代理访问更新与下载。",
            Glyph = "\uE774",
        },
        new()
        {
            Key = FeatureGateKeys.PluginSystem, Name = "插件系统",
            Description = "允许安装与启用扩展插件。",
            Glyph = "\uE8F4",
        },
        new()
        {
            Key = FeatureGateKeys.EduLink, Name = "智教联动",
            Description = "与课堂软件联动读取课表与状态。",
            Glyph = "\uE72E",
        },
        new()
        {
            Key = FeatureGateKeys.AgentWrite, Name = "助手写入",
            Description = "允许智能助手在授权范围内改动文件。",
            Glyph = "\uE8D2",
        },
    };

    public static FeatureGateDef? Find(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        foreach (var def in All)
        {
            if (string.Equals(def.Key, key, StringComparison.OrdinalIgnoreCase)) return def;
        }
        return null;
    }
}

/// <summary>
/// 统一的功能开关读取入口（2026-12-19，v1.3 开发清单 01）。
///
/// <para>
/// 落盘在 <see cref="AppSettings.FeatureSwitches"/>（键 → "on" / "off"）。
/// 取值规则：
/// ① 总开关缺失或不是 "on" → 关闭；
/// ② 总开关关闭时，任何开关一律返回 false；
/// ③ 未登记过的键 → 关闭（未知开关不生效）；
/// ④ 已登记但配置里没有这一项 → 取该功能的默认值（仅侧栏新版为开）；
/// ⑤ 写入了损坏值（不是 "on" / "off"）→ 关闭。
/// </para>
/// <para>
/// ⛔ 新功能入口一律通过 <see cref="IsEnabled"/> 判断，不要在业务代码里直接读字典。
/// </para>
/// </summary>
public static class FeatureGate
{
    public const string On = "on";
    public const string Off = "off";

    public static bool MasterEnabled => Evaluate(App.Settings.Current.FeatureSwitches, FeatureGateKeys.Master);

    public static bool IsEnabled(string key) => Evaluate(App.Settings.Current.FeatureSwitches, key);

    /// <summary>
    /// 纯函数求值（不读 <see cref="App"/> 设置，供离线测试与设置页预览共用）：
    /// 键名大小写不敏感；传进来的字典应与 <see cref="FeatureSwitchMapConverter"/> 产出一致（大小写不敏感）。
    /// </summary>
    public static bool Evaluate(IReadOnlyDictionary<string, string>? switches, string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;

        var master = switches is not null
                     && switches.TryGetValue(FeatureGateKeys.Master, out var masterRaw)
                     && string.Equals(masterRaw, On, StringComparison.OrdinalIgnoreCase);
        if (string.Equals(key, FeatureGateKeys.Master, StringComparison.OrdinalIgnoreCase)) return master;
        if (!master) return false;

        var def = FeatureGateCatalog.Find(key);
        if (def is null) return false;

        if (switches is null || !switches.TryGetValue(def.Key, out var raw) || raw is null) return def.DefaultOn;
        return string.Equals(raw, On, StringComparison.OrdinalIgnoreCase);
    }

    public static void SetEnabled(string key, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        var current = App.Settings.Current;
        current.FeatureSwitches ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        current.FeatureSwitches[key] = enabled ? On : Off;
        App.Settings.Save();
    }

}

/// <summary>
/// 功能开关表的容错读写器（2026-12-19）。
/// 单个开关的值被手改成数字、布尔、对象，甚至整张表被写成别的 JSON 类型，
/// 都只是让相关开关按关闭处理，⛔ 不能让整份 settings.json 反序列化失败。
/// </summary>
public sealed class FeatureSwitchMapConverter : JsonConverter<Dictionary<string, string>>
{
    public override Dictionary<string, string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (reader.TokenType == JsonTokenType.StartArray)
        {
            // 整张表被写成了数组：跳过并当空表。
            reader.Skip();
            return map;
        }
        if (reader.TokenType != JsonTokenType.StartObject) return map;

        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject) break;
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                // Skip() 只接受容器或属性名，标量直接略过，交给下一轮 Read()。
                if (reader.TokenType is JsonTokenType.StartObject or JsonTokenType.StartArray) reader.Skip();
                continue;
            }

            var key = reader.GetString() ?? "";
            if (!reader.Read()) break;

            string value;
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    value = reader.GetString() ?? "";
                    break;
                case JsonTokenType.True:
                    value = FeatureGate.On;
                    break;
                case JsonTokenType.False:
                    value = FeatureGate.Off;
                    break;
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    reader.Skip();
                    value = FeatureGate.Off;
                    break;
                default:
                    // 数字、null 等无法识别的写法：一律按关闭。
                    value = FeatureGate.Off;
                    break;
            }

            if (key.Length > 0) map[key] = value;
        }

        return map;
    }

    public override void Write(Utf8JsonWriter writer, Dictionary<string, string> value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        foreach (var kv in value)
            writer.WriteString(kv.Key, kv.Value ?? FeatureGate.Off);
        writer.WriteEndObject();
    }
}
