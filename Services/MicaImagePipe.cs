using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using ClassSoftwareHub.Desktop.Core;
using Microsoft.Web.WebView2.Core;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// Mica 前端的本地图片管道（2026-12-23 从编辑器窗口抽出，演示窗口共用）。
///
/// <para>
/// web 端把 <c>&lt;img src&gt;</c> 写成 <c>https://img.mica.local/img?p=&lt;绝对路径&gt;</c>，
/// 由宿主读盘喂回；否则 https 页面里的 file:// 会被拦截成裂图。
/// </para>
/// </summary>
public static class MicaImagePipe
{
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".bmp", ".ico", ".avif", ".tif", ".tiff",
    };

    public static void Attach(CoreWebView2 core)
    {
        core.AddWebResourceRequestedFilter("https://img.mica.local/*", CoreWebView2WebResourceContext.Image);
        core.WebResourceRequested += OnWebResourceRequested;
    }

    private static void OnWebResourceRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        try
        {
            var uri = new Uri(args.Request.Uri);
            var query = uri.Query;
            var key = "p=";
            var idx = query.IndexOf(key, StringComparison.Ordinal);
            if (idx < 0)
            {
                args.Response = sender.Environment.CreateWebResourceResponse(null, 404, "Not Found", "Access-Control-Allow-Origin: *");
                return;
            }

            var raw = query[(idx + key.Length)..];
            var amp = raw.IndexOf('&');
            if (amp >= 0) raw = raw[..amp];
            var decoded = Uri.UnescapeDataString(raw);
            if (string.IsNullOrWhiteSpace(decoded))
            {
                args.Response = sender.Environment.CreateWebResourceResponse(null, 404, "Not Found", "Access-Control-Allow-Origin: *");
                return;
            }

            var abs = Path.GetFullPath(decoded);
            var ext = Path.GetExtension(abs);
            if (!ImageExts.Contains(ext) || !File.Exists(abs))
            {
                args.Response = sender.Environment.CreateWebResourceResponse(null, 404, "Not Found", "Access-Control-Allow-Origin: *");
                return;
            }

            var file = new FileStream(
                abs,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            var stream = file.AsRandomAccessStream();
            var headers =
                $"Content-Type: {ContentTypeFor(ext)}\r\n" +
                $"Content-Length: {file.Length}\r\n" +
                "Cache-Control: no-cache\r\n" +
                "Access-Control-Allow-Origin: *";
            args.Response = sender.Environment.CreateWebResourceResponse(stream, 200, "OK", headers);
        }
        catch (Exception ex)
        {
            AppLog.Warn("markdown", "读取本地图片失败：" + ex.Message);
            try
            {
                args.Response = sender.Environment.CreateWebResourceResponse(null, 500, "Error", "Access-Control-Allow-Origin: *");
            }
            catch
            {
                // 内核已经释放
            }
        }
    }

    private static string ContentTypeFor(string extension) => extension.ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".svg" => "image/svg+xml",
        ".bmp" => "image/bmp",
        ".ico" => "image/x-icon",
        ".avif" => "image/avif",
        ".tif" or ".tiff" => "image/tiff",
        _ => "application/octet-stream",
    };
}
