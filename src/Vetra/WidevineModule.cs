using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Google'ın kapalı kaynaklı Widevine parçası: korumalı (DRM) video ve müziğin şifresini çözer. Vetra ile dağıtılmaz ve varsayılan kapalıdır;
/// kullanıcı Ayarlar'dan açınca doğrudan Google'dan indirilir. İptal listesinde olduğu gibi (bkz. <see cref="RevocationList"/>) motorun kendi
/// güncelleyicisi yerine Vetra indirir, Google'ın imzasını denetler ve motorun açılışta okuduğu klasöre koyar.
///
/// Sınır: Netflix gibi bazı siteler yayını ayrıca yalnızca Google'ın onaylayıp imzaladığı tarayıcılara verir (VMP). Vetra'nın böyle bir onayı yoktur.
/// </summary>
public static class WidevineModule
{
    private const string AppId = "oimompecagnajdejgnnjijobebaeigek";
    private const string CheckUrl = "https://update.googleapis.com/service/update2/json";
    private const string LibraryPath = "_platform_specific/win_x64/widevinecdm.dll";
    private const long MaxPackage = 80L * 1024 * 1024, MaxUnpacked = 200L * 1024 * 1024;

    /// <summary>Paketi imzalayan anahtarın SHA-256 özeti; Chromium'un kaynak kodundaki değerin aynısı (widevine_cdm_component_installer.cc).</summary>
    public const string SignerSha256 = "e8cecf4206d093496dd989e14104864a8fbd8612b9589bfb4fbb1ba9d38537ef";

    public sealed record Offer(string Url, string Sha256, Version Version);

    private static string FolderIn(string cacheRoot) => Path.Combine(cacheRoot, "WidevineCdm");
    private static string CheckedFile(string cacheRoot) => Path.Combine(FolderIn(cacheRoot), "vetra-son-denetim");

    /// <summary>Kurulu en yeni sürüm; yoksa null.</summary>
    public static Version? Installed(string cacheRoot)
    {
        try
        {
            return new DirectoryInfo(FolderIn(cacheRoot)).EnumerateDirectories()
                .Where(d => File.Exists(Path.Combine(d.FullName, "manifest.json")) && File.Exists(Path.Combine(d.FullName, LibraryPath)))
                .Select(d => Version.TryParse(d.Name, out var v) ? v : null).Where(v => v is not null).Max();
        }
        catch { return null; }
    }

    /// <summary>En son başarıyla bakılan zaman; hiç bakılmadıysa 1601.</summary>
    public static DateTime CheckedUtc(string cacheRoot) { try { return File.GetLastWriteTimeUtc(CheckedFile(cacheRoot)); } catch { return DateTime.MinValue; } }

    /// <summary>Google eski sürümleri zamanla geçersiz sayar; haftada bir bakılır.</summary>
    public static bool NeedsUpdate(string cacheRoot)
    {
        try
        {
            var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(CheckedFile(cacheRoot)); // dosya yoksa 1601 döner
            return age > TimeSpan.FromDays(7) || age < TimeSpan.Zero;
        }
        catch { return true; }
    }

