using System;
using System.IO;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// 应用预览图的本地预检：扩展名、体积、文件头格式，以及解码前的宽高/总像素。
/// 与 csh-api 的读取侧校验保持同一组上限；服务端仍会再验一次，这里只是尽早给用户明确提示。
/// </summary>
public static class PreviewImageProbe
{
    public const long MaxBytes = 5L * 1024 * 1024;
    public const int MaxDimension = 8192;
    public const long MaxPixels = 40_000_000;
    public const int MaxPreviews = 5;

    private static readonly string[] Extensions = { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp" };

    public static string? Validate(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "文件不存在。";

        var extension = Path.GetExtension(path).ToLowerInvariant();
        if (Array.IndexOf(Extensions, extension) < 0) return "仅支持 PNG、JPEG、WebP、GIF、BMP。";

        long length;
        try { length = new FileInfo(path).Length; }
        catch { return "无法读取文件大小。"; }
        if (length <= 0) return "图片是空文件。";
        if (length > MaxBytes) return $"图片超过单张 {Format(MaxBytes)} 的上限。";

        byte[] bytes;
        try
        {
            using var stream = File.OpenRead(path);
            var count = (int)Math.Min(stream.Length, 64 * 1024);
            bytes = new byte[count];
            var read = 0;
            while (read < count)
            {
                var n = stream.Read(bytes, read, count - read);
                if (n <= 0) break;
                read += n;
            }
            if (read != bytes.Length) Array.Resize(ref bytes, read);
        }
        catch { return "无法读取图片。"; }

        var size = ReadDimensions(bytes);
        if (size is null) return "无法识别图片格式，请重新导出为 PNG、JPEG 或 WebP。";
        var (width, height) = size.Value;
        if (width <= 0 || height <= 0) return "图片尺寸无效。";
        if (width > MaxDimension || height > MaxDimension || (long)width * height > MaxPixels)
            return $"图片尺寸 {width}×{height} 超出限制（最长边 {MaxDimension}px、总像素不超过 {MaxPixels / 1_000_000} 百万）。";
        return null;
    }

    private static (int Width, int Height)? ReadDimensions(byte[] b)
    {
        var n = b.Length;
        if (n >= 24 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4e && b[3] == 0x47)
            return ((int)U32Be(b, 16), (int)U32Be(b, 20));

        if (n >= 10 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46)
            return (U16Le(b, 6), U16Le(b, 8));

        if (n >= 26 && b[0] == 0x42 && b[1] == 0x4d)
        {
            var width = I32Le(b, 18);
            var height = Math.Abs(I32Le(b, 22));
            if (width > 0 && height > 0) return (width, height);
        }

        if (n >= 4 && b[0] == 0xff && b[1] == 0xd8)
        {
            var i = 2;
            while (i + 3 < n)
            {
                if (b[i] != 0xff) { i++; continue; }
                while (i < n && b[i] == 0xff) i++;
                if (i >= n) break;
                var marker = b[i++];
                if (marker == 0xd8 || marker == 0x01 || marker == 0xd9 || (marker >= 0xd0 && marker <= 0xd7)) continue;
                if (i + 1 >= n) break;
                var length = U16Be(b, i);
                if (length < 2 || i + length > n) break;
                if (marker >= 0xc0 && marker <= 0xcf && marker != 0xc4 && marker != 0xc8 && marker != 0xcc)
                {
                    if (i + 7 < n) return (U16Be(b, i + 5), U16Be(b, i + 3));
                    break;
                }
                i += length;
            }
        }

        if (n >= 30 && b[0] == 0x52 && b[1] == 0x49 && b[2] == 0x46 && b[3] == 0x46 &&
            b[8] == 0x57 && b[9] == 0x45 && b[10] == 0x42 && b[11] == 0x50)
        {
            var fourcc = "" + (char)b[12] + (char)b[13] + (char)b[14] + (char)b[15];
            if (fourcc == "VP8X")
                return (1 + b[24] + (b[25] << 8) + (b[26] << 16), 1 + b[27] + (b[28] << 8) + (b[29] << 16));
            if (fourcc == "VP8L" && n >= 25 && b[20] == 0x2f)
            {
                var bits = b[21] | (b[22] << 8) | (b[23] << 16) | (b[24] << 24);
                return (1 + (bits & 0x3fff), 1 + ((bits >> 14) & 0x3fff));
            }
            if (fourcc == "VP8 " && n >= 30 && b[23] == 0x9d && b[24] == 0x01 && b[25] == 0x2a)
                return (U16Le(b, 26) & 0x3fff, U16Le(b, 28) & 0x3fff);
        }

        return null;
    }

    private static int U16Be(byte[] b, int i) => (b[i] << 8) | b[i + 1];
    private static int U16Le(byte[] b, int i) => b[i] | (b[i + 1] << 8);
    private static long U32Be(byte[] b, int i) => ((long)b[i] << 24) | ((long)b[i + 1] << 16) | ((long)b[i + 2] << 8) | b[i + 3];
    private static int I32Le(byte[] b, int i) => b[i] | (b[i + 1] << 8) | (b[i + 2] << 16) | (b[i + 3] << 24);

    private static string Format(long bytes) => bytes >= 1L << 20 ? $"{bytes / 1048576.0:0.#} MB" : $"{bytes / 1024.0:0.#} KB";
}
