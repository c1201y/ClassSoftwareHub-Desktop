using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace ClassSoftwareHub.Desktop.Services.LocalProxy;

/// <summary>
/// 全局加速根证书（2026-12-26 移植自图吧工具箱 TubaTools SteamAccelerationCertificateStore，GPL-3.0）。
/// 根证书只创建并信任一次：私钥经当前用户 DPAPI 保护后落盘复用；停用加速只还原 hosts。
/// </summary>
internal static class ProxyCertificateStore
{
    internal const string Subject = "CN=ClassSoftwareHub Proxy Local Accelerator";
    private const string RootFile = "root.pfx";
    private const int CryptProtectUiForbidden = 0x00000001;

    internal static X509Certificate2 EnsureRoot(string dataDir, bool trust)
    {
        Directory.CreateDirectory(dataDir);
        var path = Path.Combine(dataDir, RootFile);
        var root = LoadRoot(path);
        if (root == null || !IsReusable(root))
        {
            root?.Dispose();
            root = CreateRoot();
            try { SaveRoot(path, root); }
            catch { root.Dispose(); throw; }
        }

        if (trust)
        {
            try { EnsureTrusted(root); }
            catch (CryptographicException ex)
            {
                root.Dispose();
                throw new InvalidOperationException("需要信任本机加速证书才能启动；证书安装被取消或失败，请重试并允许安装", ex);
            }
        }
        return root;
    }

    private static bool IsReusable(X509Certificate2 root)
        => root.HasPrivateKey && root.Subject == Subject
           && root.SubjectName.RawData.AsSpan().SequenceEqual(root.IssuerName.RawData)
           && root.NotAfter.ToUniversalTime() > DateTime.UtcNow.AddDays(7);

    private static X509Certificate2 CreateRoot()
    {
        using var rsa = RSA.Create(3072);
        var req = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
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

    private static void SaveRoot(string path, X509Certificate2 certificate)
    {
        var pfx = certificate.Export(X509ContentType.Pfx);
        try { File.WriteAllBytes(path, Transform(pfx, protect: true)); }
        finally { CryptographicOperations.ZeroMemory(pfx); }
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
