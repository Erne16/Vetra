using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Koruma: engelleme, HTTPS, adres temizleme

    private static string? HostOf(string? url)
        => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host)
            ? u.Host.ToLowerInvariant()
            : null;

    private void ApplyTrackingPrevention(CoreWebView2 core)
    {
        try
        {
            core.Profile.PreferredTrackingPreventionLevel = _prefs.StrictTrackingPrevention
                ? CoreWebView2TrackingPreventionLevel.Strict
                : CoreWebView2TrackingPreventionLevel.Balanced;
        }
        catch { /* eski çalışma zamanı: yok say */ }
    }

    private static ResType MapType(CoreWebView2WebResourceContext ctx) => ctx switch
    {
        CoreWebView2WebResourceContext.Document => ResType.Subdocument, // üst düzey belge ayrıca elenir
        CoreWebView2WebResourceContext.Stylesheet => ResType.Stylesheet,
        CoreWebView2WebResourceContext.Image => ResType.Image,
        CoreWebView2WebResourceContext.Media => ResType.Media,
        CoreWebView2WebResourceContext.Font => ResType.Font,
        CoreWebView2WebResourceContext.Script => ResType.Script,
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch => ResType.XmlHttpRequest,
        CoreWebView2WebResourceContext.Ping => ResType.Ping,
        CoreWebView2WebResourceContext.Websocket => ResType.WebSocket,
        _ => ResType.Other,
    };

    private static readonly CoreWebView2WebResourceContext[] FilteredContexts =
    {
        CoreWebView2WebResourceContext.Document, CoreWebView2WebResourceContext.Stylesheet, CoreWebView2WebResourceContext.Image,
        CoreWebView2WebResourceContext.Script, CoreWebView2WebResourceContext.XmlHttpRequest, CoreWebView2WebResourceContext.Fetch,
        CoreWebView2WebResourceContext.Ping, CoreWebView2WebResourceContext.Other,
    };

    private void OnResourceRequested(BrowserTab tab, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var top = tab.TopLevelUrl;
        var pageHost = HostOf(top);
        if (pageHost is null || _env is null) return;
        if (_prefs.SendGpc) { try { e.Request.Headers.SetHeader("Sec-GPC", "1"); } catch { } }
        tab.TotalRequests++; // engellenenler de dahil: sayfanın yapmaya çalıştığı tüm istekler
        var reqHost = HostOf(e.Request.Uri);
        var third = ThirdParties.IsThirdParty(pageHost, reqHost);
        if (third && tab.ThirdParty.Count < 400)
        {
            var key = ThirdParties.Registrable(reqHost);
            var (t0, b0) = tab.ThirdParty.GetValueOrDefault(key);
            tab.ThirdParty[key] = (t0 + 1, b0);
        }
        if (!_prefs.BlockAds || _prefs.IsDisabledFor(pageHost)) return;

        var url = e.Request.Uri;
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document &&
            string.Equals(url, top, StringComparison.OrdinalIgnoreCase))
            return; // sayfanın kendisi engellenmez

        if (!_filters.ShouldBlock(url, pageHost, MapType(e.ResourceContext))) return;

        e.Response = _env.CreateWebResourceResponse(null, 403, "Blocked", "Content-Type: text/plain");
        tab.BlockedCount++;
        if (third && ThirdParties.Registrable(reqHost) is { Length: > 0 } bk && tab.ThirdParty.TryGetValue(bk, out var cur)) tab.ThirdParty[bk] = (cur.Total, cur.Blocked + 1);
        AppState.RecordBlocked(HostOf(url) ?? "?");
        if (tab == Current) UpdateShield();
    }

    private void OnNavigationStarting(BrowserTab tab, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs e)
    {
        var uri = e.Uri;
        tab.IsLoading = true;
        if (tab == Current)
        {
            UpdateLoadingUi();
            HideInfoBar();                          // önceki sayfanın önerisi yeni sayfada anlamsız
            HideFillPopup();
            if (_pending is not null) _pendingNavigated = true; // giriş sonrası sayfa değişti: yenisi yüklenince teklif et
        }

        if (IsWebAddress(uri)) tab.IsStartPage = false; // başlangıç sayfasından bir siteye geçildi
        tab.PageLanguage = null;
        tab.InPageTranslated = false; // yeni belge: sayfa içi çeviri sıfırlanır
        if (tab == Current) UpdateTranslateIcon();
        if (!IsWebAddress(uri))
        {
            tab.TopLevelUrl = null; // data:, about: vb.
            tab.Favicon = null;
            return;
        }

        var host = HostOf(uri);
        var target = uri;
        if (!_prefs.IsDisabledFor(host))
        {
            if (_prefs.StripTrackingParams) target = UrlCleaner.Clean(target);
            if (_prefs.UpgradeToHttps && ShouldUpgrade(target))
                target = "https://" + target["http://".Length..];
        }

        if (target != uri)
        {
            // Adresi temizlenmiş/yükseltilmiş haliyle yeniden başlat.
            e.Cancel = true;
            tab.PendingRedirect = true;
            var upgraded = uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                           target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            Dispatcher.BeginInvoke(() =>
            {
                tab.UpgradeTarget = upgraded ? target : null;
                tab.UpgradeOriginal = upgraded ? "http://" + target["https://".Length..] : null;
                core.Navigate(target);
            });
            return;
        }

        if (!string.Equals(uri, tab.UpgradeTarget, StringComparison.OrdinalIgnoreCase))
        {
            tab.UpgradeTarget = null;
            tab.UpgradeOriginal = null;
        }
        tab.FallbackHttpUrl = null;
        if (HostOf(tab.TopLevelUrl) != host) tab.Favicon = null; // başka siteye geçildi: eski site simgesi kalmasın
        tab.TopLevelUrl = uri;
        tab.BlockedCount = 0;
        tab.TotalRequests = 0;
        tab.ThirdParty.Clear();
        tab.NavStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        if (tab == Current) UpdateShield();
    }

    // Kozmetik filtre CSS'ini sayfaya enjekte eder. CSP'den etkilenmesin diye (style-src engellemesi) önce
    // oluşturulabilir stil sayfası (adoptedStyleSheets) denenir; olmazsa <style> öğesine düşülür.
    private const string CosmeticScript = """
        (function (css) {
          if (window !== window.top) return;
          var t0 = performance.now(), took = -1;
          function apply() {
            try {
              if ('adoptedStyleSheets' in document && typeof CSSStyleSheet === 'function') {
                var sheet = new CSSStyleSheet();
                sheet.replaceSync(css);
                document.adoptedStyleSheets = Array.prototype.concat.call([], document.adoptedStyleSheets, [sheet]);
                took = performance.now() - t0;
                return true;
              }
            } catch (e) { }
            var p = document.head || document.documentElement;
            if (!p) return false;
            var s = document.createElement('style');
            s.textContent = css;
            p.appendChild(s);
            took = performance.now() - t0;
            return true;
          }
          if (!apply()) {
            var n = 0, t = setInterval(function () { if (apply() || ++n > 100) clearInterval(t); }, 30);
          }
          return took; // yalnızca ölçüm izi için (ms); -1: sonradan uygulanacak
        })(__CSS__);
        """;

    private async void ApplyCosmeticFilter(BrowserTab tab, CoreWebView2 core, CoreWebView2ContentLoadingEventArgs e)
    {
        try
        {
            if (e.IsErrorPage || !_prefs.BlockAds || !_prefs.HideAdPlaceholders) return;
            var host = HostOf(tab.TopLevelUrl);
            if (host is null || _prefs.IsDisabledFor(host)) return;

            var css = AppState.Cosmetic.BuildCss(host);
            if (css.Length == 0) return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            string script;
            if (ReferenceEquals(css, _cachedCss) && _cachedScript is not null)
            {
                script = _cachedScript;
            }
            else
            {
                script = CosmeticScript.Replace("__CSS__", System.Text.Json.JsonSerializer.Serialize(css));
                _cachedCss = css;
                _cachedScript = script;
            }
            var result = await core.ExecuteScriptAsync(script);
            if (DebugTrace.Enabled)
                DebugTrace.Write($"cosmetic host={host} css={css.Length / 1024}KB roundtrip={sw.ElapsedMilliseconds}ms inpage={result}ms");
        }
        catch
        {
            // Sekme kapanmış ya da sayfa değişmiş olabilir; kozmetik filtre başarısızlığı gezintiyi bozmamalı.
        }
    }

    private bool ShouldUpgrade(string url)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return false;
        var host = HostOf(url);
        if (host is null || _httpAllowed.Contains(host)) return false;
        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)) return false;
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _)) return false;
        if (!host.Contains('.')) return false; // tek etiketli iç ağ adları (ör. "router")
        return true;
    }

    private void ShowHttpsFallback(BrowserTab tab, string httpUrl)
    {
        var host = System.Net.WebUtility.HtmlEncode(HostOf(httpUrl) ?? httpUrl);
        tab.FallbackHttpUrl = httpUrl;
        tab.View.CoreWebView2.NavigateToString($$"""
            <!DOCTYPE html><html lang="tr"><head><meta charset="utf-8"><title>Güvenli bağlantı kurulamadı</title>
            <style>
              html,body{height:100%;margin:0;background:#1e1f24;color:#e6e6e6;font-family:Segoe UI,system-ui,sans-serif}
              main{max-width:560px;margin:0 auto;padding:12vh 24px}
              h1{font-weight:400;font-size:26px} p{color:#b6bcc6;line-height:1.55}
              button{margin-top:14px;padding:10px 18px;font-size:14px;border-radius:8px;border:1px solid #4c6ef5;
                background:transparent;color:#e6e6e6;cursor:pointer} button:hover{background:#2d2f36}
            </style></head><body><main>
              <h1>Güvenli bağlantı kurulamadı</h1>
              <p><b>{{host}}</b> HTTPS ile açılamadı. Site güvenli bağlantıyı desteklemiyor ya da erişilemiyor olabilir.</p>
              <p>Şifrelenmemiş HTTP ile devam ederseniz bu sayfayla ağınız arasındaki her şey (yazdıklarınız dahil) başkaları tarafından okunabilir ya da değiştirilebilir.</p>
              <button onclick="window.chrome.webview.postMessage('{{tab.Token}}|allowhttp')">Yine de HTTP ile devam et</button>
            </main></body></html>
            """);
    }

    private void AllowHttpOnce()
    {
        // Yalnızca tarayıcının kendi uyarı sayfası gösterilirken geçerlidir.
        var core = CurrentCore;
        if (core is null || Current?.FallbackHttpUrl is not { } url) return;
        if (IsWebAddress(core.Source)) return; // NavigateToString sayfasının Source'u data:/about:blank olabilir
        var host = HostOf(url);
        if (host is not null) _httpAllowed.Add(host);
        Current.FallbackHttpUrl = null;
        core.Navigate(url);
    }

    /// <summary>Reklam ve izleyici engellemeyi tamamen açar / kapatır (ağ engeli, kozmetik gizleme, yerleşik kurallar) ve sayfayı yeniler.</summary>
    private void ToggleAdBlock()
    {
        _prefs.BlockAds = !_prefs.BlockAds;
        try { _prefs.Save(); } catch { }
        UpdateShield();
        try { CurrentCore?.Reload(); } catch { }
        ShowToast(_prefs.BlockAds ? "Reklam engelleme açıldı." : "Reklam engelleme tamamen kapatıldı.");
    }

    private void UpdateShield()
    {
        var blocked = Current?.BlockedCount ?? 0;
        var total = Current?.TotalRequests ?? 0;
        var key = $"{blocked}/{total}/{_prefs.BlockAds}";
        if (key == _lastShieldText) return; // sayılar değişmediyse arayüze dokunma
        _lastShieldText = key;
        ShieldCount.Text = blocked.ToString();
        if (!_prefs.BlockAds) ShieldIcon.Fill = (System.Windows.Media.Brush)FindResource("Warn");
        else if (blocked > 0) ShieldIcon.Fill = (System.Windows.Media.Brush)FindResource("Accent");
        else ShieldIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
        var text = !_prefs.BlockAds
            ? Loc.T("Reklam engelleme kapalı. Açmak için tıklayın.")
            : Loc.Fmt("Bu sayfa {0} istek yaptı, {1} tanesi engellendi. Gizlilik ve koruma ayarları için tıklayın.", total, blocked);
        ShieldBtn.ToolTip = text;
        System.Windows.Automation.AutomationProperties.SetHelpText(ShieldBtn, $"toplam={total};engellenen={blocked}");
    }
}
