using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace InternalManagement.Infrastructure.Security;

/// <summary>
/// Pure-.NET RFC 6238 TOTP (Google Authenticator / Microsoft Authenticator) + RFC 4648 Base32
/// + AES-256-GCM secret protection at rest + HMAC-signed 2FA login challenge tokens.
/// </summary>
public static class TotpHelper
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int TimeStepSeconds = 30;
    private const int Digits = 6;

    public static string GenerateBase32Secret(int byteLength = 20)
    {
        var bytes = RandomNumberGenerator.GetBytes(byteLength);
        return ToBase32(bytes);
    }

    public static string BuildOtpAuthUri(string issuer, string accountName, string base32Secret)
    {
        var encodedIssuer = Uri.EscapeDataString(issuer);
        var encodedAccount = Uri.EscapeDataString(accountName);
        return $"otpauth://totp/{encodedIssuer}:{encodedAccount}?secret={base32Secret}&issuer={encodedIssuer}&algorithm=SHA1&digits={Digits}&period={TimeStepSeconds}";
    }

    public static string ComputeCode(string base32Secret, DateTime? utcNow = null)
    {
        var key = FromBase32(base32Secret);
        var counter = GetTimeStepNumber(utcNow ?? DateTime.UtcNow);
        return ComputeHotp(key, counter);
    }

    public static bool VerifyCode(string base32Secret, string? code, DateTime? utcNow = null, int allowedDriftSteps = 1)
    {
        if (string.IsNullOrWhiteSpace(base32Secret) || string.IsNullOrWhiteSpace(code))
            return false;

        var normalized = new string(code.Where(char.IsDigit).ToArray());
        if (normalized.Length != Digits)
            return false;

        byte[] key;
        try
        {
            key = FromBase32(base32Secret);
        }
        catch
        {
            return false;
        }

        var currentStep = GetTimeStepNumber(utcNow ?? DateTime.UtcNow);
        var actualBytes = Encoding.ASCII.GetBytes(normalized);

        for (var offset = -allowedDriftSteps; offset <= allowedDriftSteps; offset++)
        {
            var expected = ComputeHotp(key, currentStep + offset);
            var expectedBytes = Encoding.ASCII.GetBytes(expected);
            if (CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes))
                return true;
        }

        return false;
    }

    public static List<string> GenerateRecoveryCodes(int count = 8)
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var list = new List<string>(count);
        for (var i = 0; i < count; i++)
        {
            var bytes = RandomNumberGenerator.GetBytes(8);
            var sb = new StringBuilder(9);
            for (var j = 0; j < 8; j++)
            {
                if (j == 4) sb.Append('-');
                sb.Append(chars[bytes[j] % chars.Length]);
            }
            list.Add(sb.ToString());
        }
        return list;
    }

    public static string HashRecoveryCode(string code)
    {
        var normalized = new string(code.Trim().ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(bytes);
    }

    public static string ProtectSecret(string plainSecret, string masterSecret)
    {
        var key = DeriveKey(masterSecret, "moly-2fa-secret-v1");
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plainBytes = Encoding.UTF8.GetBytes(plainSecret);
        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[16];

        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag);

        var combined = new byte[nonce.Length + tag.Length + cipherBytes.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, nonce.Length);
        Buffer.BlockCopy(tag, 0, combined, nonce.Length, tag.Length);
        Buffer.BlockCopy(cipherBytes, 0, combined, nonce.Length + tag.Length, cipherBytes.Length);
        return "v1:" + Convert.ToBase64String(combined);
    }

    public static string? UnprotectSecret(string? protectedSecret, string masterSecret)
    {
        if (string.IsNullOrWhiteSpace(protectedSecret)) return null;
        if (!protectedSecret.StartsWith("v1:", StringComparison.Ordinal)) return protectedSecret;

        try
        {
            var raw = Convert.FromBase64String(protectedSecret[3..]);
            if (raw.Length < 29) return null;

            var nonce = raw[..12];
            var tag = raw[12..28];
            var cipherBytes = raw[28..];
            var plainBytes = new byte[cipherBytes.Length];

            var key = DeriveKey(masterSecret, "moly-2fa-secret-v1");
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipherBytes, tag, plainBytes);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch
        {
            return null;
        }
    }

    public static string CreatePendingLoginToken(Guid userId, DateTime expiresAtUtc, string masterSecret)
    {
        var payload = $"{userId:D}|{expiresAtUtc.Ticks}";
        var payloadB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(payload));
        var sig = ComputeHmac(payloadB64, masterSecret);
        return $"{payloadB64}.{sig}";
    }

    public static bool TryValidatePendingLoginToken(string? token, string masterSecret, out Guid userId)
    {
        userId = Guid.Empty;
        if (string.IsNullOrWhiteSpace(token)) return false;

        var parts = token.Split('.');
        if (parts.Length != 2) return false;

        var expectedSig = ComputeHmac(parts[0], masterSecret);
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(parts[1]),
                Encoding.ASCII.GetBytes(expectedSig)))
        {
            return false;
        }

        try
        {
            var payload = Encoding.UTF8.GetString(Convert.FromBase64String(parts[0]));
            var fields = payload.Split('|');
            if (fields.Length != 2) return false;
            if (!Guid.TryParse(fields[0], out userId)) return false;
            if (!long.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)) return false;
            return new DateTime(ticks, DateTimeKind.Utc) > DateTime.UtcNow;
        }
        catch
        {
            return false;
        }
    }

    private static long GetTimeStepNumber(DateTime utcNow)
        => new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)).ToUnixTimeSeconds() / TimeStepSeconds;

    private static string ComputeHotp(byte[] key, long counter)
    {
        var counterBytes = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(counterBytes);

        using var hmac = new HMACSHA1(key);
        var hash = hmac.ComputeHash(counterBytes);
        var offset = hash[^1] & 0x0F;
        var binary =
            ((hash[offset] & 0x7F) << 24) |
            ((hash[offset + 1] & 0xFF) << 16) |
            ((hash[offset + 2] & 0xFF) << 8) |
            (hash[offset + 3] & 0xFF);

        var otp = binary % (int)Math.Pow(10, Digits);
        return otp.ToString(new string('0', Digits), CultureInfo.InvariantCulture);
    }

    private static byte[] DeriveKey(string masterSecret, string purpose)
        => SHA256.HashData(Encoding.UTF8.GetBytes($"{purpose}:{masterSecret}"));

    private static string ComputeHmac(string data, string masterSecret)
    {
        var key = DeriveKey(masterSecret, "moly-2fa-pending-v1");
        using var hmac = new HMACSHA256(key);
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(data)));
    }

    public static string ToBase32(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                sb.Append(Base32Alphabet[(buffer >> (bitsLeft - 5)) & 31]);
                bitsLeft -= 5;
            }
        }
        if (bitsLeft > 0)
        {
            sb.Append(Base32Alphabet[(buffer << (5 - bitsLeft)) & 31]);
        }
        return sb.ToString();
    }

    public static byte[] FromBase32(string base32)
    {
        var cleaned = new string(base32.Trim().ToUpperInvariant().Where(c => c != '=' && !char.IsWhiteSpace(c)).ToArray());
        var output = new List<byte>(cleaned.Length * 5 / 8);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var c in cleaned)
        {
            var val = Base32Alphabet.IndexOf(c);
            if (val < 0) throw new FormatException($"Invalid Base32 character: {c}");
            buffer = (buffer << 5) | val;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                output.Add((byte)((buffer >> (bitsLeft - 8)) & 0xFF));
                bitsLeft -= 8;
            }
        }
        return output.ToArray();
    }
}
