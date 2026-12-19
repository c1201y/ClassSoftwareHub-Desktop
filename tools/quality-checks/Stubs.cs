// 让 Services/FeatureGate.cs 脱离 WinUI 主程序也能链接：它只用到 App.Settings.Current.FeatureSwitches 与 App.Settings.Save()。
namespace ClassSoftwareHub.Desktop;

public static class App
{
    public static StubSettings Settings { get; } = new();
}

public sealed class StubSettings
{
    public StubAppSettings Current { get; } = new();
    public int SaveCount;
    public void Save() => SaveCount++;
}

public sealed class StubAppSettings
{
    public Dictionary<string, string>? FeatureSwitches { get; set; }
}
