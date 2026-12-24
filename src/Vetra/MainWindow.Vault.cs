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
        var list = new StackPanel { Margin = new Thickness(4) };
        var siteIcon = tab.Favicon ?? SiteIcons.ImageFor(core.Source);
        var host = Uri.TryCreate(origin, UriKind.Absolute, out var originUri) ? originUri.Host : origin;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];

        FrameworkElement SiteAvatar(int size)
        {
            var cr = new CornerRadius(size >= 26 ? 8 : 6);
            if (siteIcon is not null)
            {
                var img = new Image { Source = siteIcon, Stretch = System.Windows.Media.Stretch.Uniform };
                System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, System.Windows.Media.BitmapScalingMode.HighQuality);
                return new Border
                {
                    Width = size, Height = size, CornerRadius = cr,
                    Background = System.Windows.Media.Brushes.White,
                    Padding = new Thickness(size >= 26 ? 4 : 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = img,
                };
            }
            var hHash = 17;
            foreach (var ch in host) hHash = unchecked(hHash * 31 + ch);
            var palette = new[] { "#4C8BF5", "#7C6BFF", "#3FB97C", "#E08B3C", "#E05A6D", "#38A3C7" };
            var bg = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(palette[(int)((uint)hHash % (uint)palette.Length)]);
            var letter = host.Length > 0 ? char.ToUpperInvariant(host[0]).ToString() : "?";
            return new Border
            {
                Width = size, Height = size, CornerRadius = cr,
                Background = new System.Windows.Media.SolidColorBrush(bg),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = letter, Foreground = System.Windows.Media.Brushes.White,
                    FontSize = size * 0.48, FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
        }

        // Üst bilgi şeridi: site logosu + alan adı + Kasa etiketi
        var head = new DockPanel { Margin = new Thickness(8, 6, 8, 6) };
        var badge = new Border
        {
            Background = Res("BgField"), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(7, 2, 7, 2), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = Loc.T("Kasa"), Foreground = Res("FgDim"), FontSize = 10.5, FontWeight = FontWeights.SemiBold },
        };
        DockPanel.SetDock(badge, Dock.Right);
        head.Children.Add(badge);
        var headLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var headIcon = SiteAvatar(20);
        headIcon.Margin = new Thickness(0, 0, 8, 0);
        headLeft.Children.Add(headIcon);
        headLeft.Children.Add(new TextBlock { Text = host, Foreground = Res("FgMuted"), FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        head.Children.Add(headLeft);
        list.Children.Add(head);
        list.Children.Add(new Border { Height = 1, Background = Res("Border"), Margin = new Thickness(6, 0, 6, 4) });

        if (origin.StartsWith("http://", StringComparison.Ordinal))
        {
            list.Children.Add(new Border
            {
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(30, 229, 83, 83)),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(4, 2, 4, 4),
                Child = new TextBlock
                {
                    Text = Loc.T("Dikkat: bağlantı şifreli değil (HTTP)"),
                    Foreground = Res("Danger"), FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                },
            });
        }

        Border AccountRow(FrameworkElement leading, string title, string sub, bool hasTotp, string trailingIcon, Action action, double titleSize = 13.5, FontWeight? weight = null)
        {
            var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 8, 10, 8), Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.Hand };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            leading.Margin = new Thickness(0, 0, 11, 0);
            grid.Children.Add(leading);
            var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            texts.Children.Add(new TextBlock { Text = title, Foreground = Res("Fg"), FontSize = titleSize, FontWeight = weight ?? FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (sub.Length > 0 || hasTotp)
            {
                var subRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 0) };
                if (sub.Length > 0) subRow.Children.Add(new TextBlock { Text = sub, Foreground = Res("FgDim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
                if (hasTotp)
                {
                    subRow.Children.Add(new Border
                    {
                        Background = Res("BgField"), CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(5, 1, 5, 1), Margin = new Thickness(sub.Length > 0 ? 8 : 0, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock { Text = Loc.T("2FA"), Foreground = Res("Accent"), FontSize = 10, FontWeight = FontWeights.SemiBold },
                    });
                }
                texts.Children.Add(subRow);
            }
            Grid.SetColumn(texts, 1);
            grid.Children.Add(texts);
            var trailing = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource(trailingIcon),
                Fill = Res("FgDim"), Width = 13, Height = 13, Stretch = System.Windows.Media.Stretch.Uniform,
                Margin = new Thickness(10, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(trailing, 2);
            grid.Children.Add(trailing);
            row.Child = grid;
            row.MouseEnter += (_, _) => row.Background = Res("BgHover");
            row.MouseLeave += (_, _) => row.Background = System.Windows.Media.Brushes.Transparent;
            row.MouseLeftButtonDown += (_, ev) => { ev.Handled = true; HideFillPopup(); action(); };
            System.Windows.Automation.AutomationProperties.SetName(row, title);
            return row;
        }

        if (!vault.IsUnlocked)
        {
            if (afterUnlock) return;
            var lockBadge = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(8), Background = Res("BgField"), VerticalAlignment = VerticalAlignment.Center,
                Child = new System.Windows.Shapes.Path { Data = (System.Windows.Media.Geometry)FindResource("IconLock"), Fill = Res("Accent"), Width = 14, Height = 14, Stretch = System.Windows.Media.Stretch.Uniform },
            };
            list.Children.Add(AccountRow(lockBadge, Loc.T("Kayıtlı şifreleri kullan"), Loc.T("Şifre kasasının kilidini açın"), false, "IconChevronRight", async () =>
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
            }));
        }
        else
        {
            foreach (var entry in matches.Take(6))
            {
                var e = entry;
                list.Children.Add(AccountRow(SiteAvatar(28),
                    e.Username.Length > 0 ? e.Username : Loc.T("(kullanıcı adı yok)"),
                    "••••••••", !string.IsNullOrWhiteSpace(e.TotpSecret), "IconKey", () => FillAsync(e)));
            }
            AppState.TouchVault();
        }
        list.Children.Add(new Border { Height = 1, Background = Res("Border"), Margin = new Thickness(6, 4, 6, 4) });
        var manageGlyph = new Border
        {
            Width = 28, Height = 20, VerticalAlignment = VerticalAlignment.Center,
            Child = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource("IconSettings"),
                Fill = Res("FgMuted"), Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        list.Children.Add(AccountRow(manageGlyph, Loc.T("Şifreleri yönet"), "", false, "IconChevronRight", OpenVaultTab, titleSize: 12.5, weight: FontWeights.Normal));

        _fillPopup ??= new System.Windows.Controls.Primitives.Popup
        {
            AllowsTransparency = true, StaysOpen = true, Focusable = false,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Relative,
        };
        _fillPopup.IsOpen = false;
        var minWidth = Math.Clamp(w * zoom, 280, 420);
        _fillPopup.PlacementTarget = tab.View;
        _fillPopup.HorizontalOffset = Math.Clamp(x * zoom, 0, Math.Max(0, viewW - 280)) - 8;
        _fillPopup.VerticalOffset = Math.Clamp((y + h) * zoom + 4, 0, Math.Max(0, viewH - 60)) - 8;
        _fillPopup.Child = new Border
        {
            Background = Res("BgRaised"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(4), Margin = new Thickness(8),
            MinWidth = minWidth, MaxWidth = 420, Child = list,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 20, ShadowDepth = 6, Opacity = 0.45, Color = System.Windows.Media.Colors.Black },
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
