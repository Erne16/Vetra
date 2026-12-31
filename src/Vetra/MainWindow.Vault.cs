using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Şifre yöneticisi: kaydetme ve doldurma

    // Her sayfanın ana çerçevesinde çalışır. Giriş formu görünce ve gönderilince ana programa haber verir;
    // sayfanın kaynağı (origin) sayfadan gelmez, ana program kendi bildiği adresten çıkarır. Şifre doldurma ise
    // yalnızca kullanıcı bilgi çubuğundaki düğmeye basınca, ana programdan sayfaya gönderilir.
    private const string VaultScript = """
        (function () {
          if (window !== window.top) return;
          var post = window.chrome.webview.postMessage.bind(window.chrome.webview);
          var T = '__T__';
          var announced = false, lastSig = '';

          function visible(el) {
            var r = el.getBoundingClientRect(), s = getComputedStyle(el);
            return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none';
          }
          function passwordFields() {
            return Array.prototype.filter.call(document.querySelectorAll('input[type=password]'),
              function (el) { return !el.disabled && visible(el); });
          }
          function usernameFor(pw) {
            var scope = pw.form || document;
            var skip = { password: 1, hidden: 1, checkbox: 1, radio: 1, button: 1, submit: 1, reset: 1, file: 1, image: 1, range: 1, color: 1 };
            var before = Array.prototype.filter.call(scope.querySelectorAll('input'), function (el) {
              return !el.disabled && !skip[(el.type || 'text').toLowerCase()] && visible(el) &&
                     (el.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING);
            });
            return before.length ? before[before.length - 1] : null;
          }
          function announce() {
            if (announced || !passwordFields().length) return;
            announced = true;
            post(T + '|vault-form');
          }
          // Şifre değiştirme formunda eski, yeni ve "yeniden yaz" alanları yan yana durur; kaydedilecek olan yenisidir.
          function hint(el) { return ((el.autocomplete || '') + ' ' + (el.name || '') + ' ' + (el.id || '') + ' ' + (el.placeholder || '') + ' ' + (el.getAttribute('aria-label') || '')).toLowerCase(); }
          function chosen(pws) {
            if (pws.length === 1) return pws[0];
            var fresh = pws.filter(function (p) { return /new-password/.test(p.autocomplete || ''); });
            if (fresh.length) return fresh[0];
            for (var i = 0; i < pws.length; i++) for (var j = i + 1; j < pws.length; j++) if (pws[i].value === pws[j].value) return pws[i];
            var rest = pws.filter(function (p) { return !/current|old|eski|mevcut|[sş]imdiki/.test(hint(p)); });
            return rest.length && rest.length < pws.length ? rest[0] : pws[1];
          }
          function oldOf(pws, pw) { return pws.length > 1 && pws[0] !== pw && pws[0].value !== pw.value ? pws[0].value : ''; }
          // Şifre sayfasında hesap adı çoğu zaman gizli bir alanda durur (tarayıcılar için oraya konur).
          function hiddenUser(pw) {
            var all = (pw.form || document).querySelectorAll('input[autocomplete~=username],input[autocomplete~=email],input[type=email],input[name=identifier]');
            for (var i = 0; i < all.length; i++) if (all[i].type !== 'password' && all[i].value) return all[i].value;
            return '';
          }
          // Önce hesap adını, sonraki sayfada şifreyi soran siteler (Google, Microsoft): ad, şifre adımı için hatırlanır.
          var lastUser = '';
          function rememberUser() {
            var el = Array.prototype.find.call(document.querySelectorAll('input'), function (x) { return x.value && !x.disabled && visible(x) && isStandaloneUserField(x); });
            if (!el || el.value === lastUser || el.value.length > 200) return;
            lastUser = el.value;
            post(T + '|vault-user|' + lastUser);
          }
          function trySave() {
            var pws = passwordFields().filter(function (p) { return p.value; });
            if (!pws.length) { rememberUser(); return; }
            var pw = chosen(pws), u = usernameFor(pw);
            var cred = { u: u && u.value ? u.value : hiddenUser(pw), p: pw.value, o: oldOf(pws, pw) };
            var sig = cred.u + '|' + cred.p;
            if (sig === lastSig) return;
            lastSig = sig;
            post(T + '|vault-save|' + JSON.stringify(cred));
          }
          var LOGIN_WORDS = /giri[sş]|oturum|sign.?in|log.?in|continue|devam|submit|gönder|next|ileri/i;

          document.addEventListener('submit', function (e) { if (e.isTrusted) trySave(); }, true);
          document.addEventListener('keydown', function (e) {
            if (e.isTrusted && e.key === 'Enter' && e.target && e.target.tagName === 'INPUT' && (e.target.type === 'password' || isLoginField(e.target))) trySave();
          }, true);
          document.addEventListener('click', function (e) {
            if (!e.isTrusted || !e.target || !e.target.closest) return;
            var b = e.target.closest('button, input[type=submit], input[type=button], [role=button]');
            if (!b) return;
            var type = (b.getAttribute('type') || '').toLowerCase();
            var label = (b.textContent || b.value || b.getAttribute('aria-label') || '');
            if (type === 'submit' || (type === '' && b.tagName === 'BUTTON') || LOGIN_WORDS.test(label)) trySave();
          }, true);

          // Giriş alanına odaklanınca tarayıcı, alanın hemen altında kayıtlı hesaplar listesini açar (Brave'deki gibi).
          // Sayfaya yalnızca alanın konumu bildirilir; kullanıcı adları ve şifreler sayfaya hiç verilmez.
          // Tuşlar yalnızca Vetra'nın listesi gerçekten açıkken tutulur (__vetraList'i ana program yazar); yoksa Enter ve oklar
          // sayfanın ya da başka bir şifre uygulamasının listesinindir.
          var shown = false;
          function isStandaloneUserField(el) {
            var t = (el.type || 'text').toLowerCase();
            if (t === 'email') return true;
            var ac = (el.getAttribute('autocomplete') || '').toLowerCase();
            if (ac === 'username' || ac === 'email') return true;
            if (t !== 'text' && t !== 'tel') return false;
            var meta = ((el.name || '') + ' ' + (el.id || '')).toLowerCase();
            if (/search|query|\bq\b/.test(meta)) return false;
            return /user|login|email|mail|account|identifier/.test(meta);
          }
          function isLoginField(el) {
            if (!el || el.tagName !== 'INPUT' || el.disabled || el.readOnly) return false;
            if ((el.type || 'text').toLowerCase() === 'password') return true;
            if (passwordFields().some(function (p) { return usernameFor(p) === el; })) return true;
            return !passwordFields().length && visible(el) && isStandaloneUserField(el);
          }
          function report(el) {
            if (window.__vetraFilling) return; // doldururken listeyi yeniden açma
            var r = el.getBoundingClientRect();
            shown = true; picking = false;
            // Yazılan ad listeyi süzmek için gönderilir; şifre alanının içeriği hiç gönderilmez.
            // Şifre alanındaysa aynı formda yazılan hesap adı gönderilir ki o hesabın şifresi en üstte önerilsin.
            var isPw = el.type === 'password', q = isPw ? '' : el.value.slice(0, 100), who = isPw ? usernameFor(el) : null;
            var u = isPw ? String(who && who.value || hiddenUser(el) || lastUser).slice(0, 100) : '';
            post(T + '|vault-focus|' + JSON.stringify({ x: r.left, y: r.top, w: r.width, h: r.height, q: q, u: u, t: isPw && !!el.value }));
          }
          var picking = false;
          function hide() { if (shown) { shown = picking = false; post(T + '|vault-blur'); } }
          // Liste açıkken ok tuşlarıyla gezilir, Enter seçer, Esc kapatır; odak hep sayfadaki alanda kalır.
          document.addEventListener('keydown', function (e) {
            if (!e.isTrusted || !shown || !window.__vetraList || e.ctrlKey || e.altKey || e.metaKey || !isLoginField(e.target)) return;
            var k = e.key;
            if (k === 'ArrowDown' || k === 'ArrowUp') { picking = true; post(T + '|vault-key|' + (k === 'ArrowDown' ? 'down' : 'up')); }
            else if (k === 'Enter' && picking) post(T + '|vault-key|enter');
            else if (k === 'Escape') { shown = picking = false; post(T + '|vault-key|esc'); }
            else return;
            e.preventDefault(); e.stopImmediatePropagation();
          }, true);
          document.addEventListener('focusin', function (e) { if (e.isTrusted && isLoginField(e.target)) report(e.target); }, true);
          document.addEventListener('mousedown', function (e) {
            if (e.isTrusted && e.target === document.activeElement && isLoginField(e.target)) report(e.target);
          }, true);
          document.addEventListener('focusout', function (e) { if (isLoginField(e.target)) hide(); }, true);
          document.addEventListener('input', function (e) { if (e.isTrusted && isLoginField(e.target)) report(e.target); }, true);
          addEventListener('scroll', hide, { passive: true, capture: true });
          addEventListener('resize', hide);

          var timer = 0;
          function schedule() { clearTimeout(timer); timer = setTimeout(announce, 350); }
          function start() {
            // Betik belge oluşturulurken çalışır; documentElement ancak sayfa ayrıştırılmaya başlayınca vardır.
            new MutationObserver(function () { if (!announced) schedule(); })
              .observe(document.documentElement, { childList: true, subtree: true });
            schedule();
          }
          if (document.documentElement) start();
          else document.addEventListener('DOMContentLoaded', start, { once: true });
          addEventListener('load', schedule);
        })();
        """;

    // Resim içinde resim: videonun üzerine gelince sağ üstte küçük bir düğme çıkar; Alt+P de aynı işi yapar.
    // Tarayıcı bu isteği yalnızca gerçek bir tıklama/tuş ile kabul eder, o yüzden düğme sayfanın içindedir.
    private const string PipScript = """
        (function () {
          if (!document.pictureInPictureEnabled) return;
          function best() {
            var list = Array.prototype.filter.call(document.querySelectorAll('video'), function (v) {
              var r = v.getBoundingClientRect(); return r.width > 160 && r.height > 90 && v.readyState > 0 && !v.disablePictureInPicture;
            });
            list.sort(function (a, b) { return ((b.paused ? 0 : 1) - (a.paused ? 0 : 1)) || (b.clientWidth * b.clientHeight - a.clientWidth * a.clientHeight); });
            return list[0] || null;
          }
          function toggle(v) {
            if (document.pictureInPictureElement) { document.exitPictureInPicture().catch(function () {}); return 'exit'; }
            if (!v) return 'none';
            v.requestPictureInPicture().catch(function () {});
            return 'requested';
          }
          window.__vetraPip = function () { return toggle(best()); };
          addEventListener('keydown', function (e) {
            if (e.isTrusted && e.altKey && !e.ctrlKey && !e.shiftKey && (e.key || '').toLowerCase() === 'p') {
              var v = best(); if (v || document.pictureInPictureElement) { e.preventDefault(); toggle(v); }
            }
          }, true);

          var host = null, button = null, target = null, hideTimer = 0, pending = false;
          function make() {
            host = document.createElement('div');
            host.style.cssText = 'position:fixed;z-index:2147483647;top:0;left:0;display:none';
            var root = host.attachShadow({ mode: 'closed' });
            button = document.createElement('button');
            button.title = 'Resim içinde resim (Alt+P)';
            button.style.cssText = 'all:initial;cursor:pointer;display:flex;align-items:center;gap:6px;padding:6px 10px;border-radius:999px;' +
              'background:rgba(20,22,27,.82);color:#fff;font:600 12px Segoe UI,system-ui,sans-serif;box-shadow:0 2px 10px rgba(0,0,0,.35)';
            button.innerHTML = '<svg width="16" height="16" viewBox="0 0 24 24" fill="#fff"><path d="M19 11h-8v6h8v-6zm4 8V4.98C23 3.88 22.1 3 21 3H3c-1.1 0-2 .88-2 1.98V19c0 1.1.9 2 2 2h18c1.1 0 2-.9 2-2zm-2 .02H3V4.97h18v14.05z"/></svg><span>Küçült</span>';
            button.addEventListener('click', function (e) { if (!e.isTrusted) return; e.stopPropagation(); toggle(target); host.style.display = 'none'; }, true);
            root.appendChild(button);
            (document.body || document.documentElement).appendChild(host);
          }
          function show(v) {
            if (!host) make();
            target = v;
            var r = v.getBoundingClientRect();
            host.style.left = Math.max(4, r.right - 96) + 'px';
            host.style.top = Math.max(4, r.top + 10) + 'px';
            host.style.display = 'block';
            clearTimeout(hideTimer);
            hideTimer = setTimeout(function () { host.style.display = 'none'; }, 2500);
          }
          addEventListener('mousemove', function (e) {
            if (pending || !e.isTrusted) return;
            pending = true;
            requestAnimationFrame(function () {
              pending = false;
              var els = document.elementsFromPoint(e.clientX, e.clientY);
              for (var i = 0; i < els.length && i < 12; i++) {
                if (els[i] === host) return;
                if (els[i].tagName === 'VIDEO') {
                  var r = els[i].getBoundingClientRect();
                  if (r.width > 160 && r.height > 90) { show(els[i]); return; }
                }
              }
            });
          }, { passive: true, capture: true });
        })();
        """;

    private const string FillScript = """
        (function (args) {
          var u = args[0], p = args[1], expected = args[2];
          // Sayfa, doldurma sırasında başka bir siteye geçtiyse (ya da bu üst çerçeve değilse) hiçbir şey yazılmaz:
          // adres denetimi betiğin içinde, doldurmayla aynı anda yapılır.
          if (window !== window.top || String(location.origin).toLowerCase() !== expected) return false;
          window.__vetraFilling = true;
          setTimeout(function () { window.__vetraFilling = false; }, 400);
          function visible(el) {
            var r = el.getBoundingClientRect(), s = getComputedStyle(el);
            return r.width > 0 && r.height > 0 && s.visibility !== 'hidden' && s.display !== 'none';
          }
          var skip = { password: 1, hidden: 1, checkbox: 1, radio: 1, button: 1, submit: 1, reset: 1, file: 1, image: 1, range: 1, color: 1 };
          var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
          function fill(el, v) {
            el.focus();
            setter.call(el, v);
            el.dispatchEvent(new Event('input', { bubbles: true }));
            el.dispatchEvent(new Event('change', { bubbles: true }));
          }
          var pws = Array.prototype.filter.call(document.querySelectorAll('input[type=password]'),
            function (el) { return !el.disabled && visible(el); });
          var active = document.activeElement;
          if (!pws.length) {
            var target = null;
            if (active && active.tagName === 'INPUT' && !active.disabled && visible(active) && !skip[(active.type || 'text').toLowerCase()]) {
              target = active;
            } else {
              target = Array.prototype.find.call(document.querySelectorAll('input'), function (el) {
                if (el.disabled || el.readOnly || !visible(el) || skip[(el.type || 'text').toLowerCase()]) return false;
                var t = (el.type || 'text').toLowerCase(), ac = (el.getAttribute('autocomplete') || '').toLowerCase();
                var meta = ((el.name || '') + ' ' + (el.id || '')).toLowerCase();
                return t === 'email' || ac === 'username' || ac === 'email' || (!/search|query|\bq\b/.test(meta) && /user|login|email|mail|account|identifier/.test(meta));
              });
            }
            if (target && u) { fill(target, u); return true; }
            return false;
          }
          function userFor(pw) {
            var scope = pw.form || document;
            var before = Array.prototype.filter.call(scope.querySelectorAll('input'), function (el) {
              return !el.disabled && !skip[(el.type || 'text').toLowerCase()] && visible(el) &&
                     (el.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING);
            });
            return before.length ? before[before.length - 1] : null;
          }
          var pw = null, user = null;
          if (active && active.tagName === 'INPUT' && !active.disabled && visible(active)) {
            if ((active.type || 'text').toLowerCase() === 'password') {
              pw = active;
              user = userFor(pw);
            } else if (!skip[(active.type || 'text').toLowerCase()]) {
              var scopePws = active.form ? pws.filter(function (x) { return x.form === active.form; }) : pws;
              var matched = scopePws.find(function (x) { return userFor(x) === active; }) || scopePws[0];
              if (matched) { pw = matched; user = active; }
            }
          }
          if (!pw) { pw = pws[0]; user = userFor(pw); }
          if (user && u) fill(user, u);
          fill(pw, p);
          return true;
        })(__ARGS__);
        """;

    private sealed record PendingCredential(string Origin, string Username, string Password, DateTime Created, string OldPassword = "", string Remembered = "")
    {
        public PasswordMatch.Decision Decide() => PasswordMatch.Decide(AppState.Vault.Entries, Origin, Username, Password, OldPassword, Remembered);
    }

    // İki adımlı girişte ilk sayfada yazılan hesap adı: aynı sekmede, aynı sitede ve birkaç dakika geçerlidir.
    private (BrowserTab Tab, string Origin, string User, DateTime At)? _typedUser;

    private void OnUsernameStep(string user)
    {
        if (_isPrivate || Current is not { } tab || user.Trim() is not { Length: > 0 and <= 200 } name) return;
        var origin = VaultEntry.OriginOf(CurrentCore?.Source);
        if (origin.Length > 0) _typedUser = (tab, origin, name, DateTime.UtcNow);
    }

    private string TypedUserFor(string origin)
        => _typedUser is { } t && t.Tab == Current && DateTime.UtcNow - t.At < TimeSpan.FromMinutes(5) && PasswordMatch.SameSite(t.Origin, origin) ? t.User : "";

    private PendingCredential? _pending;
    private bool _pendingNavigated;
    private System.Windows.Threading.DispatcherTimer? _pendingTimer;
    private readonly HashSet<string> _dismissedOrigins = new();
    private Action? _infoPrimary;
    private Action? _infoSecondary;

    private void Vault_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(VaultBtn)) return; // açıkken düğmeye basmak kapatır
        _ = ShowVaultAsync();
    }

    private Task ShowVaultAsync(bool closeOnUnlock = false)
    {
        // Anahtar düğmesinin altında küçük panel: kilit açma, bu siteye ait hesaplar, yönetici sekmesine geçiş.
        AppState.TouchVault();
        return VaultPopup.ShowAsync(this, VaultBtn, CurrentCore?.Source, FillAsync, OpenVaultTab, closeOnUnlock);
    }

    /// <summary>Tam şifre yöneticisi sekme olarak açılır (vetra://sifreler).</summary>
    private void OpenVaultTab()
    {
        AppState.TouchVault();
        OpenInternalTab("sifreler", "Şifreler", () =>
        {
            var page = new VaultPage();
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == "sifreler") is { } t) CloseTab(t); };
            page.OpenSite += url => _ = AddTabAsync(url);
            return page;
        });
    }

    // ---- Bilgi çubuğu

    private void ShowInfoBar(string text, string? primaryText, Action? primary, string? secondaryText = null, Action? secondary = null, string icon = "IconKey")
    {
        text = Loc.T(text); primaryText = primaryText is null ? null : Loc.T(primaryText); secondaryText = secondaryText is null ? null : Loc.T(secondaryText);
        InfoIcon.Data = (System.Windows.Media.Geometry)FindResource(icon);
        InfoText.Text = text;
        InfoText.ToolTip = text;
        InfoPrimary.Content = primaryText;
        InfoPrimary.Visibility = primaryText is null ? Visibility.Collapsed : Visibility.Visible;
        InfoSecondary.Content = secondaryText;
        InfoSecondary.Visibility = secondaryText is null ? Visibility.Collapsed : Visibility.Visible;
        _infoPrimary = primary;
        _infoSecondary = secondary;
        var wasHidden = InfoBar.Visibility != Visibility.Visible;
        InfoBar.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        if (wasHidden && InfoBar.Visibility == Visibility.Visible) Anim.FadeIn(InfoBar, -8, 200);
    }

    /// <summary>Tuzak dosya değişti: hangi programın yaptığı bilinmez, bu yüzden dürüstçe söylenir.</summary>
    public void ShowDecoyAlert(string path, string kind)
    {
        ShowInfoBar(Loc.Fmt("Tuzak dosya {0}: {1}. Bunu bir program yaptı; hangisi olduğunu Windows söylemiyor. Virüs taraması yapmanız önerilir.", Loc.T(kind), path),
            "Windows Güvenlik'i aç", () => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("windowsdefender://threat") { UseShellExecute = true }); } catch { } },
            "Kapat", HideInfoBar, "IconShield");
    }

    private void HideInfoBar()
    {
        // Yanıt bekleyen izin sorusu, sayfanın başlattığı bir indirme ya da araya giren bir bildirim yüzünden kaybolmaz.
        if (_permAsks.Count > 0) { _permAsks[0].Show(); return; }
        InfoBar.Visibility = Visibility.Collapsed;
        _infoPrimary = null;
        _infoSecondary = null;
    }

    /// <summary>İşlemi olmayan kısa bir bildirim; birkaç saniye sonra kendiliğinden kalkar.</summary>
    private void ShowToast(string text)
    {
        text = Loc.T(text);
        ShowInfoBar(text, null, null);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_infoPrimary is null && _infoSecondary is null) HideInfoBar();
        };
        timer.Start();
    }

    private void InfoPrimary_Click(object sender, RoutedEventArgs e)
    {
        if (PermissionJustShown) return;
        var action = _infoPrimary;
        HideInfoBar();
        FocusPage();
        action?.Invoke();
    }

    private void InfoSecondary_Click(object sender, RoutedEventArgs e)
    {
        var action = _infoSecondary;
        // Çubuk kalkmadan önce çağrılır: "başka hesap" menüsü düğmeye yaslanabilsin.
        if (action is not null && InfoSecondary.Content is string text && text.EndsWith('▾')) { action(); return; }
        HideInfoBar();
        FocusPage();
        action?.Invoke();
    }

    private void InfoClose_Click(object sender, RoutedEventArgs e)
    {
        // Kapatan kişi bu site için teklifi bir daha görmek istemiyor demektir (pencere kapanana kadar).
        var origin = VaultEntry.OriginOf(CurrentCore?.Source);
        if (origin.Length > 0) _dismissedOrigins.Add(origin);
        _pending = null;
        if (_permAsks.Count > 0) _permAsks[0].Dismiss();
        else HideInfoBar();
        FocusPage();
    }

    /// <summary>Bilgi çubuğundaki düğmeye basınca klavye düğmede kalıyordu: sayfaya yeniden tıklamadan yazılamıyordu.</summary>
    private void FocusPage()
    {
        if (Current is { Page: null } tab) tab.View.Focus();
    }

    // ---- Giriş formu görününce: doldurmayı öner

    /// <summary>Giriş formu görüldü. Doldurma artık alanın altında açılan listeyle yapılır (üstte çubuk çıkmaz).</summary>
    private void OnLoginFormDetected() { }

    // ---- Alanın altında açılan hesap listesi

    private System.Windows.Controls.Primitives.Popup? _fillPopup;

    private void ShowFillPopup(string json, bool afterUnlock = false)
    {
        _fillHide?.Stop(); // e-posta alanından şifre alanına geçildi: önceki alanın gecikmeli kapatması yeni listeyi kapatmasın
        if (!_prefs.OfferAutofill || Current is not { } tab || tab.View.CoreWebView2 is not { } core) return;
        var vault = AppState.Vault;
        if (!vault.Exists) return;
        var origin = VaultEntry.OriginOf(core.Source);
        if (origin.Length == 0 || json.Length > 1500) return;

        double x, y, w, h;
        var typed = "";
        var account = ""; // şifre alanındayken: yukarıda ya da önceki adımda yazılan hesap
        var typingPassword = false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var r = doc.RootElement;
            x = r.GetProperty("x").GetDouble(); y = r.GetProperty("y").GetDouble();
            w = r.GetProperty("w").GetDouble(); h = r.GetProperty("h").GetDouble();
            if (r.TryGetProperty("q", out var q)) typed = (q.GetString() ?? "").Trim();
            if (r.TryGetProperty("u", out var u)) account = (u.GetString() ?? "").Trim();
            typingPassword = r.TryGetProperty("t", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.True;
        }
        catch { return; }

        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(w) || !double.IsFinite(h) ||
            w <= 0 || h <= 0 || w > 10000 || h > 10000) return;

        var zoom = tab.View.ZoomFactor;
        var viewW = Math.Max(1, tab.View.ActualWidth);
        var viewH = Math.Max(1, tab.View.ActualHeight);
        if (x * zoom + w * zoom < 0 || x * zoom > viewW || y * zoom + h * zoom < 0 || y * zoom > viewH)
        {
            HideFillPopup();
            return;
        }

        IReadOnlyList<VaultEntry> matches = Array.Empty<VaultEntry>();
        if (vault.IsUnlocked)
        {
            matches = vault.FindForOrigin(origin);
            // Yazdıkça süzülür. Alan tam bir hesap adıysa (seçilmiş ya da doldurulmuş) bütün hesaplar gösterilir ki başkasına geçilebilsin.
            if (typed.Length > 0 && !matches.Any(e => string.Equals(e.Username, typed, StringComparison.OrdinalIgnoreCase)))
                matches = matches.Where(e => e.Username.StartsWith(typed, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (account.Length == 0 && typed.Length == 0) account = TypedUserFor(origin);
            if (account.Length == 0) account = typed;
            matches = PasswordMatch.Order(matches, account);
            if (matches.Count == 0 || typingPassword) { HideFillPopup(); return; } // bu site için kayıt yoksa ya da şifre elle yazılıyorsa liste açılmaz
        }
        else if (typed.Length > 0 || typingPassword || afterUnlock) { HideFillPopup(); return; }

        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        System.Windows.Shapes.Path Glyph(string icon, string brush, double size) => new()
        {
            Data = (System.Windows.Media.Geometry)FindResource(icon), Fill = Res(brush), Width = size, Height = size,
            Stretch = System.Windows.Media.Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
        };
        var list = new StackPanel();
        _fillRows.Clear();
        _fillIndex = -1;

        void Row(FrameworkElement leading, string title, string sub, bool hasTotp, Action action)
        {
            var row = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 7, 12, 7), Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.Hand };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            leading.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(leading);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = title, Foreground = Res("Fg"), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
            if (sub.Length > 0) texts.Children.Add(new TextBlock { Text = sub, Foreground = Res("FgMuted"), FontSize = 12, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);
            if (hasTotp)
            {
                var badge = new Border
                {
                    Background = Res("BgField"), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = Loc.T("Giriş kodlu"), Foreground = Res("FgMuted"), FontSize = 11 },
                };
                Grid.SetColumn(badge, 2);
                grid.Children.Add(badge);
            }
            row.Child = grid;
            var index = _fillRows.Count;
            void Run() { HideFillPopup(); action(); }
            _fillRows.Add((row, Run));
            row.MouseEnter += (_, _) => SelectFillRow(index);
            row.MouseLeftButtonDown += (_, ev) => { ev.Handled = true; Run(); };
            System.Windows.Automation.AutomationProperties.SetName(row, title);
            list.Children.Add(row);
        }

        if (origin.StartsWith("http://", StringComparison.Ordinal))
            list.Children.Add(new TextBlock { Text = Loc.T("Dikkat: bağlantı güvenli değil"), Foreground = Res("Danger"), FontSize = 12, Margin = new Thickness(10, 6, 10, 6), TextWrapping = TextWrapping.Wrap });

        if (!vault.IsUnlocked)
        {
            Row(Glyph("IconLock", "Accent", 16), Loc.T("Kayıtlı şifreleri kullan"), Loc.T("Önce kilidi açın"), false, async () =>
            {
                if (QuickUnlock.IsEnrolled)
                {
                    var ok = await QuickUnlock.UnlockAsync(AppState.Vault);
                    Activate();
                    if (ok && AppState.Vault.IsUnlocked)
                    {
                        AppState.TouchVault();
                        ShowFillPopup(json, afterUnlock: true);
                        return;
                    }
                    if (QuickUnlock.LastError == Loc.T("iptal edildi") || !AppState.Vault.HasPassword) return;
                }
                await ShowVaultAsync(closeOnUnlock: true);
                Activate();
                if (AppState.Vault.IsUnlocked) ShowFillPopup(json, afterUnlock: true);
            });
        }
        else
        {
            var lastUsed = matches.Where(e => e.LastUsed is not null).MaxBy(e => e.LastUsed);
            foreach (var entry in matches.Take(6))
                Row(AppState.VaultIcons.ImageFor(entry.Origin) is { } siteIcon ? SiteAvatar.Create(entry.Origin, entry.Title, 24, siteIcon) : Glyph("IconKey", "FgMuted", 16), entry.Username.Length > 0 ? entry.Username : Loc.T("(kullanıcı adı yok)"),
                    PasswordMatch.Fits(entry, account) == 2 ? Loc.T("Yazdığınız hesap") : matches.Count > 1 && entry == lastUsed ? Loc.T("Son kullanılan") : "••••••••", !string.IsNullOrWhiteSpace(entry.TotpSecret), () => FillAsync(entry));
            AppState.TouchVault();
        }
        list.Children.Add(new Border { Height = 1, Background = Res("Border"), Margin = new Thickness(-4, 4, -4, 4) });
        Row(Glyph("IconSettings", "FgMuted", 16), Loc.T("Şifreleri yönet"), "", false, OpenVaultTab);

        if (_fillPopup is null)
        {
            _fillPopup = new System.Windows.Controls.Primitives.Popup
            {
                AllowsTransparency = true, StaysOpen = true, Focusable = false,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
            };
            _fillPopup.Closed += (_, _) => { if (_fillPopup is not { IsOpen: true }) TellPageListOpen(_fillPage, false); };
        }
        if (_fillPage != core) { TellPageListOpen(_fillPage, false); _fillPage = core; }
        TellPageListOpen(core, true);
        var wasOpen = _fillPopup.IsOpen;
        var minWidth = Math.Clamp(w * zoom, 260, 420);
        _fillPopup.PlacementTarget = tab.View;
        _fillPopup.HorizontalOffset = Math.Clamp(x * zoom, 0, Math.Max(0, viewW - minWidth)) - 8;
        _fillPopup.VerticalOffset = Math.Clamp((y + h) * zoom + 2, 0, Math.Max(0, viewH - 60)) - 4;
        _fillPopup.Child = new Border
        {
            Background = Res("BgRaised"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Margin = new Thickness(8, 4, 8, 12),
            MinWidth = minWidth, MaxWidth = 420, Child = list,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Opacity = 0.28, Direction = 270, Color = System.Windows.Media.Colors.Black },
        };
        _fillPopup.IsOpen = true;
        if (!wasOpen) Anim.FadeIn(_fillPopup.Child, -4, 120); // yazdıkça süzülürken titremesin
    }

    private VetraWebCore? _fillPage; // listenin üstünde durduğu sayfa

    /// <summary>Sayfadaki betik ok, Enter ve Esc tuşlarını yalnızca liste açıkken Vetra'ya verir.</summary>
    private static async void TellPageListOpen(VetraWebCore? page, bool open)
    {
        if (page is null) return;
        try { await page.ExecuteScriptAsync("window.__vetraList=" + (open ? "true" : "false")); } catch { /* sayfa kapandı */ }
    }

    // ---- Vetra'nın şifrelerini bütünüyle kapatma

    /// <summary>Bütün pencerelerde açar ya da kapatır. Kayıtlı şifrelere dokunmaz; kapanınca kilitlenir.</summary>
    internal static void SetUsePasswords(bool use)
    {
        AppState.Settings.UsePasswords = use;
        try { AppState.Settings.Save(); } catch { }
        if (!use) AppState.Vault.Lock();
        foreach (var window in Application.Current.Windows.OfType<MainWindow>().ToList()) window.ApplyUsePasswords();
    }

    private void ApplyUsePasswords()
    {
        ApplyToolbarPrefs();
        if (!_prefs.UsePasswords)
        {
            HideFillPopup();
            _pendingTimer?.Stop();
            if (_pending is not null) { _pending = null; HideInfoBar(); }
            _typedUser = null;
        }
        foreach (var tab in _tabs.ToList())
        {
            if (tab.Page is SettingsPage settings) settings.Reload();
            if (tab.View.CoreWebView2 is { } core) _ = ApplyVaultScriptAsync(tab, core);
        }
    }

    private async Task ApplyVaultScriptAsync(BrowserTab tab, VetraWebCore core)
    {
        await tab.ProtectionGate.WaitAsync();
        try
        {
            if (_prefs.UsePasswords == (tab.VaultScriptId is not null)) return;
            if (tab.VaultScriptId is { } old) { tab.VaultScriptId = null; core.RemoveScriptToExecuteOnDocumentCreated(old); return; }
            tab.VaultScriptId = await core.AddScriptToExecuteOnDocumentCreatedAsync(VaultScript.Replace("__T__", tab.Token));
            if (tab.ProtectionScriptId is { } protection) core.RemoveScriptToExecuteOnDocumentCreated(protection);
            tab.ProtectionScriptId = tab.ProtectionScript = null; // koruma betiği hep en sonda durur: yeniden eklenir
        }
        catch { }
        finally { tab.ProtectionGate.Release(); }
        await ApplyPageProtectionAsync(tab, core);
    }

    private readonly List<(Border Row, Action Run)> _fillRows = new();
    private int _fillIndex = -1;

    private void SelectFillRow(int index)
    {
        _fillIndex = index;
        for (var i = 0; i < _fillRows.Count; i++)
            _fillRows[i].Row.Background = i == index ? (System.Windows.Media.Brush)FindResource("BgHover") : System.Windows.Media.Brushes.Transparent;
    }

    /// <summary>Sayfadaki alandayken basılan ok, Enter ve Esc tuşları listeyi yönetir.</summary>
    private void OnFillPopupKey(string key)
    {
        if (_fillPopup is not { IsOpen: true } || _fillRows.Count == 0) return;
        if (key == "down") SelectFillRow((_fillIndex + 1) % _fillRows.Count);
        else if (key == "up") SelectFillRow(_fillIndex <= 0 ? _fillRows.Count - 1 : _fillIndex - 1);
        else if (key == "enter" && _fillIndex >= 0) _fillRows[_fillIndex].Run();
        else if (key == "esc") HideFillPopup();
    }

    private void HideFillPopup()
    {
        if (_fillPopup is not null) _fillPopup.IsOpen = false;
    }

    private System.Windows.Threading.DispatcherTimer? _fillHide;

    /// <summary>Alan odağı kaybedince kısa bir süre sonra kapanır (listeye tıklanıyorsa açık kalır).</summary>
    private void HideFillPopupSoon()
    {
        _fillHide?.Stop();
        var timer = _fillHide = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_fillPopup is { IsOpen: true } p && !(p.Child?.IsMouseOver ?? false)) p.IsOpen = false;
        };
        timer.Start();
    }

    private void OfferFillIfUnlocked(string origin)
    {
        var vault = AppState.Vault;
        if (!vault.IsUnlocked || VaultEntry.OriginOf(CurrentCore?.Source) != origin) return;
        var matches = PasswordMatch.Order(vault.FindForOrigin(origin), TypedUserFor(origin));
        if (matches.Count == 0) return;
        AppState.TouchVault();

        var first = matches[0];
        var label = first.Username.Length > 0 ? first.Username : "kayıtlı hesap";
        var insecure = origin.StartsWith("http://", StringComparison.Ordinal) ? " (dikkat: bağlantı şifreli değil)" : "";
        if (matches.Count == 1)
        {
            ShowInfoBar(Loc.Fmt("Bu site için kayıtlı hesabınız var: {0}{1}", label, insecure), "Doldur", () => FillAsync(first));
            return;
        }

        ShowInfoBar(Loc.Fmt("Bu site için {0} kayıtlı hesabınız var: {1} ve diğerleri{2}", matches.Count, label, insecure), "Doldur", () => FillAsync(first), "Başka hesap ▾", () =>
        {
            var menu = new ContextMenu { PlacementTarget = InfoSecondary, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var match in matches)
            {
                var item = new MenuItem { Header = match.Username.Length > 0 ? match.Username : "(kullanıcı adı yok)" };
                var chosen = match;
                item.Click += (_, _) => { HideInfoBar(); FillAsync(chosen); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        });
    }

    private async void FillAsync(VaultEntry entry)
    {
        var core = CurrentCore;
        // Sayfa bu arada değiştiyse (başka bir siteye geçildiyse) şifre o sayfaya asla gönderilmez.
        var origin = VaultEntry.OriginOf(core?.Source);
        if (core is null || !PasswordMatch.CanFill(entry.Origin, origin)) return;

        var args = System.Text.Json.JsonSerializer.Serialize(new[] { entry.Username, entry.Password, origin });
        string result;
        try { result = await core.ExecuteScriptAsync(FillScript.Replace("__ARGS__", args)); }
        catch { result = "false"; }
        if (result != "true") { ShowToast("Bu sayfada doldurulacak bir giriş alanı bulunamadı."); return; }
        if (!_isPrivate && AppState.Vault.IsUnlocked) AppState.Vault.MarkUsed(entry.Id);
    }

    // ---- Giriş yapılınca: kaydetmeyi öner

    private static (string User, string Password, string Old)? ParseCredentials(string json)
    {
        if (json.Length is 0 or > 4096) return null;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var root = document.RootElement;
            var user = root.GetProperty("u").GetString() ?? "";
            var password = root.GetProperty("p").GetString() ?? "";
            var old = root.TryGetProperty("o", out var o) ? o.GetString() ?? "" : "";
            if (password.Length is 0 or > 512 || user.Length > 512 || old.Length > 512) return null;
            return (user, password, old);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Kayıtlı bir hesapla elle giriş yapıldı: listede "son kullanılan" o olsun.</summary>
    private void MarkLogin(string user, string password)
    {
        if (!AppState.Vault.IsUnlocked) return;
        var origin = VaultEntry.OriginOf(CurrentCore?.Source);
        if (user.Length == 0) user = TypedUserFor(origin);
        if (AppState.Vault.FindForOrigin(origin).FirstOrDefault(e => e.Password == password && string.Equals(e.Username, user, StringComparison.OrdinalIgnoreCase)) is { } used) AppState.Vault.MarkUsed(used.Id);
    }

    private void OnCredentialsSubmitted(string json)
    {
        // Gizli pencerede ve kullanıcı kapattıysa şifre kaydetme teklif edilmez.
        if (_isPrivate || !_prefs.OfferToSavePasswords || CurrentCore is null) return;
        if (ParseCredentials(json) is not { } credentials) return;
        MarkLogin(credentials.User, credentials.Password);

        var origin = VaultEntry.OriginOf(CurrentCore.Source); // sayfanın verdiği değil, tarayıcının bildiği adres
        if (origin.Length == 0 || _dismissedOrigins.Contains(origin) || _prefs.NeverSavePasswordOrigins.Contains(origin)) return;

        var pending = new PendingCredential(origin, credentials.User, credentials.Password, DateTime.UtcNow, credentials.Old, TypedUserFor(origin));
        _typedUser = null; // ad yalnızca hemen ardından gelen şifre içindir, sonraki formda başka hesap olabilir
        var vault = AppState.Vault;
        if (vault.IsUnlocked)
        {
            if (pending.Decide().Action == PasswordMatch.Action.None) return; // zaten kayıtlı ve aynı
            AppState.TouchVault();
        }

        _pending = pending;
        _pendingNavigated = false;

        // Giriş çoğu zaman yeni bir sayfaya götürür: o zaman çubuk yeni sayfa yüklenince çıkar. Sayfa değişmezse kısa bir süre sonra.
        _pendingTimer?.Stop();
        _pendingTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _pendingTimer.Tick += (_, _) =>
        {
            _pendingTimer?.Stop();
            if (_pending is not null && !_pendingNavigated) ShowPendingBar();
        };
        _pendingTimer.Start();
    }

    private void ShowPendingBar()
    {
        var pending = _pending;
        if (pending is null) return;
        if (DateTime.UtcNow - pending.Created > TimeSpan.FromSeconds(30)) { _pending = null; return; } // bayatladı

        var host = Uri.TryCreate(pending.Origin, UriKind.Absolute, out var uri) ? uri.Host : pending.Origin;
        var who = pending.Username.Length > 0 ? pending.Username : pending.Remembered.Length > 0 ? pending.Remembered : Loc.T("kullanıcı adı yok");
        var vault = AppState.Vault;

        if (!vault.Exists)
        {
            ShowInfoBar(Loc.Fmt("{0} şifresini Vetra hatırlasın mı?", host), "Başla",
                async () => { await ShowVaultAsync(); SavePending(); }, "Şimdi değil", () => _pending = null);
            return;
        }
        if (!vault.IsUnlocked)
        {
            ShowInfoBar(Loc.Fmt(Loc.T("{0} için şifre ({1}) kaydedilsin mi? Önce kilidi açmanız gerekir."), host, who), "Kilidi aç ve kaydet",
                async () => { await UnlockForPendingAsync(); }, "Bu site için hiçbir zaman", NeverSaveForPending);
            return;
        }

        var decision = pending.Decide();
        if (decision.Action == PasswordMatch.Action.None) { _pending = null; return; }
        if (decision.Action == PasswordMatch.Action.Choose)
        {
            // Sayfa hesap adını söylemedi ve bu sitede birden çok hesap var: yanlış kaydın üzerine yazmamak için sorulur.
            ShowInfoBar(Loc.Fmt("{0} için yeni şifre hangi hesaba kaydedilsin?", host), null, null, "Hesap seç ▾", () => ShowAccountChoice(decision.Candidates));
            return;
        }
        var existing = decision.Entry;
        if (existing is not null) who = existing.Username.Length > 0 ? existing.Username : Loc.T("kullanıcı adı yok");
        var insecure = pending.Origin.StartsWith("http://", StringComparison.Ordinal) ? " (dikkat: bağlantı şifreli değil)" : "";
        ShowInfoBar((existing is null ? Loc.Fmt("{0} için şifre ({1}) kaydedilsin mi?", host, who) : Loc.Fmt("{0} için kayıtlı şifre ({1}) güncellensin mi?", host, who)) + insecure,
            existing is null ? "Kaydet" : "Güncelle", SavePending, "Bu site için hiçbir zaman", NeverSaveForPending);
    }

    private void SavePending()
    {
        var pending = _pending;
        var vault = AppState.Vault;
        if (pending is null || !vault.IsUnlocked) return;
        var decision = pending.Decide();
        if (decision.Action == PasswordMatch.Action.Choose) { ShowPendingBar(); return; }
        _pending = null;
        AppState.TouchVault();
        if (decision.Action == PasswordMatch.Action.Add) vault.AddOrUpdate(pending.Origin, decision.Username, pending.Password);
        else if (decision.Entry is { } entry) vault.ChangePassword(entry.Id, pending.Password);
        ShowToast(decision.Action == PasswordMatch.Action.Update ? "Kayıtlı şifre güncellendi." : "Şifre kaydedildi.");
    }

    /// <summary>Kasa açılınca, hangi hesabın değişeceği formdan kesin değilse kaydetmeden önce yeniden sorulur.</summary>
    private async Task UnlockForPendingAsync()
    {
        if (_pending is not { } pending) return;
        await ShowVaultAsync(closeOnUnlock: true);
        if (!AppState.Vault.IsUnlocked || _pending != pending) return;
        var decision = pending.Decide();
        if (pending.Username.Length == 0 && pending.Remembered.Length == 0 && pending.OldPassword.Length == 0 && decision.Entry is not null)
        {
            _pending = pending with { Created = DateTime.UtcNow };
            ShowPendingBar();
        }
        else SavePending();
    }

    private void ShowAccountChoice(IReadOnlyList<VaultEntry> accounts)
    {
        var menu = new ContextMenu { PlacementTarget = InfoSecondary, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Item(string text, Action save)
        {
            var item = new MenuItem { Header = new TextBlock { Text = text } }; // düz metin: adın içindeki "_" kısayol harfi sayılmasın
            item.Click += (_, _) =>
            {
                HideInfoBar();
                if (_pending is not { } pending || !AppState.Vault.IsUnlocked) return;
                _pending = null;
                save();
                AppState.TouchVault();
                ShowToast("Kayıtlı şifre güncellendi.");
            };
            menu.Items.Add(item);
        }
        var password = _pending?.Password ?? "";
        foreach (var account in accounts)
            Item(account.Username.Length > 0 ? account.Username : Loc.T("(kullanıcı adı yok)"), () => AppState.Vault.ChangePassword(account.Id, password));
        menu.IsOpen = true;
    }

    private void NeverSaveForPending()
    {
        if (_pending is null) return;
        if (!_prefs.NeverSavePasswordOrigins.Contains(_pending.Origin))
        {
            _prefs.NeverSavePasswordOrigins.Add(_pending.Origin);
            _prefs.Save();
        }
        _pending = null;
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => ShowSettings();
}
