using System.Buffers.Binary;
using System.Numerics;

namespace ClassSoftwareHub.Desktop.Services;

/// <summary>
/// RFC 8439 ChaCha20-Poly1305（IETF，12 字节 nonce）的纯托管实现，只做加密（age 客户端只加密不解密）。
/// <para>
/// ⛔ 不用 <see cref="System.Security.Cryptography.ChaCha20Poly1305"/>：.NET 在 Windows 上走 CNG 的
/// BCRYPT_CHACHA20_POLY1305_ALGORITHM，要求 Windows 10 Build 20142+（实际只有 Win11 满足），
/// 在 Win10 21H2/22H2 上构造直接抛 PlatformNotSupportedException —— 2026-12-25 用户反馈
/// 「提交软件总是提示联系方式加密失败」就是这条，凡 Win10 机器必现。
/// 本实现不依赖系统加密组件，Win10 1809+ 均可运行。
/// </para>
/// </summary>
internal static class ChaCha20Poly1305Managed
{
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;

    /// <summary>
    /// AEAD 加密（RFC 8439 §2.8）：ciphertext.Length 必须等于 plaintext.Length，tag 为 16 字节。
    /// </summary>
    public static void Encrypt(
        byte[] key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> aad, Span<byte> ciphertext, Span<byte> tag)
    {
        if (key is null || key.Length != KeySize)
            throw new ArgumentException("ChaCha20-Poly1305 密钥必须为 32 字节。", nameof(key));
        if (nonce.Length != NonceSize)
            throw new ArgumentException("Nonce 必须为 12 字节。", nameof(nonce));
        if (ciphertext.Length != plaintext.Length)
            throw new ArgumentException("密文缓冲区长度必须与明文一致。", nameof(ciphertext));
        if (tag.Length != TagSize)
            throw new ArgumentException("Tag 必须为 16 字节。", nameof(tag));

        // 1. 一次性密钥：counter=0 的密钥流前 32 字节
        Span<byte> block0 = stackalloc byte[64];
        ChaCha20Block(InitState(key, nonce, 0), block0);
        byte[] polyKey = block0[..32].ToArray();

        // 2. 密文：counter 从 1 开始
        XorStream(InitState(key, nonce, 1), plaintext, ciphertext);

        // 3. MAC 数据：aad || pad16 || ciphertext || pad16 || le64(aad 长度) || le64(密文长度)
        int aadPad = (16 - (aad.Length % 16)) % 16;
        int ctPad = (16 - (ciphertext.Length % 16)) % 16;
        byte[] macData = new byte[aad.Length + aadPad + ciphertext.Length + ctPad + 16];
        aad.CopyTo(macData);
        ciphertext.CopyTo(macData.AsSpan(aad.Length + aadPad));
        BinaryPrimitives.WriteUInt64LittleEndian(macData.AsSpan(macData.Length - 16), (ulong)aad.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(macData.AsSpan(macData.Length - 8), (ulong)ciphertext.Length);

        Poly1305(polyKey, macData, tag);
    }

    private static uint[] InitState(byte[] key, ReadOnlySpan<byte> nonce, uint counter)
    {
        var s = new uint[16];
        s[0] = 0x61707865; // "expa"
        s[1] = 0x3320646e; // "nd 3"
        s[2] = 0x79622d32; // "2-by"
        s[3] = 0x6b206574; // "te k"
        for (int i = 0; i < 8; i++)
            s[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4, 4));
        s[12] = counter;
        for (int i = 0; i < 3; i++)
            s[13 + i] = BinaryPrimitives.ReadUInt32LittleEndian(nonce.Slice(i * 4, 4));
        return s;
    }

    /// <summary>对单个 64 字节块做 ChaCha20 块函数：20 轮（10 次双轮），结果写回 state 的拷贝并加回初值。</summary>
    private static void ChaCha20Block(uint[] state, Span<byte> output)
    {
        Span<uint> x = stackalloc uint[16];
        state.CopyTo(x);
        for (int i = 0; i < 10; i++)
        {
            QuarterRound(x, 0, 4, 8, 12);
            QuarterRound(x, 1, 5, 9, 13);
            QuarterRound(x, 2, 6, 10, 14);
            QuarterRound(x, 3, 7, 11, 15);
            QuarterRound(x, 0, 5, 10, 15);
            QuarterRound(x, 1, 6, 11, 12);
            QuarterRound(x, 2, 7, 8, 13);
            QuarterRound(x, 3, 4, 9, 14);
        }
        for (int i = 0; i < 16; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(output.Slice(i * 4, 4), unchecked(x[i] + state[i]));
    }

    private static void QuarterRound(Span<uint> x, int a, int b, int c, int d)
    {
        x[a] += x[b]; x[d] = RotL(x[d] ^ x[a], 16);
        x[c] += x[d]; x[b] = RotL(x[b] ^ x[c], 12);
        x[a] += x[b]; x[d] = RotL(x[d] ^ x[a], 8);
        x[c] += x[d]; x[b] = RotL(x[b] ^ x[c], 7);
    }

    private static uint RotL(uint v, int n) => (v << n) | (v >> (32 - n));

    /// <summary>连续密钥流异或；state 的 counter 每块 +1。</summary>
    private static void XorStream(uint[] state, ReadOnlySpan<byte> input, Span<byte> output)
    {
        Span<byte> block = stackalloc byte[64];
        int offset = 0;
        while (offset < input.Length)
        {
            ChaCha20Block(state, block);
            int n = Math.Min(64, input.Length - offset);
            for (int i = 0; i < n; i++)
                output[offset + i] = (byte)(input[offset + i] ^ block[i]);
            offset += n;
            state[12] = unchecked(state[12] + 1);
        }
    }

    /// <summary>RFC 8439 §2.5 Poly1305：用 130 位模数 (2^130-5) 做累积，性能足矣（明文都是短文本）。</summary>
    private static void Poly1305(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message, Span<byte> tag)
    {
        byte[] rBytes = key[..16].ToArray();
        rBytes[3] &= 15; rBytes[7] &= 15; rBytes[11] &= 15; rBytes[15] &= 15;
        rBytes[4] &= 252; rBytes[8] &= 252; rBytes[12] &= 252;

        BigInteger r = new(rBytes, isUnsigned: true, isBigEndian: false);
        BigInteger s = new(key[16..32], isUnsigned: true, isBigEndian: false);
        BigInteger p = (BigInteger.One << 130) - 5;

        BigInteger acc = BigInteger.Zero;
        int offset = 0;
        while (offset < message.Length)
        {
            int n = Math.Min(16, message.Length - offset);
            byte[] block = new byte[n + 1];
            message.Slice(offset, n).CopyTo(block);
            block[n] = 1; // 追加 0x01 字节
            acc = ((acc + new BigInteger(block, isUnsigned: true, isBigEndian: false)) * r) % p;
            offset += n;
        }

        acc += s;
        byte[] result = acc.ToByteArray(isUnsigned: true, isBigEndian: false);
        for (int i = 0; i < TagSize; i++)
            tag[i] = i < result.Length ? result[i] : (byte)0;
    }
}
