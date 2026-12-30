using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;
using Windows.Storage.Streams;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>识别出来的一行文字（坐标为原图像素）。</summary>
public sealed class OcrTextLine
{
    public string Text { get; init; } = "";
    public double X { get; init; }
    public double Y { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
}

public sealed class OcrOutcome
{
    public bool Ok { get; init; }
    public string Text { get; init; } = "";
    public IReadOnlyList<OcrTextLine> Lines { get; init; } = Array.Empty<OcrTextLine>();
    public string Message { get; init; } = "";
}

/// <summary>
/// 文字识别（2026-12-28）：用系统自带的 Windows.Media.Ocr（WinRT），不加任何第三方依赖。
///
/// <list type="bullet">
/// <item>Windows 10 1507 起就有；但能不能识别看**系统装了哪些 OCR 语言包**，要运行期枚举，不能写死语言。</item>
/// <item>单张图的宽高不能超过 <see cref="OcrEngine.MaxImageDimension"/>（本机 10000，老 Win10 可能更低）：
///       太宽先整张等比缩小，太长按 2400 像素切片（带 96 像素重叠），拼回文字时按「文本 + 纵向重叠」去重。</item>
/// <item>在后台线程调用；没有置信度，返回行 + 边界框。准确率限于屏幕渲染的印刷体，复杂表格 / 手写会差。</item>
/// </list>
/// </summary>
public static class OcrService
{
    private const int TileHeight = 2400;
    private const int TileOverlap = 96;

    public static async Task<OcrOutcome> RecognizeAsync(byte[] encodedImage)
    {
        try
        {
            if (encodedImage is null || encodedImage.Length == 0)
                return Fail("图片为空");

            var engine = CreateEngine(out var reason);
            if (engine is null) return Fail(reason);

            using var ras = new InMemoryRandomAccessStream();
            using (var dw = new DataWriter(ras))
            {
                dw.WriteBytes(encodedImage);
                await dw.StoreAsync();
                await dw.FlushAsync();
                dw.DetachStream();
            }
            ras.Seek(0);

            var decoder = await BitmapDecoder.CreateAsync(ras);
            var srcW = (int)decoder.PixelWidth;
            var srcH = (int)decoder.PixelHeight;
            if (srcW <= 0 || srcH <= 0) return Fail("图片为空");

            var maxDim = (int)OcrEngine.MaxImageDimension;
            if (maxDim <= 0) maxDim = 2600;

            // 太宽（多屏拼起来）先整张等比缩小；太长不缩，靠切片
            var scale = 1.0;
            if (srcW > maxDim) scale = maxDim / (double)srcW;
            var w = Math.Max(1, (int)Math.Round(srcW * scale));
            var h = Math.Max(1, (int)Math.Round(srcH * scale));

            var transform = new BitmapTransform
            {
                ScaledWidth = (uint)w,
                ScaledHeight = (uint)h,
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            var provider = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var pixels = provider.DetachPixelData();

            var tileH = Math.Min(TileHeight, maxDim);
            if (tileH < 32) tileH = maxDim;
            var overlap = Math.Min(TileOverlap, tileH / 4);

            var all = new List<OcrTextLine>();

            for (var top = 0; top < h; top += tileH)
            {
                var th = Math.Min(tileH, h - top);
                var sub = new byte[w * th * 4];
                System.Buffer.BlockCopy(pixels, top * w * 4, sub, 0, sub.Length);

                var ibuf = CryptographicBuffer.CreateFromByteArray(sub);
                using var tile = SoftwareBitmap.CreateCopyFromBuffer(
                    ibuf, BitmapPixelFormat.Bgra8, w, th, BitmapAlphaMode.Premultiplied);
                var result = await engine.RecognizeAsync(tile);

                foreach (var line in result.Lines)
                {
                    var text = line.Text?.Trim();
                    if (string.IsNullOrEmpty(text)) continue;

                    double minX = double.MaxValue, minY = double.MaxValue, maxX = 0, maxY = 0;
                    foreach (var word in line.Words)
                    {
                        var r = word.BoundingRect;
                        minX = Math.Min(minX, r.X);
                        minY = Math.Min(minY, r.Y);
                        maxX = Math.Max(maxX, r.X + r.Width);
                        maxY = Math.Max(maxY, r.Y + r.Height);
                    }
                    if (minX == double.MaxValue)
                    {
                        minX = minY = maxX = maxY = 0;
                    }

                    all.Add(new OcrTextLine
                    {
                        Text = text,
                        X = minX / scale,
                        Y = (top + minY) / scale,
                        Width = (maxX - minX) / scale,
                        Height = (maxY - minY) / scale,
                    });
                }

                if (top + th >= h) break;
                top -= overlap;                          // 下一片往回叠一点，跨片行在两边都在，下面去重
            }

            // 按位置排序；跨片重复的行（同文本 + 纵向重叠过半）只留一条
            all.Sort((a, b) => a.Y.CompareTo(b.Y) != 0 ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
            var kept = new List<OcrTextLine>();
            foreach (var l in all)
            {
                var dup = false;
                foreach (var k in kept)
                {
                    if (k.Text != l.Text) continue;
                    var top = Math.Max(k.Y, l.Y);
                    var bottom = Math.Min(k.Y + k.Height, l.Y + l.Height);
                    var minH = Math.Min(k.Height, l.Height);
                    var overlapped = minH <= 0
                        ? Math.Abs(k.Y - l.Y) < 2
                        : bottom - top >= minH * 0.5;
                    if (overlapped) { dup = true; break; }
                }
                if (!dup) kept.Add(l);
            }

            return new OcrOutcome
            {
                Ok = true,
                Text = string.Join("\n", kept.Select(l => l.Text)),
                Lines = kept,
            };
        }
        catch (Exception ex)
        {
            ScreenCapture.Log("文字识别异常: " + ex.Message);
            return Fail("文字识别失败");
        }
    }

    /// <summary>挑引擎：优先简体中文，其次用户语言配置，最后任一可用语言。</summary>
    private static OcrEngine? CreateEngine(out string unavailable)
    {
        unavailable = "";
        var langs = OcrEngine.AvailableRecognizerLanguages;
        if (langs is null || langs.Count == 0)
        {
            unavailable = "系统未提供文字识别语言，请在系统语言设置中添加后重试";
            return null;
        }

        foreach (var l in langs)
        {
            var tag = l.LanguageTag ?? "";
            if (tag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase) ||
                tag.StartsWith("zh-CN", StringComparison.OrdinalIgnoreCase))
            {
                var e = OcrEngine.TryCreateFromLanguage(l);
                if (e is not null) return e;
            }
        }

        var user = OcrEngine.TryCreateFromUserProfileLanguages();
        if (user is not null) return user;

        foreach (var l in langs)
        {
            var e = OcrEngine.TryCreateFromLanguage(l);
            if (e is not null) return e;
        }

        unavailable = "文字识别暂时不可用";
        return null;
    }

    private static OcrOutcome Fail(string message) => new() { Ok = false, Message = message };
}
