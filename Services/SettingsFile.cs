using System;
using System.IO;
using System.Text.Json;

namespace ClassSoftwareHub.Desktop.Services;

// 文件状态和 JSON 读写不依赖 WinUI，便于在临时目录验证断电/损坏后的恢复规则。
internal static class SettingsFile
{
    internal enum State { NotChecked, Missing, Valid, Corrupt, Unavailable }

    internal readonly record struct ReadResult<T>(T? Value, State Primary, State Backup, string? Error, string? Json) where T : class
    {
        internal bool Recovered => Primary != State.Valid && Backup == State.Valid;
        internal bool Blocked => Primary == State.Unavailable || Backup == State.Unavailable;
    }

    internal static ReadResult<T> Read<T>(string path, JsonSerializerOptions options) where T : class
    {
        var primary = ReadOne<T>(path, options);
        if (primary.State is State.Valid or State.Unavailable)
            return new(primary.Value, primary.State, State.NotChecked, primary.Error, primary.Json);

        // 主文件缺失和 JSON 损坏（包括合法 JSON null）都应先检查已有备份。
        var backup = ReadOne<T>(path + ".bak", options);
        return new(backup.Value, primary.State, backup.State, backup.Error ?? primary.Error, backup.Json);
    }

    private static (T? Value, State State, string? Error, string? Json) ReadOne<T>(string path, JsonSerializerOptions options) where T : class
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(fs);
            var json = reader.ReadToEnd();
            var value = JsonSerializer.Deserialize<T>(json, options);
            return value is null ? (null, State.Corrupt, "设置文件内容为空", null) : (value, State.Valid, null, json);
        }
        catch (FileNotFoundException) { return (null, State.Missing, null, null); }
        catch (DirectoryNotFoundException) { return (null, State.Missing, null, null); }
        catch (JsonException ex) { return (null, State.Corrupt, ex.Message, null); }
        catch (IOException ex) { return (null, State.Unavailable, ex.Message, null); }
        catch (UnauthorizedAccessException ex) { return (null, State.Unavailable, ex.Message, null); }
    }

    internal static void Write<T>(string path, T value, JsonSerializerOptions options, bool preserveBackup)
    {
        var parent = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(parent);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool ownsTemp = false;
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsTemp = true;
                JsonSerializer.Serialize(stream, value, options);
                // 恢复后的首次保存优先落盘；日常高频设置保存保持原有缓冲策略。
                stream.Flush(flushToDisk: preserveBackup);
            }
            if (File.Exists(path))
                // 从备份恢复后的首次保存不拿损坏的主文件覆盖好备份。
                File.Replace(temp, path, preserveBackup ? null : path + ".bak", ignoreMetadataErrors: true);
            else
                File.Move(temp, path);
        }
        finally
        {
            if (ownsTemp) File.Delete(temp);
        }
    }
}
