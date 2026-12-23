using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vetra;

public static partial class Extensions
{
    /// <summary>Mağaza bağlantısından ya da doğrudan yazılmış 32 harflik kimlikten uzantı kimliğini çıkarır.</summary>
    public static string? ParseStoreId(string? input)
    {
        var m = Regex.Match(input ?? "", "(?<![a-p])([a-p]{32})(?![a-p])");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>CRX2/CRX3 paketinin başlığını atlayıp içindeki zip'i klasöre açar; hata olursa yarım kalan klasörü temizler.</summary>
    public static void ExtractCrx(byte[] crx, string folder)
    {
        if (crx.Length < 16 || crx[0] != 'C' || crx[1] != 'r' || crx[2] != '2' || crx[3] != '4')
            throw new InvalidDataException("Bu bir Chrome uzantı paketi değil (mağaza bağlantısı doğru mu?).");
        var version = BitConverter.ToUInt32(crx, 4);
        long zipStart = version switch
        {
            3 => 12L + BitConverter.ToUInt32(crx, 8),
            2 => 16L + BitConverter.ToUInt32(crx, 8) + BitConverter.ToUInt32(crx, 12),
            _ => throw new InvalidDataException("Bilinmeyen paket sürümü: " + version),
        };
        if (zipStart <= 0 || zipStart >= crx.Length) throw new InvalidDataException("Paket bozuk.");

        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        try
        {
            using var zip = new ZipArchive(new MemoryStream(crx, (int)zipStart, crx.Length - (int)zipStart), ZipArchiveMode.Read);

            // Zip bombası koruması: açılmış toplam boyut, dosya sayısı ve tek dosya boyutu sınırlıdır (sıkıştırılmış paket küçük
            // görünse de açılınca gigabaytlara çıkamaz).
            const long MaxTotal = 300L * 1024 * 1024, MaxEntry = 100L * 1024 * 1024;
            const int MaxEntries = 20000;
            long total = 0;
            if (zip.Entries.Count > MaxEntries) throw new InvalidDataException("Pakette çok fazla dosya var.");
            foreach (var entry in zip.Entries)
            {
                if (entry.Length > MaxEntry || (total += entry.Length) > MaxTotal)
                    throw new InvalidDataException("Paket açılınca çok büyük (en çok 300 MB). Güvenlik nedeniyle yüklenmedi.");
            }
            zip.ExtractToDirectory(folder); // klasör dışına yazmaya çalışan girdiler reddedilir
            if (!File.Exists(Path.Combine(folder, "manifest.json")))
                throw new InvalidDataException("Pakette manifest.json yok.");
        }
        catch
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { }
            throw;
        }
    }

