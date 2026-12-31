using System.IO;
using System.Net.Http;
using System.Windows;
using Vetra.Cef;

namespace Vetra;

/// <summary>
/// Uzantı desteği (WebView2'nin tarayıcı uzantısı özelliği). Uzantılar ya bir klasörden ya da Chrome Web Mağazası
/// bağlantısıyla yüklenir: mağaza paketi (.crx) Google'ın güncelleme sunucusundan, yalnızca siz "Ekle"ye basınca indirilir.
/// Sınır: WebView2'de uzantı simgeleri araç çubuğunda görünmez; açılır paneli ya da ayar sayfası olan uzantılar sekmede açılır.
/// </summary>
public static partial class Extensions
{
    public static string Root => Path.Combine(AppData.Folder, "extensions");

    /// <summary>
    /// Mağazadan .crx paketini indirip açar; uzantı klasörünü döndürür. Bağlantı Edge Eklentileri'ne aitse önce oradan,
    /// değilse önce Chrome Web Mağazası'ndan denenir; biri olmazsa diğeri denenir.
    /// </summary>
    public static async Task<string> DownloadFromStoreAsync(string id, bool preferEdge = false)
    {
        using var http = StoreClient("Uzantı indirme (mağaza)", userInitiated: true);
        return await DownloadAsync(http, id, preferEdge, Path.Combine(Root, id));
    }

