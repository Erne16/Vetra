using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Güncelleme denetiminin saf mantığı: sürüm karşılaştırma, GitHub sürüm yanıtının ayrıştırılması, ECDSA imza ve SHA-256 doğrulama.
/// Ağ ve arayüz burada yok (UpdateCheck.cs'te). Güven zinciri: gömülü açık anahtar → SHA256SUMS.txt imzası → dosya özeti.
/// Özel anahtar yalnızca yayıncıda durur (CI'da değil), bu yüzden GitHub hesabı ele geçirilse bile sahte sürüm imzalanamaz.
/// </summary>
public static class Updater
{
    public const string Repo = "Erne16/vetra";

    /// <summary>ECDSA P-256 açık anahtarı (SubjectPublicKeyInfo, base64). Eşi yalnızca yayıncıda.</summary>
    public const string PublicKeyBase64 =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEX+ncsHDGpsezYK5P2zP/aZar1D/iQcZJZszkTG+y6BuFr+1tB1T7M9/NLF3Q/D6vXv/uj+GqscYVRKB/qv3NnA==";

    public const long MaxInstallerBytes = 700L * 1024 * 1024;
    public const long MaxSmallFileBytes = 64 * 1024;

    public sealed record ReleaseInfo(string Tag, Version Version, string Notes, string InstallerUrl, string InstallerName, string SumsUrl, string SigUrl);

    /// <summary>"v0.6.1" / "0.6.1" → Version; bozuksa null. Ön ek (0.6.1-beta) kabul edilmez: yalnızca kesin sürümler.</summary>
    public static Version? ParseVersion(string? text)
    {
        var s = (text ?? "").Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        if (!System.Text.RegularExpressions.Regex.IsMatch(s, @"^\d{1,4}(\.\d{1,4}){1,3}$")) return null;
        return Version.TryParse(s, out var v) ? v : null;
    }

    public static bool IsNewer(Version latest, Version current) => latest > current;

    /// <summary>Yalnızca bu deponun sürüm dosyaları: https://github.com/Erne16/vetra/releases/download/...</summary>
    public static bool IsTrustedAssetUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host == "github.com" && string.IsNullOrEmpty(u.UserInfo) &&
           u.AbsolutePath.StartsWith($"/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase);

    /// <summary>GitHub "releases/latest" yanıtını ayrıştırır. Taslak/ön sürüm, bozuk sürüm, eksik ya da güvenilmez dosya adresi → null.</summary>
    public static ReleaseInfo? ParseRelease(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            if (r.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
            if (r.TryGetProperty("prerelease", out var p) && p.GetBoolean()) return null;
            var tag = r.GetProperty("tag_name").GetString();
            var version = ParseVersion(tag);
            if (version is null) return null;
            string? exe = null, exeName = null, zip = null, zipName = null, sums = null, sig = null;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                var url = a.GetProperty("browser_download_url").GetString();
                if (!IsTrustedAssetUrl(url)) continue;
                if (name.Equals("SHA256SUMS.txt", StringComparison.Ordinal)) sums = url;
                else if (name.Equals("SHA256SUMS.txt.sig", StringComparison.Ordinal)) sig = url;
                else if (name.StartsWith("Vetra-", StringComparison.Ordinal) && name.EndsWith(".zip", StringComparison.Ordinal)) { zip = url; zipName = name; }
                else if (name.StartsWith("Vetra-Kurulum-", StringComparison.Ordinal) && name.EndsWith(".exe", StringComparison.Ordinal)) { exe = url; exeName = name; }
            }
            var pkg = zip ?? exe;
            var pkgName = zipName ?? exeName;
            if (pkg is null || pkgName is null || sums is null || sig is null) return null;
            var notes = r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            return new ReleaseInfo(tag!, version, notes.Length > 4000 ? notes[..4000] : notes, pkg, pkgName, sums, sig);
        }
        catch { return null; }
    }

    /// <summary>İmza, SHA256SUMS.txt baytları üzerinde ECDSA P-256 / SHA-256 (IEEE P1363, 64 bayt).</summary>
    public static bool VerifySignature(byte[] data, byte[] signature, string publicKeyBase64 = PublicKeyBase64)
    {
        try
        {
            if (signature.Length != 64) return false;
            using var ec = ECDsa.Create();
            ec.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            return ec.VerifyData(data, signature, HashAlgorithmName.SHA256);
        }
        catch { return false; }
    }

    /// <summary>SHA256SUMS.txt içinden dosyanın beklenen özetini okur ("özet  dosya" satırları).</summary>
    public static string? ExpectedHash(string sumsText, string fileName)
    {
        foreach (var line in sumsText.Replace("\r", "").Split('\n'))
        {
            var parts = line.Split("  ", 2);
            if (parts.Length == 2 && parts[1].Trim() == fileName && parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit)) return parts[0].ToLowerInvariant();
        }
        return null;
    }

    public static string Sha256Hex(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    public static bool HashMatches(string path, string expectedHex) => string.Equals(Sha256Hex(path), expectedHex, StringComparison.OrdinalIgnoreCase);
}
