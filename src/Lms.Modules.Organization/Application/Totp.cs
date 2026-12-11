using System.Security.Cryptography;
using System.Text;

namespace Lms.Modules.Organization.Application;

/// <summary>
/// Mã dùng một lần theo thời gian (TOTP, RFC 6238): HMAC-SHA1, bước 30 giây, 6 chữ số — tương thích Google/Microsoft Authenticator.
/// Thuần C# — xem tests.
/// </summary>
public static class Totp
{
    public const int StepSeconds = 30, Digits = 6;
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static byte[] NewSecret() => RandomNumberGenerator.GetBytes(20);

    public static long StepAt(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds() / StepSeconds;

    public static string Code(byte[] secret, long step, int digits = Digits)
    {
        Span<byte> counter = stackalloc byte[8];
        for (var i = 7; i >= 0; i--) { counter[i] = (byte)(step & 0xff); step >>= 8; }
        var hash = HMACSHA1.HashData(secret, counter);
        var offset = hash[^1] & 0x0f;
        var bin = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        var mod = (int)Math.Pow(10, digits);
        return (bin % mod).ToString(new string('0', digits));
    }

    /// <summary>
    /// Kiểm tra mã, chấp nhận lệch ±1 bước (đồng hồ điện thoại lệch ~30 giây). Trả về bước khớp, null nếu sai.
    /// lastUsedStep: bước đã dùng lần trước — không cho dùng lại cùng mã (chống phát lại).
    /// </summary>
    public static long? Verify(byte[] secret, string? code, DateTime nowUtc, long? lastUsedStep = null, int window = 1)
    {
        var c = new string((code ?? "").Where(char.IsDigit).ToArray());
        if (c.Length != Digits) return null;
        var now = StepAt(nowUtc);
        for (var s = now - window; s <= now + window; s++)
        {
            if (lastUsedStep is { } last && s <= last) continue;
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(secret, s)), Encoding.ASCII.GetBytes(c))) return s;
        }
        return null;
    }

    /// <summary>URI cho ứng dụng xác thực (quét QR): otpauth://totp/Issuer:account?secret=...&amp;issuer=...</summary>
    public static string ProvisioningUri(string issuer, string account, byte[] secret) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={ToBase32(secret)}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={StepSeconds}";

    public static string ToBase32(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Base32Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] FromBase32(string s)
    {
        var clean = s.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var ch in clean)
        {
            var v = Base32Alphabet.IndexOf(ch);
            if (v < 0) throw new FormatException("Chuỗi Base32 không hợp lệ.");
            buffer = (buffer << 5) | v; bits += 5;
            if (bits >= 8) { bytes.Add((byte)((buffer >> (bits - 8)) & 0xff)); bits -= 8; }
        }
        return [.. bytes];
    }

    /// <summary>Mã dự phòng dạng xxxx-xxxx (dùng một lần khi mất điện thoại).</summary>
    public static List<string> NewRecoveryCodes(int count = 10)
    {
        const string chars = "abcdefghjkmnpqrstuvwxyz23456789";
        return Enumerable.Range(0, count).Select(_ =>
        {
            var c = new string(Enumerable.Range(0, 8).Select(_ => chars[RandomNumberGenerator.GetInt32(chars.Length)]).ToArray());
            return $"{c[..4]}-{c[4..]}";
        }).ToList();
    }

    public static string HashRecoveryCode(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToLowerInvariant().Replace("-", "").Replace(" ", ""))));
}
