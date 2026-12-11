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
          function trySave() {
            var pws = passwordFields().filter(function (p) { return p.value; });
            if (!pws.length) return;
            var pw = pws[0], u = usernameFor(pw);
            var cred = { u: u ? u.value : '', p: pw.value };
            var sig = cred.u + '|' + cred.p;
            if (sig === lastSig) return;
            lastSig = sig;
            post(T + '|vault-save|' + JSON.stringify(cred));
          }
          var LOGIN_WORDS = /giri[sş]|oturum|sign.?in|log.?in|continue|devam|submit|gönder|next|ileri/i;

          document.addEventListener('submit', function (e) { if (e.isTrusted) trySave(); }, true);
          document.addEventListener('keydown', function (e) {
            if (e.isTrusted && e.key === 'Enter' && e.target && e.target.type === 'password') trySave();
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
          var shown = false;
          function isLoginField(el) {
            if (!el || el.tagName !== 'INPUT' || el.disabled || el.readOnly) return false;
            if ((el.type || 'text').toLowerCase() === 'password') return true;
            return passwordFields().some(function (p) { return usernameFor(p) === el; });
          }
          function report(el) {
            if (window.__vetraFilling) return; // doldururken listeyi yeniden açma
            var r = el.getBoundingClientRect();
            shown = true;
            post(T + '|vault-focus|' + JSON.stringify({ x: r.left, y: r.top, w: r.width, h: r.height }));
          }
          function hide() { if (shown) { shown = false; post(T + '|vault-blur'); } }
          document.addEventListener('focusin', function (e) { if (e.isTrusted && isLoginField(e.target)) report(e.target); }, true);
          document.addEventListener('mousedown', function (e) {
            if (e.isTrusted && e.target === document.activeElement && isLoginField(e.target)) report(e.target);
          }, true);
          document.addEventListener('focusout', function (e) { if (isLoginField(e.target)) hide(); }, true);
          document.addEventListener('input', function (e) { if (e.isTrusted && isLoginField(e.target)) hide(); }, true);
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
          var pws = Array.prototype.filter.call(document.querySelectorAll('input[type=password]'),
            function (el) { return !el.disabled && visible(el); });
          if (!pws.length) return false;
          var skip = { password: 1, hidden: 1, checkbox: 1, radio: 1, button: 1, submit: 1, reset: 1, file: 1, image: 1, range: 1, color: 1 };
          function userFor(pw) {
            var scope = pw.form || document;
            var before = Array.prototype.filter.call(scope.querySelectorAll('input'), function (el) {
              return !el.disabled && !skip[(el.type || 'text').toLowerCase()] && visible(el) &&
                     (el.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING);
            });
            return before.length ? before[before.length - 1] : null;
          }
          var pw = null, user = null, active = document.activeElement;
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
          var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
          function fill(el, v) {
            el.focus();
            setter.call(el, v);
            el.dispatchEvent(new Event('input', { bubbles: true }));
            el.dispatchEvent(new Event('change', { bubbles: true }));
          }
          if (user && u) fill(user, u);
          fill(pw, p);
          return true;
        })(__ARGS__);
        """;

    private sealed record PendingCredential(string Origin, string Username, string Password, DateTime Created);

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

    private Task ShowVaultAsync()
    {
        // Anahtar düğmesinin altında küçük panel: kilit açma, bu siteye ait hesaplar, yönetici sekmesine geçiş.
        AppState.TouchVault();
        return VaultPopup.ShowAsync(this, VaultBtn, CurrentCore?.Source, FillAsync, OpenVaultTab);
    }

    /// <summary>Tam şifre yöneticisi sekme olarak açılır (vetra://sifreler).</summary>
    private void OpenVaultTab()
    {
        AppState.TouchVault();
        OpenInternalTab("sifreler", "Şifreler", () =>
        {
            var page = new VaultPage();
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == "sifreler") is { } t) CloseTab(t); };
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

    private void HideInfoBar()
    {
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
        var action = _infoPrimary;
        HideInfoBar();
        action?.Invoke();
    }

    private void InfoSecondary_Click(object sender, RoutedEventArgs e)
    {
        var action = _infoSecondary;
        // Çubuk kalkmadan önce çağrılır: "başka hesap" menüsü düğmeye yaslanabilsin.
        if (action is not null && InfoSecondary.Content is string text && text.EndsWith('▾')) { action(); return; }
        HideInfoBar();
        action?.Invoke();
    }

    private void InfoClose_Click(object sender, RoutedEventArgs e)
    {
        // Kapatan kişi bu site için teklifi bir daha görmek istemiyor demektir (pencere kapanana kadar).
        var origin = VaultEntry.OriginOf(CurrentCore?.Source);
        if (origin.Length > 0) _dismissedOrigins.Add(origin);
        _pending = null;
        HideInfoBar();
    }

    // ---- Giriş formu görününce: doldurmayı öner

    /// <summary>Giriş formu görüldü. Doldurma artık alanın altında açılan listeyle yapılır (üstte çubuk çıkmaz).</summary>
    private void OnLoginFormDetected() { }

    // ---- Alanın altında açılan hesap listesi

    private System.Windows.Controls.Primitives.Popup? _fillPopup;

    private void ShowFillPopup(string json, bool afterUnlock = false)
    {
        if (!_prefs.OfferAutofill || Current is not { } tab || tab.View.CoreWebView2 is not { } core) return;
        var vault = AppState.Vault;
        if (!vault.Exists) return;
        var origin = VaultEntry.OriginOf(core.Source);
        if (origin.Length == 0 || json.Length > 500) return;

        double x, y, w, h;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var r = doc.RootElement;
            x = r.GetProperty("x").GetDouble(); y = r.GetProperty("y").GetDouble();
            w = r.GetProperty("w").GetDouble(); h = r.GetProperty("h").GetDouble();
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
            if (matches.Count == 0) { HideFillPopup(); return; } // bu site için kayıt yoksa liste açılmaz
        }

        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        var list = new StackPanel { Margin = new Thickness(6) };
        if (origin.StartsWith("http://", StringComparison.Ordinal))
        {
            list.Children.Add(new TextBlock
            {
                Text = Loc.T("Dikkat: bağlantı şifreli değil (HTTP)"),
                Foreground = Res("Danger"),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(10, 6, 10, 4),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        Border Row(string icon, string title, string sub, Action action)
        {
            var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 12, 8), Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.Hand };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.Children.Add(new System.Windows.Shapes.Path { Data = (System.Windows.Media.Geometry)FindResource(icon), Fill = Res("FgMuted"), Width = 16, Height = 16, Stretch = System.Windows.Media.Stretch.Uniform, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = title, Foreground = Res("Fg"), FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
            if (sub.Length > 0) texts.Children.Add(new TextBlock { Text = sub, Foreground = Res("FgDim"), FontSize = 12 });
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);
            row.Child = grid;
            row.MouseEnter += (_, _) => row.Background = Res("BgHover");
            row.MouseLeave += (_, _) => row.Background = System.Windows.Media.Brushes.Transparent;
            row.MouseLeftButtonUp += (_, _) => { HideFillPopup(); action(); };
            System.Windows.Automation.AutomationProperties.SetName(row, title);
            return row;
        }

        if (!vault.IsUnlocked)
        {
            if (afterUnlock) return;
            list.Children.Add(Row("IconLock", "Kayıtlı şifreleri kullan", "Şifre kasasının kilidini açın", async () =>
            {
                await ShowVaultAsync();
                if (AppState.Vault.IsUnlocked) ShowFillPopup(json, afterUnlock: true);
            }));
        }
        else
        {
            foreach (var entry in matches.Take(6))
            {
                var e = entry;
                list.Children.Add(Row("IconKey", e.Username.Length > 0 ? e.Username : "(kullanıcı adı yok)", "••••••••", () => FillAsync(e)));
            }
            AppState.TouchVault();
        }
        list.Children.Add(new Border { Height = 1, Background = Res("Border"), Margin = new Thickness(4, 4, 4, 4) });
        list.Children.Add(Row("IconSettings", "Şifreleri yönet", "", OpenVaultTab));

        _fillPopup ??= new System.Windows.Controls.Primitives.Popup
        {
            AllowsTransparency = true, StaysOpen = true, Focusable = false,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
        };
        _fillPopup.IsOpen = false;
        var minWidth = Math.Clamp(w * zoom, 260, 420);
        _fillPopup.PlacementTarget = tab.View;
        _fillPopup.HorizontalOffset = Math.Clamp(x * zoom, 0, Math.Max(0, viewW - 260));
        _fillPopup.VerticalOffset = Math.Clamp((y + h) * zoom + 4, 0, Math.Max(0, viewH - 60));
        _fillPopup.Child = new Border
        {
            Background = Res("BgRaised"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            MinWidth = minWidth, MaxWidth = 420, Child = list,
        };
        _fillPopup.IsOpen = true;
        Anim.FadeIn(_fillPopup.Child, -4, 120);
    }

    private void HideFillPopup()
    {
        if (_fillPopup is not null) _fillPopup.IsOpen = false;
    }

    /// <summary>Alan odağı kaybedince kısa bir süre sonra kapanır (listeye tıklanıyorsa açık kalır).</summary>
    private void HideFillPopupSoon()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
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
        var matches = vault.FindForOrigin(origin);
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
        if (core is null || VaultEntry.OriginOf(core.Source) != entry.Origin) return;

        var args = System.Text.Json.JsonSerializer.Serialize(new[] { entry.Username, entry.Password, entry.Origin });
        string result;
        try { result = await core.ExecuteScriptAsync(FillScript.Replace("__ARGS__", args)); }
        catch { result = "false"; }
        if (result != "true") ShowToast("Bu sayfada doldurulacak bir giriş alanı bulunamadı.");
    }

    // ---- Giriş yapılınca: kaydetmeyi öner

    private static (string User, string Password)? ParseCredentials(string json)
    {
        if (json.Length is 0 or > 4096) return null;
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            var root = document.RootElement;
            var user = root.GetProperty("u").GetString() ?? "";
            var password = root.GetProperty("p").GetString() ?? "";
            if (password.Length is 0 or > 512 || user.Length > 512) return null;
            return (user, password);
        }
        catch
        {
            return null;
        }
    }

    private void OnCredentialsSubmitted(string json)
    {
        // Gizli pencerede ve kullanıcı kapattıysa şifre kaydetme teklif edilmez.
        if (_isPrivate || !_prefs.OfferToSavePasswords || CurrentCore is null) return;
        if (ParseCredentials(json) is not { } credentials) return;

        var origin = VaultEntry.OriginOf(CurrentCore.Source); // sayfanın verdiği değil, tarayıcının bildiği adres
        if (origin.Length == 0 || _dismissedOrigins.Contains(origin) || _prefs.NeverSavePasswordOrigins.Contains(origin)) return;

        var vault = AppState.Vault;
        if (vault.IsUnlocked)
        {
            var existing = vault.FindForOrigin(origin).FirstOrDefault(x => x.Username == credentials.User);
            if (existing is not null && existing.Password == credentials.Password) return; // zaten kayıtlı ve aynı
            AppState.TouchVault();
        }

        _pending = new PendingCredential(origin, credentials.User, credentials.Password, DateTime.UtcNow);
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
        var who = pending.Username.Length > 0 ? pending.Username : "kullanıcı adı yok";
        var vault = AppState.Vault;

        if (!vault.Exists)
        {
            ShowInfoBar(Loc.Fmt("{0} şifresini kaydetmek için önce bir şifre kasası oluşturun.", host), "Kasa oluştur",
                async () => { await ShowVaultAsync(); SavePending(); }, "Şimdi değil", () => _pending = null);
            return;
        }
        if (!vault.IsUnlocked)
        {
            ShowInfoBar(Loc.Fmt(Loc.T("{0} için şifre ({1}) kaydedilsin mi? Kasa kilitli."), host, who), "Kilidi aç ve kaydet",
                async () => { await ShowVaultAsync(); SavePending(); }, "Bu site için hiçbir zaman", NeverSaveForPending);
            return;
        }

        var existing = vault.FindForOrigin(pending.Origin).FirstOrDefault(x => x.Username == pending.Username);
        var insecure = pending.Origin.StartsWith("http://", StringComparison.Ordinal) ? " (dikkat: bağlantı şifreli değil)" : "";
        ShowInfoBar((existing is null ? Loc.Fmt("{0} için şifre ({1}) kasaya kaydedilsin mi?", host, who) : Loc.Fmt("{0} için kayıtlı şifre ({1}) güncellensin mi?", host, who)) + insecure,
            existing is null ? "Kaydet" : "Güncelle", SavePending, "Bu site için hiçbir zaman", NeverSaveForPending);
    }

    private void SavePending()
    {
        var pending = _pending;
        var vault = AppState.Vault;
        if (pending is null || !vault.IsUnlocked) return;
        vault.AddOrUpdate(pending.Origin, pending.Username, pending.Password);
        _pending = null;
        AppState.TouchVault();
        ShowToast("Şifre kasaya kaydedildi.");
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