    /// <summary>Uzantının adını, izinlerini ve site erişimlerini manifest.json dosyasından okur.</summary>
    public static (string Name, IReadOnlyList<string> Permissions) ReadManifestInfo(string folder)
    {
        var perms = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fallbackName = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        try
        {
            var path = Path.Combine(folder, "manifest.json");
            if (!File.Exists(path)) return (fallbackName, perms);
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                ? (n.GetString() ?? fallbackName)
                : fallbackName;
            if (name.StartsWith("__MSG_", StringComparison.Ordinal)) name = fallbackName;

            void CollectArray(string prop)
            {
                if (!root.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.String) continue;
                    var value = item.GetString();
                    if (!string.IsNullOrWhiteSpace(value) && seen.Add(value)) perms.Add(value);
                }
            }
            CollectArray("permissions");
            CollectArray("host_permissions");
            return (name, perms);
        }
        catch
        {
            return (fallbackName, perms);
        }
    }

    /// <summary>Klasördeki uzantı için Chromium (--load-extension) kimliğini (a..p arası 32 karakter) hesaplar.</summary>
    public static string ComputeExtensionId(string folder)
    {
        static string EncodeChromiumId(byte[] hash)
        {
            var chars = new char[32];
            for (var i = 0; i < 16; i++)
            {
                var b = hash[i];
                chars[i * 2] = (char)('a' + (b >> 4));
                chars[i * 2 + 1] = (char)('a' + (b & 0x0F));
            }
            return new string(chars);
        }

        try
        {
            var manifestPath = Path.Combine(folder, "manifest.json");
            if (File.Exists(manifestPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                if (doc.RootElement.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() is { } keyStr)
                {
                    var keyBytes = Convert.FromBase64String(keyStr);
                    return EncodeChromiumId(System.Security.Cryptography.SHA256.HashData(keyBytes));
                }
            }
        }
        catch { }

        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return EncodeChromiumId(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.Unicode.GetBytes(full)));
    }

    /// <summary>Uzantının en uygun raster simge yolunu (manifest.json içinden) döndürür; yoksa null.</summary>
    public static string? IconPathOf(string folder)
    {
        try
        {
            var manifestPath = Path.Combine(folder, "manifest.json");
            if (!File.Exists(manifestPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = doc.RootElement;

            string? PickFromElement(JsonElement el)
            {
                if (el.ValueKind == JsonValueKind.String) return el.GetString();
                if (el.ValueKind != JsonValueKind.Object) return null;
                foreach (var size in new[] { "32", "48", "64", "128", "16" })
                {
                    if (el.TryGetProperty(size, out var s) && s.ValueKind == JsonValueKind.String)
                        return s.GetString();
                }
                foreach (var prop in el.EnumerateObject())
                {
                    if (prop.Value.ValueKind == JsonValueKind.String)
                        return prop.Value.GetString();
                }
                return null;
            }

            string? rel = null;
            if (root.TryGetProperty("action", out var act) && act.ValueKind == JsonValueKind.Object && act.TryGetProperty("default_icon", out var ai))
                rel = PickFromElement(ai);
            if (rel is null && root.TryGetProperty("browser_action", out var ba) && ba.ValueKind == JsonValueKind.Object && ba.TryGetProperty("default_icon", out var bi))
                rel = PickFromElement(bi);
            if (rel is null && root.TryGetProperty("icons", out var icons))
                rel = PickFromElement(icons);
            if (string.IsNullOrWhiteSpace(rel)) return null;

            var full = Path.GetFullPath(Path.Combine(folder, rel.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar)));
            if (!SafePaths.IsStrictlyUnder(full, folder) || !File.Exists(full)) return null;
            var ext = Path.GetExtension(full).ToLowerInvariant();
            return ext is ".png" or ".jpg" or ".jpeg" or ".ico" or ".bmp" ? full : null;
        }
        catch { return null; }
    }

    /// <summary>Uzantının açılır paneli ya da ayar sayfası (sekmede açmak için), yoksa null.</summary>
    public static string? PageOf(string folder)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            var root = doc.RootElement;
            string? Get(params string[] path)
            {
                var e = root;
                foreach (var p in path) { if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(p, out e)) return null; }
                return e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            }
            return Get("action", "default_popup") ?? Get("browser_action", "default_popup") ?? Get("options_ui", "page") ?? Get("options_page");
        }
        catch { return null; }
    }

    /// <summary>Mağaza sayfasının adresi bir uzantı sayfasıysa (Chrome Web Mağazası / Edge Eklentileri) kimliği, değilse null.</summary>
    public static (string Id, bool Edge)? StorePageOf(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var host = uri.Host.ToLowerInvariant();
        var isChrome = host == "chromewebstore.google.com" || (host == "chrome.google.com" && uri.AbsolutePath.StartsWith("/webstore"));
        var isEdge = host == "microsoftedge.microsoft.com" && uri.AbsolutePath.Contains("/addons/detail/");
        if (!isChrome && !isEdge) return null;
        return ParseStoreId(uri.AbsolutePath) is { } id ? (id, isEdge) : null;
    }
}
