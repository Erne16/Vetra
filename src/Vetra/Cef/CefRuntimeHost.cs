using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using CefSharp;
using CefSharp.Wpf.HwndHost;

namespace Vetra.Cef;

/// <summary>
/// Bağımsız Chromium (CEF) motoru yaşam döngüsü, DoH (Local State) ve ağ/gizlilik bayrakları.
/// Microsoft Edge WebView2 kullanmaz.
/// </summary>
public static class CefRuntimeHost
{
    public static string CacheRoot => Path.Combine(AppData.Folder, "CefCache");
    public static string ContainersRoot => Path.Combine(CacheRoot, "Containers");
    public static string LocalStatePath => Path.Combine(CacheRoot, "Local State");

    public static string EngineVersion =>
        CefSharp.Cef.IsInitialized == true
            ? $"Chromium {CefSharp.Cef.ChromiumVersion} (Bağımsız CEF {CefSharp.Cef.CefVersion})"
            : "Bağımsız Chromium (CEF)";

    /// <summary>
    /// Motorun teknik günlüğü; yalnızca geliştirici izinde (VETRA_TRACE) tutulur. Windows'un kendi tanılama izlemesi, motorun ayrıntılı kaydını
    /// çalışırken açabiliyor ve o zaman gizli pencereler dahil ziyaret edilen bütün adresler bu dosyaya yazılıyordu.
    /// </summary>
    private static string EngineLog => Path.Combine(AppData.Folder, "cef_debug.log");

