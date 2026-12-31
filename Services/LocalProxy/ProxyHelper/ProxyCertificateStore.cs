using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 全局加速根证书（2026-12-26 移植自图吧工具箱 TubaTools SteamAccelerationCertificateStore，GPL-3.0）。
/// 每次加速创建独立证书，只保留公钥供退出或异常恢复时精准撤销。
/// </summary>
internal static class ProxyCertificateStore
{
    internal const string Subject = "CN=ClassSoftwareHub Proxy Local Accelerator";
    private const string RootFile = "root.pfx";
    private const int CryptProtectUiForbidden = 0x00000001;

    private const string PublicFile = "session.cer";
    internal static bool HasPending(string dir) =>
        File.Exists(Path.Combine(dir, PublicFile)) || File.Exists(Path.Combine(dir, RootFile));

    internal static X509Certificate2 EnsureRoot(string dataDir, bool trust)
    {
        var root = CreateRoot();
        if (!trust) return root;
        try
        {
            // 先保存公钥作为异常恢复凭据。私钥仅存在于辅助进程内存。
            using (var file = new FileStream(Path.Combine(dataDir, PublicFile), FileMode.CreateNew, FileAccess.Write))
            {
                file.Write(root.RawData);
                file.Flush(true);
            }
            EnsureTrusted(root);
            return root;
        }
        catch { root.Dispose(); throw; }
    }

    internal static void Cleanup(string dataDir)
    {
        foreach (var name in new[] { PublicFile, RootFile })
        {
            var path = Path.Combine(dataDir, name);
            if (!File.Exists(path)) continue;
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("证书记录路径异常。");
            using var cert = name == PublicFile
                ? X509CertificateLoader.LoadCertificate(File.ReadAllBytes(path)) : LoadRoot(path);
            if (cert == null || cert.Subject != Subject ||
                !cert.SubjectName.RawData.AsSpan().SequenceEqual(cert.IssuerName.RawData))
                throw new IOException("无法确认加速证书的归属，请人工检查。");
            using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            foreach (var item in store.Certificates.Find(X509FindType.FindByThumbprint, cert.Thumbprint, false))
            {
                using (item)
                    if (item.RawData.AsSpan().SequenceEqual(cert.RawData)) store.Remove(item);
            }
            if (store.Certificates.Find(X509FindType.FindByThumbprint, cert.Thumbprint, false).Count != 0)
                throw new IOException("加速证书仍在信任列表中。");
            File.Delete(path);
        }
    }

    private static X509Certificate2 CreateRoot()
    {
        using var rsa = RSA.Create(3072);
        var req = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static X509Certificate2? LoadRoot(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var pfx = Transform(File.ReadAllBytes(path), protect: false);
            try { return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.EphemeralKeySet); }
            finally { CryptographicOperations.ZeroMemory(pfx); }
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or Win32Exception or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static void EnsureTrusted(X509Certificate2 certificate)
    {
        using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var matches = store.Certificates.Find(X509FindType.FindByThumbprint, certificate.Thumbprint, false);
        var present = matches.Count > 0;
        foreach (var match in matches) match.Dispose();
        if (present) return;

        using var trusted = X509CertificateLoader.LoadCertificate(certificate.RawData);
        store.Add(trusted);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int Size; public IntPtr Data; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DataBlob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DataBlob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, uint flags, out DataBlob output);

    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);

    private static byte[] Transform(byte[] bytes, bool protect)
    {
        var input = new DataBlob { Size = bytes.Length, Data = Marshal.AllocHGlobal(bytes.Length) };
        DataBlob output = default;
        try
        {
            Marshal.Copy(bytes, 0, input.Data, bytes.Length);
            var ok = protect
                ? CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法访问加速器证书密钥。");
            var result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, result.Length);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(input.Data);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }
}
