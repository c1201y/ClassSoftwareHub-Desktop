using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ClassSoftwareHub.Desktop.Core;

internal static class ElevationGuard
{
    private static readonly byte[] Key = Encoding.UTF8.GetBytes("csh-elevate-guard-v1-local-manifest");

    public static void Sign(string manifestPath)
    {
        try
        {
            var full = Path.GetFullPath(manifestPath);
            var bytes = File.ReadAllBytes(full);
            using var hmac = new HMACSHA256(Key);
            hmac.TransformBlock(bytes, 0, bytes.Length, null, 0);
            var tail = Encoding.UTF8.GetBytes("|" + full);
            hmac.TransformFinalBlock(tail, 0, tail.Length);
            File.WriteAllText(full + ".sig", Convert.ToBase64String(hmac.Hash!));
        }
        catch (Exception ex)
        {
            AppLog.Warning("elevate", "清单签名失败：" + ex.Message);
        }
    }

    public static bool Verify(string manifestPath, out string reason)
    {
        reason = "";
        try
        {
            if (string.IsNullOrWhiteSpace(manifestPath))
            {
                reason = "清单路径为空";
                return false;
            }

            var full = Path.GetFullPath(manifestPath);
            if (!File.Exists(full))
            {
                reason = "清单不存在";
                return false;
            }

            var sigPath = full + ".sig";
            if (!File.Exists(sigPath))
            {
                reason = "清单没有签名";
                return false;
            }

            var bytes = File.ReadAllBytes(full);
            using var hmac = new HMACSHA256(Key);
            hmac.TransformBlock(bytes, 0, bytes.Length, null, 0);
            var tail = Encoding.UTF8.GetBytes("|" + full);
            hmac.TransformFinalBlock(tail, 0, tail.Length);
            var want = Convert.ToBase64String(hmac.Hash!);
            var got = File.ReadAllText(sigPath).Trim();
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(want), Encoding.UTF8.GetBytes(got)))
            {
                reason = "清单签名不符";
                return false;
            }

            var age = DateTimeOffset.UtcNow - File.GetLastWriteTimeUtc(full);
            if (age > TimeSpan.FromMinutes(10) || age < TimeSpan.FromMinutes(-1))
            {
                reason = "清单时间异常";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            return false;
        }
    }
}
