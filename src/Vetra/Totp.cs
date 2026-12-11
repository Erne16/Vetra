using System.Security.Cryptography;

namespace Vetra;

/// <summary>RFC 6238 zaman tabanlı tek kullanımlık kod (TOTP). Saf mantık: arayüz ya da saat kullanmaz (zaman dışarıdan verilir).</summary>
public static class Totp
{
    public sealed record Config(byte[] Secret, int Digits, int Period, string Algorithm);

    private const string B32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>Base32 (RFC 4648) çözer; boşluk, tire ve '=' yok sayılır. Geçersiz karakterde null.</summary>
    public static byte[]? DecodeBase32(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var bytes = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var raw in text)
        {
            if (raw is ' ' or '-' or '=') continue;
            var i = B32.IndexOf(char.ToUpperInvariant(raw));
            if (i < 0) return null;
            buffer = (buffer << 5) | i;
            bits += 5;
            if (bits >= 8) { bits -= 8; bytes.Add((byte)((buffer >> bits) & 0xFF)); }
        }
        return bytes.Count is >= 10 and <= 128 ? bytes.ToArray() : null;
    }

    /// <summary>Düz base32 sırrı ya da otpauth://totp/... bağlantısını ayrıştırır.</summary>
    public static Config? Parse(string? input)
    {
        var s = (input ?? "").Trim();
        if (s.Length == 0 || s.Length > 600) return null;
        int digits = 6, period = 30; var alg = "SHA1"; string? secretText = s;
        if (s.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(s, UriKind.Absolute, out var uri) || !uri.Host.Equals("totp", StringComparison.OrdinalIgnoreCase)) return null;
            secretText = null;
            foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = part.Split('=', 2);
                if (kv.Length != 2) continue;
                var v = Uri.UnescapeDataString(kv[1]);
                switch (kv[0].ToLowerInvariant())
                {
                    case "secret": secretText = v; break;
                    case "digits": if (!int.TryParse(v, out digits) || digits is < 6 or > 8) return null; break;
                    case "period": if (!int.TryParse(v, out period) || period is < 5 or > 300) return null; break;
                    case "algorithm": alg = v.ToUpperInvariant(); break;
                }
            }
        }
        if (alg is not ("SHA1" or "SHA256" or "SHA512")) return null;
        var secret = DecodeBase32(secretText);
        return secret is null ? null : new Config(secret, digits, period, alg);
    }

    public static string Code(Config c, DateTimeOffset now)
    {
        var counter = (ulong)(now.ToUnixTimeSeconds() / c.Period);
        var msg = new byte[8];
        for (var i = 7; i >= 0; i--) { msg[i] = (byte)(counter & 0xFF); counter >>= 8; }
        using HMAC mac = c.Algorithm switch { "SHA256" => new HMACSHA256(c.Secret), "SHA512" => new HMACSHA512(c.Secret), _ => new HMACSHA1(c.Secret) };
        var h = mac.ComputeHash(msg);
        var o = h[^1] & 0x0F;
        var bin = ((h[o] & 0x7F) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        var mod = 1; for (var i = 0; i < c.Digits; i++) mod *= 10;
        return (bin % mod).ToString().PadLeft(c.Digits, '0');
    }

    public static int SecondsLeft(Config c, DateTimeOffset now) => c.Period - (int)(now.ToUnixTimeSeconds() % c.Period);
}
