using System.IO;
using System.IO.Compression;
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

    public sealed record ReleaseInfo(string Tag, Version Version, string Notes, string InstallerUrl, string InstallerName, string SumsUrl, string SigUrl, string? PatchUrl = null, string? PatchName = null);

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

    /// <summary>CEF sürüm dizesinden (ör. "158.0.70") ana sürüm numarasını ("158") döndürür.</summary>
    public static string? CefMajorOf(string? cefVersion)
    {
        if (string.IsNullOrWhiteSpace(cefVersion)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(cefVersion.Trim(), @"^(\d{2,4})");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Uygulanabiliyorsa küçük yama paketini (Vetra-Patch-*), değilse tam paketi döndürür.</summary>
    public static (string Url, string Name) SelectPackage(ReleaseInfo release, bool canApplyPatch)
        => canApplyPatch && !string.IsNullOrEmpty(release.PatchUrl) && !string.IsNullOrEmpty(release.PatchName)
            ? (release.PatchUrl, release.PatchName)
            : (release.InstallerUrl, release.InstallerName);

    /// <summary>GitHub "releases/latest" yanıtını ayrıştırır. Taslak/ön sürüm, bozuk sürüm, eksik ya da güvenilmez dosya adresi → null.</summary>
    public static ReleaseInfo? ParseRelease(string json, string? currentCefVersion = null)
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
            var cefMajor = CefMajorOf(currentCefVersion);
            string? exe = null, exeName = null, zip = null, zipName = null, patch = null, patchName = null, sums = null, sig = null;
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                var url = a.GetProperty("browser_download_url").GetString();
                if (!IsTrustedAssetUrl(url)) continue;
                if (name.Equals("SHA256SUMS.txt", StringComparison.Ordinal)) sums = url;
                else if (name.Equals("SHA256SUMS.txt.sig", StringComparison.Ordinal)) sig = url;
                else if (cefMajor is not null && name.StartsWith("Vetra-Patch-", StringComparison.Ordinal) &&
                         name.EndsWith(".zip", StringComparison.Ordinal) &&
                         name.Contains($"-cef{cefMajor}-", StringComparison.OrdinalIgnoreCase))
                { patch = url; patchName = name; }
                else if (name.StartsWith("Vetra-", StringComparison.Ordinal) && !name.StartsWith("Vetra-Patch-", StringComparison.Ordinal) && name.EndsWith(".zip", StringComparison.Ordinal))
                { zip = url; zipName = name; }
                else if (name.StartsWith("Vetra-Kurulum-", StringComparison.Ordinal) && name.EndsWith(".exe", StringComparison.Ordinal)) { exe = url; exeName = name; }
            }
            var pkg = zip ?? exe;
            var pkgName = zipName ?? exeName;
            if (pkg is null || pkgName is null || sums is null || sig is null) return null;
            var notes = r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
            return new ReleaseInfo(tag!, version, notes.Length > 4000 ? notes[..4000] : notes, pkg, pkgName, sums, sig, patch, patchName);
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

    // ---- Otomatik güncelleme: saf karar mantığı (ağ ve arayüz yok; birim testleri bunlara bakar) ----

    public const int AutoCheckMinHours = 12;

    /// <summary>
    /// Arka plan denetimi yapılsın mı? Mutlak Sessizlik Modu, gizli pencere ve "kapalı" ayarı hiçbir koşulda ağ isteğine izin vermez;
    /// en az 12 saat geçmeden de denetlenmez (saat geriye alınmışsa denetim yapılır).
    /// </summary>
    public static bool ShouldAutoCheck(string? mode, bool silentMode, bool isPrivate, DateTime lastCheckUtc, DateTime nowUtc)
    {
        if (silentMode || isPrivate) return false;
        if (mode is not ("auto" or "notify")) return false;
        if (lastCheckUtc > nowUtc.AddHours(1)) return true; // saat geri alınmış / bozuk kayıt
        return nowUtc - lastCheckUtc >= TimeSpan.FromHours(AutoCheckMinHours);
    }

    /// <summary>Çalışan Vetra, kurulu kopya mı? Taşınabilir kopya kurulu klasörün üstüne sessizce yazılmaz.</summary>
    public static bool IsInstalledCopy(string? processPath, string installedExe)
    {
        if (string.IsNullOrWhiteSpace(processPath) || string.IsNullOrWhiteSpace(installedExe)) return false;
        try { return string.Equals(Path.GetFullPath(processPath), Path.GetFullPath(installedExe), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    /// <summary>Bu sürüm için kullanıcıya sorulsun mu? "Bu sürümü atla" denmiş sürüm tekrar sorulmaz; daha yeni sürüm sorulur.</summary>
    public static bool ShouldPromptVersion(Version latest, string? skippedVersion)
    {
        var skipped = ParseVersion(skippedVersion);
        return skipped is null || skipped != latest;
    }

    /// <summary>Hazırlanmış güncelleme kaydı (ready.json): hangi sürüm, hangi paket, paketin SHA-256 özeti.</summary>
    public sealed record ReadyInfo(string Version, string PackageName, string Sha256);

    public static void WriteReady(string versionDir, ReadyInfo info)
        => File.WriteAllText(Path.Combine(versionDir, "ready.json"), JsonSerializer.Serialize(info));

    /// <summary>Hazırlanmış güncelleme gerçekten bu sürüm ve özet için mi ve paket klasöründe Vetra.exe var mı? Bozuk/eksikse false.</summary>
    public static bool IsReadyValid(string versionDir, string expectedVersion, string expectedSha256)
    {
        try
        {
            var path = Path.Combine(versionDir, "ready.json");
            if (!File.Exists(path)) return false;
            var info = JsonSerializer.Deserialize<ReadyInfo>(File.ReadAllText(path));
            return info is not null && info.Version == expectedVersion &&
                   string.Equals(info.Sha256, expectedSha256, StringComparison.OrdinalIgnoreCase) &&
                   File.Exists(Path.Combine(versionDir, "pkg", "Vetra.exe"));
        }
        catch { return false; }
    }

    /// <summary>
    /// Zip'i güvenli açar: klasör dışına çıkan ("..\", mutlak yol) girişler, çok fazla dosya ve beklenenden büyük toplam boyut reddedilir (InvalidDataException).
    /// </summary>
    public static void ExtractZipSafe(string zipPath, string destDir, long maxTotalBytes = 1_500_000_000L, int maxEntries = 6000)
    {
        var root = Path.GetFullPath(destDir);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        using var zip = System.IO.Compression.ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > maxEntries) throw new InvalidDataException("Pakette çok fazla dosya var.");
        long total = 0;
        foreach (var e in zip.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(root, e.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Pakette klasör dışına çıkan bir yol var.");
            total += e.Length;
            if (total > maxTotalBytes) throw new InvalidDataException("Paket beklenenden büyük.");
        }
        Directory.CreateDirectory(root);
        foreach (var e in zip.Entries)
        {
            var target = Path.GetFullPath(Path.Combine(root, e.FullName));
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            e.ExtractToFile(target, overwrite: true);
        }
    }

    /// <summary>Geçici klasörde Vetra'nın kendi açtığı güncelleme ya da kurulum klasörü mü? ("Vetra-update-" ya da "Vetra-kurulum-" ve 32 haneli kimlik)</summary>
    public static bool IsTempLeftover(string folderName) => System.Text.RegularExpressions.Regex.IsMatch(folderName, "^Vetra-(update|kurulum)-[0-9a-f]{32}$");

    /// <summary>Updates klasöründe, korunacak sürüm dışındaki her şeyi siler (yarım kalmış ya da eski hazırlıklar).</summary>
    public static void CleanStaleStaging(string updatesRoot, string? keepVersion)
    {
        try
        {
            if (!Directory.Exists(updatesRoot)) return;
            foreach (var dir in Directory.EnumerateDirectories(updatesRoot))
            {
                if (keepVersion is not null && string.Equals(Path.GetFileName(dir), keepVersion, StringComparison.OrdinalIgnoreCase)) continue;
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
        }
        catch { }
    }

    public static string Sha256Hex(string path)
    {
        using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete); // hesaplanırken dosya silinebilsin
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    public static bool HashMatches(string path, string expectedHex) => string.Equals(Sha256Hex(path), expectedHex, StringComparison.OrdinalIgnoreCase);

    /// <summary>Kullanıcının yapıştırdığı SHA-256 özetini (boşluk/tire temizlenerek) hesaplanan özetle karşılaştırır.</summary>
    public static bool CompareHash(string? actualHex, string? expectedInput)
    {
        if (string.IsNullOrWhiteSpace(actualHex) || string.IsNullOrWhiteSpace(expectedInput)) return false;
        var clean = new string(expectedInput.Where(c => !char.IsWhiteSpace(c) && c != '-' && c != ':').ToArray());
        return clean.Length == 64 && clean.All(Uri.IsHexDigit) && string.Equals(actualHex.Trim(), clean, StringComparison.OrdinalIgnoreCase);
    }
}
