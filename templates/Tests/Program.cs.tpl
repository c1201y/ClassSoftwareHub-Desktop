using ClassSoftwareHub.Desktop.Services;
using System.Text.Json;

var service = new SampleService();
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
Check(service.CountLines("", true, default) == 0, "empty");
Check(service.CountLines("甲\r\n \n乙", false, default) == 2, "skip blanks");
Check(service.CountLines("甲\r\n \n乙", true, default) == 3, "include blanks");
try { service.CountLines("a", false, new CancellationToken(true)); throw new Exception("cancel"); }
catch (OperationCanceledException) { Check(true, "cancel"); }
foreach (var json in new[] { "{}", "{\"SampleIncludeEmpty\":{\"x\":1},\"Other\":7}", "{\"future\":1,\"Other\":7}" })
{
    var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
    Check(!settings.SampleIncludeEmpty && settings.Other == 7, json);
}
var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { SampleIncludeEmpty = true }))!;
Check(copy.SampleIncludeEmpty, "roundtrip");
