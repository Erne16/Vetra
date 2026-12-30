using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Koruma: engelleme, HTTPS, adres temizleme

    private readonly HashSet<string> _phishingAllowed = new(StringComparer.OrdinalIgnoreCase);
    private static readonly int _fpSeed = System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, 100_000);

    private static string? HostOf(string? url)
        => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host)
            ? u.Host.ToLowerInvariant()
            : null;

    private void ApplyTrackingPrevention(VetraWebCore core)
    {
        try
        {
            core.Profile.SetThirdPartyCookieExceptions(_prefs.DisabledHosts.Select(Prefs.SiteScope));
            core.Profile.PreferredTrackingPreventionLevel = _prefs.StrictTrackingPrevention
                ? VetraTrackingPreventionLevel.Strict
                : VetraTrackingPreventionLevel.Balanced;
        }
        catch { /* eski çalışma zamanı: yok say */ }
    }

    private static ResType MapType(VetraWebResourceContext ctx) => ctx switch
    {
        VetraWebResourceContext.Document => ResType.Subdocument, // üst düzey belge ayrıca elenir
        VetraWebResourceContext.Stylesheet => ResType.Stylesheet,
        VetraWebResourceContext.Image => ResType.Image,
        VetraWebResourceContext.Media => ResType.Media,
        VetraWebResourceContext.Font => ResType.Font,
        VetraWebResourceContext.Script => ResType.Script,
        VetraWebResourceContext.XmlHttpRequest or VetraWebResourceContext.Fetch => ResType.XmlHttpRequest,
        VetraWebResourceContext.Ping => ResType.Ping,
        VetraWebResourceContext.Websocket => ResType.WebSocket,
        _ => ResType.Other,
    };

    private void OnResourceRequested(BrowserTab tab, VetraWebResourceRequestedEventArgs e)
    {
        var top = tab.TopLevelUrl;
        var pageHost = HostOf(top);
        if (pageHost is null || _env is null) return;
        var off = _prefs.IsDisabledFor(pageHost); // kalkan bu sitede kapalı: isteklere hiç dokunulmaz, yalnızca sayılır
        if (_prefs.SendGpc && !off) { try { e.Request.Headers.SetHeader("Sec-GPC", "1"); } catch { } }
        tab.TotalRequests++; // engellenenler de dahil: sayfanın yapmaya çalıştığı tüm istekler
        var reqHost = HostOf(e.Request.Uri);
        var third = ThirdParties.IsThirdParty(pageHost, reqHost);
        if (third && !off && e.ResourceContext != VetraWebResourceContext.Document)
        {
            // Üçüncü taraflara sayfanın tam adresi (yol, sorgu) gitmez: yalnızca alan adı ("origin") gider. Sıkı kipte boş gider.
            try
            {
                if (e.Request.Headers.Contains("Referer") && Uri.TryCreate(top, UriKind.Absolute, out var topUri))
                    e.Request.Headers.SetHeader("Referer", _prefs.StrictReferer ? "" : topUri.GetLeftPart(UriPartial.Authority) + "/");
            }
            catch { }
        }
        if (third)
        {
            var key = ThirdParties.Registrable(reqHost);
            lock (tab.ThirdParty)
            {
                if (tab.ThirdParty.Count < 400)
                {
                    var (t0, b0) = tab.ThirdParty.GetValueOrDefault(key);
                    tab.ThirdParty[key] = (t0 + 1, b0);
                }
            }
        }
        if (off || !_prefs.BlockAds) return;

        var url = e.Request.Uri;
        if (e.ResourceContext == VetraWebResourceContext.Document &&
            string.Equals(url, top, StringComparison.OrdinalIgnoreCase))
            return; // sayfanın kendisi engellenmez

        if (!_filters.ShouldBlock(url, pageHost, MapType(e.ResourceContext), out var redirect)) return;

        e.Response = new VetraWebResourceResponse { StatusCode = 403, ReasonPhrase = "Blocked", Stub = RequestStubs.Find(redirect) };
        tab.BlockedCount++;
        if (third && ThirdParties.Registrable(reqHost) is { Length: > 0 } bk)
        {
            lock (tab.ThirdParty)
            {
                if (tab.ThirdParty.TryGetValue(bk, out var cur)) tab.ThirdParty[bk] = (cur.Total, cur.Blocked + 1);
            }
        }
        AppState.RecordBlocked(HostOf(url) ?? "?");
        Dispatcher.BeginInvoke(() => { if (tab == Current) UpdateShield(); });
    }

    private void OnNavigationStarting(BrowserTab tab, VetraWebCore core, VetraNavigationStartingEventArgs e)
    {
        var uri = e.Uri;
        tab.IsLoading = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (tab == Current)
            {
                UpdateLoadingUi();
                HideInfoBar();                          // önceki sayfanın önerisi yeni sayfada anlamsız
                HideFillPopup();
                if (_pending is not null) _pendingNavigated = true; // giriş sonrası sayfa değişti: yenisi yüklenince teklif et
            }
            else if (tab == Current?.SplitPartner && _pending is not null) _pendingNavigated = true;
        });

        if (IsWebAddress(uri)) tab.IsStartPage = false; // başlangıç sayfasından bir siteye geçildi
        tab.PageLanguage = null;
        tab.InPageTranslated = false; // yeni belge: sayfa içi çeviri sıfırlanır
        Dispatcher.BeginInvoke(() => { if (tab == Current) UpdateTranslateIcon(); });
        if (!IsWebAddress(uri))
        {
            core.Settings.IsScriptEnabled = true; // iç sayfalar ve uyarı ekranları her zaman betik çalıştırabilsin
            tab.TopLevelUrl = null; // data:, about: vb.
            tab.Favicon = null;
            return;
        }

        var host = HostOf(uri);
        core.Settings.IsScriptEnabled = !_prefs.IsJsDisabledFor(host);

        if (_prefs.PhishingProtection && !_prefs.IsDisabledFor(host) && host is not null &&
            !_phishingAllowed.Contains(host) && AppState.Phishing.IsDangerous(host))
        {
            e.Cancel = true;
            tab.PendingRedirect = false;
            tab.IsLoading = false;
            tab.PhishingBlockedUrl = uri;
            tab.BlockedCount++;
            AppState.RecordBlocked(host);
            Dispatcher.BeginInvoke(() => { UpdateLoadingUi(); UpdateShield(); ShowPhishingWarning(tab, uri); });
            return;
        }

        var target = uri;
        if (!e.HasBody && !_prefs.IsDisabledFor(host)) // form gönderiminde adres değiştirilmez: yeniden açmak yazılanları (giriş, sipariş) kaybettirirdi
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
        tab.PhishingBlockedUrl = null;
        if (HostOf(tab.TopLevelUrl) != host) { tab.Favicon = null; tab.Preview = null; } // başka siteye geçildi: eski site simgesi ve önizlemesi kalmasın
        tab.TopLevelUrl = uri;
        SyncEnginePermissions(tab, core, uri);
        tab.BlockedCount = 0;
        tab.TotalRequests = 0;
        lock (tab.ThirdParty) tab.ThirdParty.Clear();
        tab.NavStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        Dispatcher.BeginInvoke(() => { if (tab == Current) UpdateShield(); });
    }

    /// <summary>Bağlantı sayfa açmayıp indirmeye döndü: ekranda hâlâ önceki sayfa var, kalkan da onun adresine göre çalışmaya devam eder.</summary>
    private void RestorePageAddress(BrowserTab tab, VetraWebCore core, VetraDownloadOperation download)
    {
        var target = HostOf(tab.TopLevelUrl);
        if (target is null || target != HostOf(download.Uri) && target != HostOf(download.OriginalUri)) return;
        var page = core.Source;
        if (!IsWebAddress(page)) { tab.TopLevelUrl = null; return; }
        tab.TopLevelUrl = page;
        core.Settings.IsScriptEnabled = !_prefs.IsJsDisabledFor(HostOf(page));
    }

    // Kozmetik filtre CSS'ini sayfaya enjekte eder. CSP'den etkilenmesin diye (style-src engellemesi) önce
    // oluşturulabilir stil sayfası (adoptedStyleSheets) denenir; olmazsa <style> öğesine düşülür.
    private const string CosmeticScript = """
        (function (css) {
          if (window !== window.top) return;
          function apply() {
            try {
              if ('adoptedStyleSheets' in document && typeof CSSStyleSheet === 'function') {
                var sheet = new CSSStyleSheet();
                sheet.replaceSync(css);
                document.adoptedStyleSheets = Array.prototype.concat.call([], document.adoptedStyleSheets, [sheet]);
                return true;
              }
            } catch (e) { }
            var p = document.head || document.documentElement;
            if (!p) return false;
            var s = document.createElement('style');
            s.textContent = css;
            p.appendChild(s);
            return true;
          }
          if (!apply()) {
            var n = 0, t = setInterval(function () { if (apply() || ++n > 100) clearInterval(t); }, 30);
          }
        })(__CSS__);
        """;

    private void ApplyCosmeticFilter(BrowserTab tab, VetraWebCore core, VetraContentLoadingEventArgs e)
    {
        try
        {
            if (e.IsErrorPage || !_prefs.BlockAds || !_prefs.HideAdPlaceholders) return;
            var host = HostOf(tab.TopLevelUrl);
            if (host is null || _prefs.IsDisabledFor(host)) return;

            var css = AppState.Cosmetic.BuildCss(host, generic: !_filters.SkipsGenericHiding(tab.TopLevelUrl!));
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
            core.RunScript(script);
            if (DebugTrace.Enabled) DebugTrace.Write($"cosmetic host={host} css={css.Length / 1024}KB {sw.ElapsedMilliseconds}ms");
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
        static string T(string text) => System.Net.WebUtility.HtmlEncode(Loc.T(text));
        var title = T("Güvenli bağlantı kurulamadı");
        tab.View.CoreWebView2?.NavigateToString($$"""
            <!DOCTYPE html><html lang="{{(Loc.IsEnglish ? "en" : "tr")}}"><head><meta charset="utf-8"><title>{{title}}</title>
            <style>
              html,body{height:100%;margin:0;background:#1e1f24;color:#e6e6e6;font-family:Segoe UI,system-ui,sans-serif}
              main{max-width:560px;margin:0 auto;padding:12vh 24px}
              h1{font-weight:400;font-size:26px} p{color:#b6bcc6;line-height:1.55}
              button{margin-top:14px;padding:10px 18px;font-size:14px;border-radius:8px;border:1px solid #4c6ef5;
                background:transparent;color:#e6e6e6;cursor:pointer} button:hover{background:#2d2f36}
            </style></head><body><main>
              <h1>{{title}}</h1>
              <p>{{string.Format(T("{0} güvenli bağlantıyla açılamadı. Site bunu desteklemiyor ya da o an erişilemiyor olabilir."), "<b>" + host + "</b>")}}</p>
              <p>{{T("Güvenli olmadan devam ederseniz, bu sayfada yazdıklarınızı aynı ağdaki başkaları okuyabilir ya da değiştirebilir.")}}</p>
              <button onclick="window.chrome.webview.postMessage('{{tab.Token}}|allowhttp')">{{T("Yine de devam et")}}</button>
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

    private void ShowPhishingWarning(BrowserTab tab, string url)
    {
        var host = System.Net.WebUtility.HtmlEncode(HostOf(url) ?? url);
        tab.PhishingBlockedUrl = url;
        var title = System.Net.WebUtility.HtmlEncode(Loc.T("Tehlikeli site engellendi"));
        var msg1 = string.Format(System.Net.WebUtility.HtmlEncode(Loc.T("{0} adresi yerel oltalama ve zararlı site listesinde yer alıyor.")), $"<b>{host}</b>");
        var msg2 = System.Net.WebUtility.HtmlEncode(Loc.T("Bu sayfa parolalarınızı veya kişisel bilgilerinizi çalmaya çalışıyor olabilir. Bu siteye devam etmemeniz önerilir."));
        var backLbl = System.Net.WebUtility.HtmlEncode(Loc.T("Güvenli yere dön"));
        var openLbl = System.Net.WebUtility.HtmlEncode(Loc.T("Riski biliyorum, yine de aç"));

        if (tab.View.CoreWebView2 is not { } core) return;
        core.Settings.IsScriptEnabled = true;
        core.NavigateToString($$"""
            <!DOCTYPE html><html lang="{{(Loc.IsEnglish ? "en" : "tr")}}"><head><meta charset="utf-8"><title>{{title}}</title>
            <style>
              html,body{height:100%;margin:0;background:#1b1114;color:#f5ecee;font-family:"Segoe UI Variable Text",Segoe UI,system-ui,sans-serif}
              main{max-width:580px;margin:0 auto;padding:12vh 24px}
              .badge{display:inline-block;padding:5px 12px;border-radius:999px;background:#3a1921;border:1px solid #e05d6f;color:#ffb4be;font-size:12px;font-weight:600;margin-bottom:14px}
              h1{font-weight:600;font-size:28px;margin:0 0 12px} p{color:#d3c2c6;line-height:1.6}
              .actions{display:flex;gap:10px;flex-wrap:wrap;margin-top:22px}
              button{padding:11px 18px;font-size:14px;border-radius:8px;cursor:pointer;font-family:inherit}
              .primary{background:#e05d6f;border:1px solid #e05d6f;color:#14080a;font-weight:600}
              .primary:hover{background:#f07182}
              .sec{background:transparent;border:1px solid #6e454d;color:#e6d7da}
              .sec:hover{background:#29181d}
            </style></head><body><main>
              <span class="badge">Vetra Shield</span>
              <h1>{{title}}</h1>
              <p>{{msg1}}</p>
              <p>{{msg2}}</p>
              <div class="actions">
                <button class="primary" onclick="window.chrome.webview.postMessage('{{tab.Token}}|phishingback')">{{backLbl}}</button>
                <button class="sec" onclick="window.chrome.webview.postMessage('{{tab.Token}}|allowphishing')">{{openLbl}}</button>
              </div>
            </main></body></html>
            """);
    }

    private void AllowPhishingOnce()
    {
        var core = CurrentCore;
        if (core is null || Current?.PhishingBlockedUrl is not { } url || IsWebAddress(core.Source)) return;
        var host = HostOf(url);
        if (host is not null) _phishingAllowed.Add(host);
        Current.PhishingBlockedUrl = null;
        core.Navigate(url);
    }

    private void PhishingGoBack()
    {
        var core = CurrentCore;
        if (core is null || Current is null) return;
        Current.PhishingBlockedUrl = null;
        if (core.CanGoBack) core.GoBack();
        else ShowStartPage(Current);
    }

    private async Task ApplyMouseGesturesAsync(BrowserTab tab, VetraWebCore core)
    {
        try
        {
            if (_prefs.MouseGestures)
            {
                if (tab.GestureScriptId is null)
                {
                    var script = GestureScript(tab.Token);
                    tab.GestureScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(script);
                    await core.ExecuteScriptAsync(script);
                }
                else
                {
                    await core.ExecuteScriptAsync("window.__vetraGesturesOn = true;");
                }
            }
            else if (tab.GestureScriptId is not null)
            {
                core.RemoveScriptToExecuteOnDocumentCreated(tab.GestureScriptId);
                tab.GestureScriptId = null;
                await core.ExecuteScriptAsync("window.__vetraGesturesOn = false;");
            }
        }
        catch { }
    }

    private static string GestureScript(string token)
    {
        static string J(string s) => System.Text.Json.JsonSerializer.Serialize(s);
        return $$"""
        (function(){
          window.__vetraGesturesOn = true;
          if (window.__vetraGestureHooked) return;
          window.__vetraGestureHooked = true;
          var post = window.chrome.webview.postMessage.bind(window.chrome.webview);
          var tok = {{J(token)}};
          var labels = {
            L: '← ' + {{J(Loc.T("Geri"))}},
            R: '→ ' + {{J(Loc.T("İleri"))}},
            D: '↓ ' + {{J(Loc.T("Yeni sekme"))}},
            DR: '↓→ ' + {{J(Loc.T("Sekmeyi kapat"))}},
            U: '↑ ' + {{J(Loc.T("Yukarı çık"))}}
          };
          var down = false, sx = 0, sy = 0, seq = '', suppressMenu = false, hud = null;
          function showHud(text) {
            if (!hud) {
              hud = document.createElement('div');
              hud.style.cssText = 'position:fixed;left:50%;top:42%;transform:translate(-50%,-50%);z-index:2147483647;padding:10px 18px;border-radius:14px;background:rgba(23,24,28,0.88);border:1px solid rgba(124,156,255,0.45);color:#E8EAED;font:600 14px/1.3 Segoe UI,system-ui,sans-serif;pointer-events:none;box-shadow:0 8px 28px rgba(0,0,0,0.45);backdrop-filter:blur(8px);';
              (document.body || document.documentElement).appendChild(hud);
            }
            hud.textContent = text;
            hud.style.display = 'block';
          }
          function hideHud() { if (hud) hud.style.display = 'none'; }
          addEventListener('mousedown', function(e) {
            if (!window.__vetraGesturesOn || !e.isTrusted || e.button !== 2) return;
            down = true; sx = e.clientX; sy = e.clientY; seq = '';
          }, true);
          addEventListener('mousemove', function(e) {
            if (!down || !window.__vetraGesturesOn) return;
            var dx = e.clientX - sx, dy = e.clientY - sy;
            if (Math.hypot(dx, dy) < 48) return;
            var dir = Math.abs(dx) >= Math.abs(dy) ? (dx > 0 ? 'R' : 'L') : (dy > 0 ? 'D' : 'U');
            sx = e.clientX; sy = e.clientY;
            if (seq.length < 2 && seq[seq.length - 1] !== dir) seq += dir;
            if (labels[seq]) showHud(labels[seq]);
            else hideHud();
          }, true);
          addEventListener('mouseup', function(e) {
            if (!down || e.button !== 2) return;
            down = false;
            hideHud();
            if (window.__vetraGesturesOn && labels[seq]) {
              suppressMenu = true;
              post(tok + '|gesture|' + seq);
            }
            seq = '';
          }, true);
          addEventListener('contextmenu', function(e) {
            if (suppressMenu) {
              suppressMenu = false;
              e.preventDefault();
              e.stopImmediatePropagation();
            }
          }, true);
          addEventListener('blur', function() { down = false; seq = ''; hideHud(); }, true);
        })();
        """;
    }

    /// <summary>
    /// Sayfa oluşurken (gömülü başka siteler dahil bütün çerçevelerde) çalışan koruma betiğini sekmeye ekler: GPC işareti, parmak izi koruması, dikkat
    /// kalkanı ve listelerin siteye özel kuralları. Ayarlar, listeler ya da kalkanın kapalı olduğu siteler değişince yenilenir.
    /// </summary>
    private async Task ApplyPageProtectionAsync(BrowserTab tab, VetraWebCore core)
    {
        await tab.ProtectionGate.WaitAsync(); // aynı anda iki kez eklenirse eski betik sekmede unutulur ve kapatılamazdı
        try
        {
            var script = ProtectionScript();
            if (script == tab.ProtectionScript) return;
            var old = tab.ProtectionScriptId;
            tab.ProtectionScript = script;
            tab.ProtectionScriptId = script is null ? null : await core.AddScriptToExecuteOnDocumentCreatedAsync(script, foreignFrames: true);
            if (old is not null) core.RemoveScriptToExecuteOnDocumentCreated(old);
        }
        catch { }
        finally { tab.ProtectionGate.Release(); }
    }

    /// <summary>Sekmenin ilk sayfasından önce kuralların yüklenmesini bekler (yavaş diskte en çok 1,5 sn), sonra koruma betiğini tamamlar.</summary>
    private async Task AwaitProtectionAsync(BrowserTab tab)
    {
        if (!AppState.FiltersLoaded.IsCompleted) await Task.WhenAny(AppState.FiltersLoaded, Task.Delay(1500));
        if (tab.View.CoreWebView2 is { } core) await ApplyPageProtectionAsync(tab, core);
    }

    /// <summary>Listeler yeniden yüklendi: açık sekmeler bir sonraki sayfada yeni kuralları kullansın.</summary>
    internal void RefreshPageProtection()
    {
        foreach (var tab in _tabs.ToList())
            if (tab.View.CoreWebView2 is { } core) _ = ApplyPageProtectionAsync(tab, core);
    }

    private string? ProtectionScript()
    {
        var rules = _prefs.BlockAds ? AppState.Scriptlets.Script : "";
        if (!_prefs.SendGpc && !_prefs.BlockFingerprinting && !_prefs.AttentionShield && rules.Length == 0) return null;
        var off = System.Text.Json.JsonSerializer.Serialize(_prefs.DisabledHosts.Select(Prefs.SiteScope).Distinct().Order());
        var gpc = _prefs.SendGpc ? "try{Object.defineProperty(Navigator.prototype,'globalPrivacyControl',{get:()=>true,configurable:true})}catch(e){}" : "";
        return $$"""
            (function(){
              // Kalkanın kapalı olduğu sitede hiçbir şey yapılmaz. Çerçevelerde karar, adres çubuğundaki siteye göre verilir.
              var off = {{off}}, host = location.hostname, up = location.ancestorOrigins;
              // Robot doğrulaması (captcha) kutuları bozulmasın.
              if (/(^|\.)(challenges\.cloudflare\.com|hcaptcha\.com|recaptcha\.net|turnstile\.com)$/i.test(host)) return;
              if (/(^|\.)google\.com$/i.test(host) && location.pathname.indexOf('/recaptcha') === 0) return;
              try { if (up && up.length) host = new URL(up[up.length - 1]).hostname || host; } catch(e){}
              host = (host || '').toLowerCase();
              for (var k = 0; k < off.length; k++) if (host === off[k] || host.endsWith('.' + off[k])) return;
              {{gpc}}
              {{(_prefs.BlockFingerprinting ? FingerprintScript(_fpSeed) : "")}}
              {{(_prefs.AttentionShield ? AttentionScript() : "")}}
              {{(rules.Length > 0 ? "try{\n" + rules + "\n}catch(e){}" : "")}}
            })();
            """;
    }

    private static string FingerprintScript(int seed) => $$"""
        (function(){
          if (window.__vetraFp) return; window.__vetraFp = true;
          var seed = {{seed}} | 0;
          // Aynı oturumda aynı piksel hep aynı sapmayı alır (iki çağrıyı karşılaştırarak gürültü anlaşılamasın), siteler arası fark yok.
          function delta(i){ var x = (Math.imul(i + 1, 2654435761) ^ seed) >>> 0; return (x % 3) - 1; }
          function clamp(v){ return v < 0 ? 0 : v > 255 ? 255 : v; }
          function farble(img){ try { var d = img.data; for (var i = 0; i < d.length; i += 4 * 37) d[i] = clamp(d[i] + delta(i)); } catch(e){} return img; }
          try {
            var CTX = CanvasRenderingContext2D.prototype, gid = CTX.getImageData;
            CTX.getImageData = function(){ return farble(gid.apply(this, arguments)); };
            // Sayfanın kendi tuvaline dokunulmaz: gürültü yalnızca dışarı verilen kopyaya eklenir.
            var copyOf = function(c){
              var t = document.createElement('canvas'); t.width = c.width; t.height = c.height;
              var x = t.getContext('2d'); x.drawImage(c, 0, 0);
              x.putImageData(farble(gid.call(x, 0, 0, t.width, t.height)), 0, 0);
              return t;
            };
            var gtd = HTMLCanvasElement.prototype.toDataURL;
            HTMLCanvasElement.prototype.toDataURL = function(){
              try { if (this.width * this.height > 0 && this.width * this.height <= 4194304) return gtd.apply(copyOf(this), arguments); } catch(e){}
              return gtd.apply(this, arguments);
            };
            var gtb = HTMLCanvasElement.prototype.toBlob;
            HTMLCanvasElement.prototype.toBlob = function(){
              try { if (this.width * this.height > 0 && this.width * this.height <= 4194304) return gtb.apply(copyOf(this), arguments); } catch(e){}
              return gtb.apply(this, arguments);
            };
          } catch(e){}
          try {
            var seen = new WeakSet(), gcd = AudioBuffer.prototype.getChannelData;
            AudioBuffer.prototype.getChannelData = function(){
              var a = gcd.apply(this, arguments);
              try { if (a && a.length > 0 && !seen.has(a)) { seen.add(a); a[0] += ((seed % 7) - 3) * 1e-7; } } catch(e){}
              return a;
            };
          } catch(e){}
          try {
            Object.defineProperty(Navigator.prototype, 'hardwareConcurrency', { get: function(){ return 4; }, configurable: true });
            Object.defineProperty(Navigator.prototype, 'deviceMemory', { get: function(){ return 4; }, configurable: true });
            if ('getBattery' in Navigator.prototype) Navigator.prototype.getBattery = function(){ return Promise.reject(new DOMException('Not allowed', 'NotAllowedError')); };
          } catch(e){}
          try {
            var hookGl = function(P){
              if (!P || !P.prototype || !P.prototype.getParameter) return;
              var gp = P.prototype.getParameter;
              P.prototype.getParameter = function(p){
                if (p === 37445) return 'Generic';
                if (p === 37446) return 'Generic Renderer';
                return gp.apply(this, arguments);
              };
            };
            hookGl(window.WebGLRenderingContext);
            hookGl(window.WebGL2RenderingContext);
          } catch(e){}
        })();
        """;

    /// <summary>Reklam ve izleyici engellemeyi tamamen açar / kapatır (ağ engeli, kozmetik gizleme, yerleşik kurallar) ve sayfayı yeniler.</summary>
    private void ToggleAdBlock()
    {
        _prefs.BlockAds = !_prefs.BlockAds;
        try { _prefs.Save(); } catch { }
        _ = ApplyShieldAsync(reload: true, Current);
        ShowToast(_prefs.BlockAds ? "Reklam engelleme açıldı." : "Reklam engelleme tamamen kapatıldı.");
    }

    private void UpdateShield()
    {
        var blocked = Current?.BlockedCount ?? 0;
        var total = Current?.TotalRequests ?? 0;
        var siteOff = _prefs.BlockAds && _prefs.IsDisabledFor(HostOf(Current?.TopLevelUrl));
        var key = $"{blocked}/{total}/{_prefs.BlockAds}/{siteOff}";
        if (key == _lastShieldText) return; // sayılar değişmediyse arayüze dokunma
        _lastShieldText = key;
        ShieldCount.Text = blocked.ToString();
        ShieldCount.Visibility = siteOff ? Visibility.Collapsed : Visibility.Visible;
        if (!_prefs.BlockAds || siteOff) ShieldIcon.Fill = (System.Windows.Media.Brush)FindResource("Warn");
        else if (blocked > 0) ShieldIcon.Fill = (System.Windows.Media.Brush)FindResource("Accent");
        else ShieldIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
        var text = !_prefs.BlockAds
            ? Loc.T("Reklam engelleme kapalı. Açmak için tıklayın.")
            : siteOff ? Loc.T("Koruma bu sitede kapalı. Açmak için tıklayın.")
            : Loc.Fmt("Bu sayfa {0} istek yaptı, {1} tanesi engellendi. Gizlilik ve koruma ayarları için tıklayın.", total, blocked);
        ShieldBtn.ToolTip = text;
        System.Windows.Automation.AutomationProperties.SetHelpText(ShieldBtn, $"toplam={total};engellenen={blocked}");
    }
}