    /// <summary>Yeni sürüm varsa indirip kurar. Motor onu bir sonraki açılışta yükler. Kurulu sürümü döndürür.</summary>
    public static async Task<Version> UpdateAsync(string cacheRoot, bool userInitiated)
    {
        using var http = AppNet.CreateClient("Korumalı içerik parçası (Google Widevine)", userInitiated, TimeSpan.FromMinutes(5));
        http.MaxResponseContentBufferSize = MaxPackage;
        using var question = new StringContent(CheckRequest(CefVersionForCheck), Encoding.UTF8, "application/json");
        using var answer = await http.PostAsync(CheckUrl, question).ConfigureAwait(false);
        answer.EnsureSuccessStatusCode();
        var offer = ParseAnswer(await answer.Content.ReadAsStringAsync().ConfigureAwait(false));
        if (Installed(cacheRoot) is not { } current || current < offer.Version)
        {
            var package = await http.GetByteArrayAsync(offer.Url).ConfigureAwait(false);
            if (!Convert.ToHexString(SHA256.HashData(package)).Equals(offer.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("İnen paketin özeti uyuşmuyor.");
            await Task.Run(() => Install(package, cacheRoot, SignerSha256)).ConfigureAwait(false);
        }
        File.WriteAllText(CheckedFile(cacheRoot), "");
        return Installed(cacheRoot) ?? throw new InvalidDataException("Paket kurulamadı.");
    }

    /// <summary>Kapatılmışsa dosyalar da silinir. Motor yüklüyken dosya kilitlidir; bu yüzden açılışta, motordan önce çağrılır.</summary>
    public static void Remove(string cacheRoot)
    {
        try { if (Directory.Exists(FolderIn(cacheRoot))) Directory.Delete(FolderIn(cacheRoot), recursive: true); }
        catch { /* bir sonraki açılışta yeniden denenir */ }
    }

    private const string CefVersionForCheck = "158.0.8127.108";

    /// <summary>Chromium'un güncelleyicisinin sorduğu soru. Kimlikler her seferinde yenidir; bilgisayara ya da kullanıcıya ait bir şey gönderilmez.</summary>
    public static string CheckRequest(string engineVersion) => JsonSerializer.Serialize(new
    {
        request = new Dictionary<string, object>
        {
            ["@os"] = "win",
            ["@updater"] = "chromium",
            ["acceptformat"] = "crx3,download,run", // üçü birden yazılmazsa sunucu paket önermez; "run" adımı gelse de çalıştırılmaz
            ["apps"] = new[] { new { appid = AppId, enabled = true, installsource = "ondemand", updatecheck = new { }, version = "0.0.0.0" } },
            ["arch"] = "x64",
            ["dedup"] = "cr",
            ["ismachine"] = false,
            ["os"] = new { arch = "x86_64", platform = "Windows", version = "10.0" },
            ["prodversion"] = engineVersion,
            ["protocol"] = "4.0",
            ["requestid"] = "{" + Guid.NewGuid() + "}",
            ["sessionid"] = "{" + Guid.NewGuid() + "}",
            ["updaterversion"] = engineVersion,
        },
    });

    /// <summary>Sunucunun yanıtından indirilecek paket. Yalnızca Google'ın https adresleri kabul edilir; asıl güvence paketin imzasıdır.</summary>
    public static Offer ParseAnswer(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text[Math.Max(0, text.IndexOf('{'))..]); // başındaki )]}' satırı JSON değildir
            var check = doc.RootElement.GetProperty("response").GetProperty("apps").EnumerateArray()
                .First(a => a.GetProperty("appid").GetString() == AppId).GetProperty("updatecheck");
            var version = Version.Parse(check.GetProperty("nextversion").GetString()!);
            foreach (var pipeline in check.GetProperty("pipelines").EnumerateArray())
                foreach (var step in pipeline.GetProperty("operations").EnumerateArray())
                {
                    if (step.GetProperty("type").GetString() != "download") continue;
                    var url = step.GetProperty("urls").EnumerateArray().Select(u => u.GetProperty("url").GetString()).FirstOrDefault(IsGoogle);
                    if (url is not null) return new Offer(url, step.GetProperty("out").GetProperty("sha256").GetString()!, version);
                }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException or FormatException or OverflowException)
        {
            throw new InvalidDataException("Google'ın yanıtı okunamadı.", ex);
        }
        throw new InvalidDataException("Google bu bilgisayar için paket önermedi.");
    }

    private static bool IsGoogle(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort &&
           (u.Host.EndsWith(".google.com", StringComparison.OrdinalIgnoreCase) || u.Host.EndsWith(".gvt1.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>İmzası doğrulanmış paketi sürüm klasörüne açar. Kurulu olandan eski sürüm kabul edilmez.</summary>
    public static void Install(byte[] package, string cacheRoot, string signerSha256)
    {
        var start = RevocationList.VerifyCrx3(package, signerSha256);
        using var zip = new ZipArchive(new MemoryStream(package, start, package.Length - start), ZipArchiveMode.Read);
        if (zip.GetEntry(LibraryPath) is null) throw new InvalidDataException("Pakette Widevine kitaplığı yok.");
        if (zip.Entries.Sum(e => e.Length) > MaxUnpacked) throw new InvalidDataException("Paket beklenenden büyük.");
        Version? version;
        using (var manifest = (zip.GetEntry("manifest.json") ?? throw new InvalidDataException("Pakette manifest.json yok.")).Open())
        using (var doc = JsonDocument.Parse(manifest))
            if (!Version.TryParse(doc.RootElement.GetProperty("version").GetString(), out version)) throw new InvalidDataException("Paketin sürümü okunamadı.");
        if (Installed(cacheRoot) is { } current && current >= version) return;

        // Önce adı sürüm olmayan bir klasöre açılır: motor yarım kalmış kurulumu görmez.
        var folder = FolderIn(cacheRoot);
        var temp = Path.Combine(folder, "hazirlanan");
        var target = Path.Combine(folder, version.ToString());
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        Directory.CreateDirectory(temp);
        zip.ExtractToDirectory(temp); // klasörün dışına çıkan adları .NET reddeder
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true); // eksik kalmış eski deneme
        Directory.Move(temp, target);
    }
}
