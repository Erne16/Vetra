using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace Vetra;

/// <summary>
/// Uzantı desteği (WebView2'nin tarayıcı uzantısı özelliği). Uzantılar ya bir klasörden ya da Chrome Web Mağazası
/// bağlantısıyla yüklenir: mağaza paketi (.crx) Google'ın güncelleme sunucusundan, yalnızca siz "Ekle"ye basınca indirilir.
/// Sınır: WebView2'de uzantı simgeleri araç çubuğunda görünmez; açılır paneli ya da ayar sayfası olan uzantılar sekmede açılır.
/// </summary>
public static class Extensions
{
    public static string Root => Path.Combine(AppData.Folder, "extensions");

    /// <summary>Mağaza bağlantısından ya da doğrudan yazılmış 32 harflik kimlikten uzantı kimliğini çıkarır.</summary>
    public static string? ParseStoreId(string? input)
    {
        var m = Regex.Match(input ?? "", "(?<![a-p])([a-p]{32})(?![a-p])");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// Mağazadan .crx paketini indirip açar; uzantı klasörünü döndürür. Bağlantı Edge Eklentileri'ne aitse önce oradan,
    /// değilse önce Chrome Web Mağazası'ndan denenir; biri olmazsa diğeri denenir.
    /// </summary>
    public static async Task<string> DownloadFromStoreAsync(string id, bool preferEdge = false)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36 Edg/130.0");
        var chrome = "https://clients2.google.com/service/update2/crx?response=redirect&acceptformat=crx2,crx3&prodversion=130.0&x=id%3D" + id + "%26installsource%3Dondemand%26uc";
        var edge = "https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=redirect&x=id%3D" + id + "%26installsource%3Dondemand%26uc";
        Exception? last = null;
        foreach (var url in preferEdge ? new[] { edge, chrome } : new[] { chrome, edge })
        {
            try
            {
                using var response = await http.GetAsync(url);
                if (!response.IsSuccessStatusCode) { last = new InvalidDataException($"Mağaza yanıtı: {(int)response.StatusCode}"); continue; }
                var bytes = await response.Content.ReadAsByteArrayAsync();
                if (bytes.Length > 64 * 1024 * 1024) throw new InvalidDataException("Paket çok büyük.");
                if (bytes.Length < 16 || bytes[0] != 'C' || bytes[1] != 'r') { last = new InvalidDataException("Mağaza bu kimlikle bir paket vermedi."); continue; }
                var folder = Path.Combine(Root, id);
                ExtractCrx(bytes, folder);
                return folder;
            }
            catch (HttpRequestException ex) { last = new InvalidDataException("İndirilemedi (internet bağlantısı?): " + ex.Message); }
        }
        throw last ?? new InvalidDataException("Uzantı indirilemedi.");
    }

    /// <summary>CRX2/CRX3 paketinin başlığını atlayıp içindeki zip'i klasöre açar.</summary>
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
        using var zip = new ZipArchive(new MemoryStream(crx, (int)zipStart, crx.Length - (int)zipStart), ZipArchiveMode.Read);
        zip.ExtractToDirectory(folder); // klasör dışına yazmaya çalışan girdiler reddedilir
        if (!File.Exists(Path.Combine(folder, "manifest.json"))) throw new InvalidDataException("Pakette manifest.json yok.");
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

    /// <summary>İndirir, profile ekler ve ayarlara kaydeder; uzantının adını döndürür.</summary>
    public static async Task<string> InstallFromStoreAsync(CoreWebView2Profile profile, Prefs prefs, string id, bool edge)
    {
        var folder = await DownloadFromStoreAsync(id, edge);
        var added = await profile.AddBrowserExtensionAsync(folder);
        prefs.Extensions.RemoveAll(e => e.WebViewId == added.Id || e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
        prefs.Extensions.Add(new InstalledExtension { Folder = folder, Name = added.Name, WebViewId = added.Id, Enabled = true });
        prefs.Save();
        return added.Name;
    }

    /// <summary>Açılışta: kayıtlı uzantılar profile (yoksa) eklenir ve açık/kapalı durumları uygulanır.</summary>
    public static async Task SyncAsync(CoreWebView2Profile profile, Prefs prefs)
    {
        if (prefs.Extensions.Count == 0) return;
        try
        {
            var present = await profile.GetBrowserExtensionsAsync();
            foreach (var ext in prefs.Extensions.ToList())
            {
                if (!Directory.Exists(ext.Folder)) continue;
                var found = present.FirstOrDefault(p => p.Id == ext.WebViewId);
                try
                {
                    found ??= await profile.AddBrowserExtensionAsync(ext.Folder);
                    ext.WebViewId = found.Id;
                    if (found.IsEnabled != ext.Enabled) await found.EnableAsync(ext.Enabled);
                }
                catch { /* bu uzantı yüklenemedi; diğerleri devam etsin */ }
            }
            prefs.Save();
        }
        catch { }
    }
}
