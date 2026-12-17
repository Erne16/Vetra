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

    public static bool Initialize(Prefs prefs)
    {
        if (CefSharp.Cef.IsInitialized == true) return true;

        Directory.CreateDirectory(AppData.Folder);
        Directory.CreateDirectory(CacheRoot);
        Directory.CreateDirectory(ContainersRoot);

        // DNS-over-HTTPS ayarını Chromium global Local State dosyasına yaz.
        ConfigureDoHLocalState(prefs.DohMode, prefs.EffectiveDohTemplate());

        var settings = new CefSettings
        {
            RootCachePath = CacheRoot,
            CachePath = Path.Combine(CacheRoot, "Default"),
            PersistSessionCookies = true,
            LogSeverity = LogSeverity.Warning,
            LogFile = Path.Combine(AppData.Folder, "cef_debug.log"),
        };

        if (prefs.BlockWebRtcLeak)
            settings.CefCommandLineArgs.Add("force-webrtc-ip-handling-policy", "default_public_interface_only");

        if (Prefs.NormalizeProxy(prefs.ProxyServer) is { } proxy)
            settings.CefCommandLineArgs.Add("proxy-server", proxy);

        // Gereksiz arka plan ağ bağlantılarını ve telemetriyi kes.
        settings.CefCommandLineArgs.Add("disable-background-networking", "1");
        settings.CefCommandLineArgs.Add("disable-component-update", "1");
        settings.CefCommandLineArgs.Add("disable-domain-reliability", "1");
        settings.CefCommandLineArgs.Add("disable-sync", "1");
        settings.CefCommandLineArgs.Add("disable-default-apps", "1");
        settings.CefCommandLineArgs.Add("no-pings", "1");

        // Etkin paketlenmiş/açılmış Chrome uzantılarını başlangıçta yükle.
        var extDirs = prefs.Extensions
            .Where(e => e.Enabled && Directory.Exists(e.Folder) && SafePaths.IsStrictlyUnder(e.Folder, Extensions.Root))
            .Select(e => e.Folder)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (extDirs.Count > 0)
            settings.CefCommandLineArgs.Add("load-extension", string.Join(",", extDirs));

        return CefSharp.Cef.Initialize(settings, performDependencyCheck: true, browserProcessHandler: null);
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