    private static HttpClient StoreClient(string purpose, bool userInitiated) => AppNet.CreateClient(purpose, userInitiated, TimeSpan.FromSeconds(90),
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36 Edg/130.0");

    /// <summary>
    /// Mağazadan yüklenen uzantılara yeni sürüm çıkmış mı bakar, çıkmışsa imzasını denetleyip hazırlar. Daha fazla izin isteyen sürüm
    /// kendiliğinden hazırlanmaz: adı ve klasörü döner, kullanıcı onaylarsa <see cref="MarkReady"/> çağrılır.
    /// </summary>
    public static async Task<(List<(string Name, string Folder)> Ask, int Ready, int Failed)> CheckUpdatesAsync(Prefs prefs, bool userInitiated)
    {
        var ask = new List<(string, string)>();
        int ready = 0, failed = 0;
        using var http = StoreClient("Uzantı güncelleme denetimi (mağaza)", userInitiated);
        foreach (var ext in prefs.Extensions.ToList())
        {
            try
            {
                var id = Path.GetFileName(ext.Folder);
                if (id.Length != 32 || ParseStoreId(id) != id || !SafePaths.IsStrictlyUnder(ext.Folder, Root)) continue; // klasörden yüklenenin mağazası yok
                if (VersionOf(ext.Folder) is not { } current) continue;
                foreach (var edge in new[] { false, true })
                {
                    var xml = await http.GetStringAsync((edge ? "https://edge.microsoft.com/extensionwebstorebase/v1/crx" : "https://clients2.google.com/service/update2/crx")
                        + "?response=updatecheck&acceptformat=crx3&prodversion=" + CefSharp.Cef.ChromiumVersion + "&x=id%3D" + id + "%26v%3D" + current + "%26uc");
                    if (!IsNewerVersion(ParseUpdateCheck(xml), current)) continue;
                    var staged = Path.Combine(StagingRoot(Root), id);
                    if (!IsNewerVersion(VersionOf(staged), current)) await DownloadAsync(http, id, edge, staged);
                    if (!IsNewerVersion(VersionOf(staged), current)) break;
                    if (AsksForMore(ext.Folder, staged)) ask.Add((ext.Name, staged)); else { MarkReady(staged); ready++; }
                    break;
                }
            }
            catch (NetBlockedException) { return (ask, ready, failed + 1); }
            catch (Exception ex) { failed++; DebugTrace.Write("uzantı güncellenemedi: " + ex.Message); }
        }
        return (ask, ready, failed);
    }

    private static async Task<string> DownloadAsync(HttpClient http, string id, bool preferEdge, string folder)
    {
        var chrome = "https://clients2.google.com/service/update2/crx?response=redirect&acceptformat=crx3&prodversion=" + CefSharp.Cef.ChromiumVersion + "&x=id%3D" + id + "%26installsource%3Dondemand%26uc";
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
                RevocationList.VerifyExtension(bytes, id); // imzası uzantının kimliğine ait değilse açılmaz
                ExtractCrx(bytes, folder);
                return folder;
            }
            catch (HttpRequestException ex) { last = new InvalidDataException("İndirilemedi (internet bağlantısı?): " + ex.Message); }
        }
        throw last ?? new InvalidDataException("Uzantı indirilemedi.");
    }

    /// <summary>Kurulum öncesi uzantının manifest izinlerini kullanıcıya gösterip onay alır.</summary>
    public static bool ConfirmPermissions(Window? owner, string folder)
    {
        var (name, perms) = ReadManifestInfo(folder);
        var broad = perms.Any(p => p.Contains("<all_urls>", StringComparison.OrdinalIgnoreCase) || p.Contains("*://*/*", StringComparison.OrdinalIgnoreCase));
        var listText = perms.Count == 0
            ? "• Ek izin bildirilmemiş."
            : string.Join("\n", perms.Take(12).Select(p => "• " + p)) + (perms.Count > 12 ? $"\n• … ve {perms.Count - 12} izin daha" : "");

        var message = Loc.Fmt("“{0}” uzantısı şunları yapabilmek istiyor:\n\n{1}\n\n", name, listText) +
                      Loc.T("Sayfalara erişebilen bir uzantı, o sayfalara yazdıklarınızı da okuyabilir. Yalnızca güveniyorsanız ekleyin. Eklensin mi?");
        var icon = broad ? MessageBoxImage.Warning : MessageBoxImage.Question;
        var result = owner is not null
            ? Msg.Show(owner, message, "Uzantı izinleri", MessageBoxButton.YesNo, icon, MessageBoxResult.No)
            : Msg.Show(message, "Uzantı izinleri", MessageBoxButton.YesNo, icon, MessageBoxResult.No);
        return result == MessageBoxResult.Yes;
    }

    /// <summary>İndirir, (pencere verildiyse) izin onayı alır, profile ekler ve ayarlara kaydeder; uzantının adını döndürür.</summary>
    public static async Task<(string Name, bool Live)> InstallFromStoreAsync(VetraProfile profile, Prefs prefs, string id, bool edge, Window? owner = null)
    {
        var folder = await DownloadFromStoreAsync(id, edge);
        if (owner is not null && !ConfirmPermissions(owner, folder))
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { }
            throw new OperationCanceledException("Uzantı kurulumu iptal edildi.");
        }
        var added = await profile.AddBrowserExtensionAsync(folder);
        prefs.Extensions.RemoveAll(e => e.WebViewId == added.Id || e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
        prefs.Extensions.Add(new InstalledExtension { Folder = folder, Name = added.Name, WebViewId = added.Id, Enabled = true });
        prefs.Save();
        return (added.Name, added.IsLive);
    }

    /// <summary>
    /// Yeniden başlatmadan yüklenen uzantıyı Chromium kendi profilinde de hatırlar. Vetra'nın listesinden çıkarılmış ama orada kalmış olan
    /// (ör. kaldırma sırasında Vetra kapandıysa) açılışta temizlenir. Yalnızca Vetra'nın uzantı klasöründekilere dokunulur.
    /// </summary>
    private static async Task RemoveOrphansAsync(Prefs prefs)
    {
        try
        {
            foreach (var loaded in await ExtensionControl.ListAsync() ?? [])
                if (SafePaths.IsStrictlyUnder(loaded.Path, Root) && !prefs.Extensions.Any(e => e.Folder.Equals(loaded.Path, StringComparison.OrdinalIgnoreCase)))
                    await ExtensionControl.UninstallAsync(loaded.Id);
        }
        catch { }
    }

    /// <summary>Açılışta: kayıtlı uzantılar profile (yoksa) eklenir ve açık/kapalı durumları uygulanır.</summary>
    public static async Task SyncAsync(VetraProfile profile, Prefs prefs)
    {
        await RemoveOrphansAsync(prefs);
        if (prefs.Extensions.Count == 0) return;
        try
        {
            var present = await profile.GetBrowserExtensionsAsync();
            foreach (var ext in prefs.Extensions.ToList())
            {
                if (!Directory.Exists(ext.Folder) || !SafePaths.IsStrictlyUnder(ext.Folder, Root)) continue; // ayar dosyası başka bir klasörü gösteriyorsa yüklenmez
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