    public static bool Initialize(Prefs prefs)
    {
        if (CefSharp.Cef.IsInitialized == true) return true;

        Directory.CreateDirectory(AppData.Folder);
        Directory.CreateDirectory(CacheRoot);
        Directory.CreateDirectory(ContainersRoot);

        // DNS-over-HTTPS ayarını Chromium global Local State dosyasına yaz.
        ConfigureDoHLocalState(prefs.DohMode, prefs.EffectiveDohTemplate());

        // Arayüz dili sitelere de gitsin (Accept-Language); Chromium'un kendi yerel ayarı da buna uysun.
        var turkish = prefs.Language == "tr" || (prefs.Language != "en" && System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr");
        var chromeMajor = CefSharp.Cef.ChromiumVersion.Split('.')[0];
        var settings = new CefSettings
        {
            Locale = turkish ? "tr" : "en-US",
            AcceptLanguageList = turkish ? "tr-TR,tr,en-US,en" : "en-US,en", // q değerlerini Chromium kendisi ekler
            // Temiz, sade Chrome dizesi (sürüm yalnızca ana sürüm: parmak izine katkısı azalır).
            UserAgent = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{chromeMajor}.0.0.0 Safari/537.36",
            RootCachePath = CacheRoot,
            CachePath = Path.Combine(CacheRoot, "Default"),
            PersistSessionCookies = true,
            LogSeverity = DebugTrace.Enabled ? LogSeverity.Warning : LogSeverity.Disable,
            LogFile = EngineLog,
        };
        if (!DebugTrace.Enabled) try { File.Delete(EngineLog); } catch { } // eski sürümden kalan

        // Geliştirici teşhisi: VETRA_REMOTE_DEBUGGING_PORT ortam değişkeni verilirse Chromium hata ayıklama bağlantısı (yalnızca bu bilgisayarda, 127.0.0.1) açılır.
        // Varsayılan kapalıdır; ayarlarda karşılığı yoktur.
        if (int.TryParse(Environment.GetEnvironmentVariable("VETRA_REMOTE_DEBUGGING_PORT"), out var debugPort) && debugPort is > 1023 and < 65536)
            settings.RemoteDebuggingPort = debugPort;
        if (prefs.DisableGpu)
        {
            settings.CefCommandLineArgs.Add("disable-gpu", "1");
            settings.CefCommandLineArgs.Add("disable-gpu-compositing", "1");
        }

        if (prefs.BlockWebRtcLeak)
            settings.CefCommandLineArgs.Add("force-webrtc-ip-handling-policy", "default_public_interface_only");

        if (Prefs.NormalizeProxy(prefs.ProxyServer) is { } proxy)
            settings.CefCommandLineArgs.Add("proxy-server", proxy);

        // Gereksiz arka plan ağ bağlantılarını ve telemetriyi kes.
        // Yardımcı işlemler de Vetra.exe olur (Chrome/Brave gibi). Gerekli dosya yanında yoksa (ör. geliştirme derlemesi) CefSharp'ın kendi yardımcısı kullanılır.
        if (Environment.ProcessPath is { } self && File.Exists(Path.Combine(AppContext.BaseDirectory, "CefSharp.BrowserSubprocess.Core.dll")))
            settings.BrowserSubprocessPath = self;

        // Yazım denetimi: Windows'un kendi sözlükleri kullanılır (sözlük indirmesi yok, internete bağlanmaz).
        // Chromium'un Google oturumunu bu bilgisayara bağlayan sistemi (BoundSessionCredentials) AÇIK kalmalıdır: oturum anahtarını sekmeler uyurken de
        // o yeniler. Kapatılınca (BoundSessionCredentialsKillSwitch) hesap, Google'a yirmi dakika uğranmayınca kapandı. Bkz. CookieKeeper.FinishAsync.
        // Konum Windows'un konum hizmetinden alınır. Motorun kendi yolu çevredeki kablosuz ağları Google'a gönderip sorar; o hizmet Vetra'ya kapalı
        // olduğundan siteler konumu hiç alamıyordu.
        settings.CefCommandLineArgs.Add("enable-features", "WinUseBrowserSpellChecker,LocationProviderManager:LocationProviderManagerMode/PlatformOnly");
        // CalculateNativeWinOcclusion: açılışta pencere DWM ile gizli başlar; Chromium bunu "örtülü pencere" sayıp çizmeyi geciktirmesin.
        // FedCm: sitelerdeki "Google ile oturum aç" kutusu. Motor kutuyu Chrome'un kendi penceresine çizmek ister; Vetra'da öyle bir pencere
        // olmadığından bütün tarayıcı çöküyordu. Kapalıyken siteler her zamanki giriş penceresini açar.
        // NetworkTimeServiceQuerying, Aim*: motor her açılışta Google'a saati ve aramadaki yapay zekâ kipinin uygunluğunu soruyordu.
        settings.CefCommandLineArgs.Add("disable-features", "CalculateNativeWinOcclusion,FedCm,NetworkTimeServiceQuerying,AimEnabled,AimServerEligibilityEnabled");
        settings.CefCommandLineArgs.Add("disable-backgrounding-occluded-windows", "1");
        settings.CefCommandLineArgs.Add("disable-background-networking", "1");
        // Motorun güncelleyicisi yirmiden fazla bileşen için Google'a bağlanır; kapalıdır. İptal edilen sertifikalar listesini ve Widevine'ı da yalnızca
        // o okur: biri kuruluysa güncelleyici açılır ama denetim adresi bu bilgisayarda kapalı bir kapıdır, dışarı hiçbir istek çıkmaz (bkz. RevocationList).
        if (!prefs.DrmEnabled) WidevineModule.Remove(CacheRoot);
        if (RevocationList.Installed(CacheRoot) is not null || WidevineModule.Installed(CacheRoot) is not null) settings.CefCommandLineArgs.Add("component-updater", "url-source=http://127.0.0.1:9/");
        else settings.CefCommandLineArgs.Add("disable-component-update", "1");
        settings.CefCommandLineArgs.Add("disable-domain-reliability", "1");
        settings.CefCommandLineArgs.Add("disable-sync", "1");
        settings.CefCommandLineArgs.Add("disable-default-apps", "1");
        settings.CefCommandLineArgs.Add("no-pings", "1");

        try { Extensions.ApplyPending(Extensions.Root, prefs.Extensions.Select(e => e.Folder).ToList()); } catch { } // bekleyen uzantı güncellemeleri

        // Etkin paketlenmiş/açılmış Chrome uzantılarını başlangıçta yükle.
        var extDirs = prefs.Extensions
            .Where(e => e.Enabled && Directory.Exists(e.Folder) && SafePaths.IsStrictlyUnder(e.Folder, Extensions.Root))
            .Select(e => e.Folder)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (extDirs.Count > 0)
            settings.CefCommandLineArgs.Add("load-extension", string.Join(",", extDirs));

        ExtensionControl.Attach(settings);
        if (!CefSharp.Cef.Initialize(settings, performDependencyCheck: true, browserProcessHandler: null)) return false;
        PageClicks.Install();
        return true;
    }

    public static void ConfigureDoHLocalState(string mode, string? template)
    {
        try
        {
            Directory.CreateDirectory(CacheRoot);
            JsonObject? root = null;
            try
            {
                if (File.Exists(LocalStatePath))
                    root = JsonNode.Parse(File.ReadAllText(LocalStatePath)) as JsonObject;
            }
            catch { }
            root ??= new JsonObject();

            var normalized = (mode ?? "cloudflare").Trim().ToLowerInvariant();
            if (normalized == "off")
            {
                root["dns_over_https"] = new JsonObject
                {
                    ["mode"] = "off",
                    ["templates"] = "",
                };
            }
            else
            {
                var tpl = string.IsNullOrWhiteSpace(template)
                    ? "https://cloudflare-dns.com/dns-query"
                    : template.Trim();
                root["dns_over_https"] = new JsonObject
                {
                    ["mode"] = "secure",
                    ["templates"] = tpl,
                };
            }

            var tmp = LocalStatePath + ".tmp";
            File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = false }));
            File.Move(tmp, LocalStatePath, overwrite: true);
        }
        catch { /* disk erişim hatası tarayıcı açılışını durdurmasın */ }
    }

    public static (bool Ok, string Mode, string Templates) ReadDoHLocalState()
    {
        try
        {
            if (!File.Exists(LocalStatePath)) return (false, "missing", "");
            var root = JsonNode.Parse(File.ReadAllText(LocalStatePath)) as JsonObject;
            var doh = root?["dns_over_https"] as JsonObject;
            var mode = doh?["mode"]?.GetValue<string>() ?? "unset";
            var tpl = doh?["templates"]?.GetValue<string>() ?? "";
            return (mode == "secure" && !string.IsNullOrWhiteSpace(tpl), mode, tpl);
        }
        catch (Exception ex)
        {
            return (false, "error", ex.Message);
        }
    }

    public static void Shutdown()
    {
        if (CefSharp.Cef.IsInitialized == true)
            CefSharp.Cef.Shutdown();
    }
}
