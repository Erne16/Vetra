using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Öğe Seçici (Element Picker / Zapper)

    private const string PickerScript = """
        (function () {
          if (window.__vetraPickerCleanup) { window.__vetraPickerCleanup(); return; }
          var post = window.chrome.webview.postMessage.bind(window.chrome.webview);
          var overlay = document.createElement('div');
          overlay.style.cssText = 'position:fixed;pointer-events:none;z-index:2147483646;border:2px dashed #ff5555;background:rgba(255,85,85,0.12);border-radius:4px;transition:all 60ms ease;';
          var tip = document.createElement('div');
          tip.style.cssText = 'position:fixed;pointer-events:none;z-index:2147483647;background:#17181c;color:#fff;font:600 12px/1.3 "Segoe UI",system-ui,sans-serif;padding:4px 8px;border-radius:6px;border:1px solid #444;max-width:320px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;';
          document.documentElement.appendChild(overlay);
          document.documentElement.appendChild(tip);

          var current = null;
          function cssEscape(s) {
            return window.CSS && CSS.escape ? CSS.escape(s) : String(s).replace(/[^a-zA-Z0-9_-]/g, '\\$&');
          }
          function selectorFor(el) {
            if (!el || el === document.body || el === document.documentElement) return '';
            if (el.id) {
              var byId = '#' + cssEscape(el.id);
              try { if (document.querySelectorAll(byId).length === 1) return byId; } catch (e) {}
            }
            var parts = [];
            var node = el;
            for (var depth = 0; node && node.nodeType === 1 && node !== document.body && depth < 4; depth++) {
              var tag = node.tagName.toLowerCase();
              var cls = [];
              if (node.classList) {
                for (var i = 0; i < node.classList.length && cls.length < 2; i++) {
                  var c = node.classList[i];
                  if (c && !/[:\[\]\(\)]/.test(c)) cls.push('.' + cssEscape(c));
                }
              }
              var seg = tag + cls.join('');
              parts.unshift(seg);
              var joined = parts.join(' > ');
              try { if (document.querySelectorAll(joined).length <= 3) return joined; } catch (e) {}
              node = node.parentElement;
            }
            return parts.join(' > ');
          }
          function move(e) {
            var el = document.elementFromPoint(e.clientX, e.clientY);
            if (!el || el === overlay || el === tip || el === document.documentElement || el === document.body) {
              overlay.style.display = 'none'; tip.style.display = 'none'; current = null; return;
            }
            current = el;
            var r = el.getBoundingClientRect();
            overlay.style.display = 'block';
            overlay.style.left = r.left + 'px'; overlay.style.top = r.top + 'px';
            overlay.style.width = r.width + 'px'; overlay.style.height = r.height + 'px';
            var sel = selectorFor(el);
            tip.textContent = sel || el.tagName.toLowerCase();
            tip.style.display = 'block';
            tip.style.left = Math.min(window.innerWidth - 200, Math.max(6, e.clientX + 12)) + 'px';
            tip.style.top = Math.min(window.innerHeight - 36, Math.max(6, e.clientY + 14)) + 'px';
          }
          function click(e) {
            if (!e.isTrusted) return;
            e.preventDefault();
            e.stopPropagation();
            e.stopImmediatePropagation();
            var sel = selectorFor(current);
            cleanup();
            if (sel) post('__T__|pick|' + sel);
          }
          function key(e) {
            if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); cleanup(); }
          }
          function cleanup() {
            removeEventListener('mousemove', move, true);
            removeEventListener('click', click, true);
            removeEventListener('keydown', key, true);
            overlay.remove();
            tip.remove();
            delete window.__vetraPickerCleanup;
          }
          window.__vetraPickerCleanup = cleanup;
          addEventListener('mousemove', move, true);
          addEventListener('click', click, true);
          addEventListener('keydown', key, true);
        })();
        """;

    private async Task StartElementPickerAsync()
    {
        if (Current is not { Page: null } tab || CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        try
        {
            await core.ExecuteScriptAsync(PickerScript.Replace("__T__", tab.Token));
            ShowToast("Gizlemek istediğiniz öğeye tıklayın (iptal: Esc).");
        }
        catch { }
    }

    private async void HandlePickedSelector(string selector)
    {
        selector = (selector ?? "").Trim();
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        var host = HostOf(core.Source);
        if (host is null || !CosmeticFilter.IsSafeSelector(selector))
        {
            ShowToast("Bu öğe için güvenli kural oluşturulamadı.");
            return;
        }

        try
        {
            var rule = $"{host}##{selector}";
            var lines = ListUpdater.LoadCustom().Replace("\r", "").Split('\n')
                .Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            if (!lines.Contains(rule, StringComparer.OrdinalIgnoreCase))
            {
                lines.Add(rule);
                ListUpdater.SaveCustom(string.Join("\n", lines) + "\n");
                ListUpdater.LoadInto(AppState.Filters, AppState.Cosmetic);
                _cachedCss = null;
            }

            var css = selector + " { display: none !important; }";
            await core.ExecuteScriptAsync(CosmeticScript.Replace("__CSS__", JsonSerializer.Serialize(css)));
            ShowInfoBar(Loc.Fmt("Öğe gizlendi ({0}).", host), "Geri al", () => UndoZapRule(rule),
                "Kendi kurallarım", () => { ShowSettings(); if (_tabs.FirstOrDefault(t => t.InternalKey == "ayarlar")?.Page is SettingsPage sp) sp.OpenCustomRules(); }, "IconShield");
        }
        catch { }
    }

    private static bool HasZappedRulesFor(string? host)
    {
        if (string.IsNullOrEmpty(host)) return false;
        var prefix = host + "##";
        return ListUpdater.LoadCustom().Replace("\r", "").Split('\n')
            .Any(l => l.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    private void UndoZapRule(string rule)
    {
        try
        {
            var lines = ListUpdater.LoadCustom().Replace("\r", "").Split('\n')
                .Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            var idx = lines.FindLastIndex(l => l.Trim().Equals(rule, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) lines.RemoveAt(idx);
            ListUpdater.SaveCustom(lines.Count == 0 ? "" : string.Join("\n", lines) + "\n");
            ListUpdater.LoadInto(AppState.Filters, AppState.Cosmetic);
            _cachedCss = null;
            HideInfoBar();
            CurrentCore?.Reload();
            ShowToast("Gizlenen öğe geri alındı.");
        }
        catch { }
    }

    private void ResetZappedForCurrentSite()
    {
        var host = HostOf(CurrentCore?.Source);
        if (host is null) return;
        try
        {
            var prefix = host + "##";
            var lines = ListUpdater.LoadCustom().Replace("\r", "").Split('\n')
                .Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            var removed = lines.RemoveAll(l => l.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (removed == 0) { ShowToast("Bu sitede gizlenmiş öğe yok."); return; }
            ListUpdater.SaveCustom(lines.Count == 0 ? "" : string.Join("\n", lines) + "\n");
            ListUpdater.LoadInto(AppState.Filters, AppState.Cosmetic);
            _cachedCss = null;
            HideInfoBar();
            CurrentCore?.Reload();
            ShowToast(Loc.Fmt("{0} için {1} gizleme kuralı kaldırıldı.", host, removed));
        }
        catch { }
    }

    // ---------------------------------------------------------------- Site Bazlı Çerez Görüntüleyici / Tekil Silici

    private async Task ShowSiteCookiesAsync()
    {
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        var host = HostOf(core.Source);
        if (host is null) return;
        var reg = ThirdParties.Registrable(host);
        Brush Res(string k) => (Brush)FindResource(k);

        List<VetraCookie> allCookies;
        try
        {
            allCookies = (await core.CookieManager.GetCookiesAsync(null))
                .Where(c => ThirdParties.Registrable(c.Domain.TrimStart('.')) == reg)
                .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            ShowToast("Çerezler okunamadı.");
            return;
        }

        var localItems = new List<(string Key, int Length)>();
        async Task LoadLocalStorageAsync()
        {
            localItems.Clear();
            try
            {
                var raw = await core.ExecuteScriptAsync("(function(){try{var o=[];for(var i=0;i<localStorage.length;i++){var k=localStorage.key(i);o.push({k:k,l:(localStorage.getItem(k)||'').length});}return o;}catch(e){return [];}})()");
                using var doc = System.Text.Json.JsonDocument.Parse(raw);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    foreach (var el in doc.RootElement.EnumerateArray())
                    {
                        var k = el.TryGetProperty("k", out var kp) ? kp.GetString() ?? "" : "";
                        var l = el.TryGetProperty("l", out var lp) && lp.TryGetInt32(out var lv) ? lv : 0;
                        if (k.Length > 0) localItems.Add((k, l));
                    }
                    localItems.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));
                }
            }
            catch { }
        }
        await LoadLocalStorageAsync();

        var win = new Window
        {
            Title = Loc.Fmt("{0} — Çerezler ve depolama", reg),
            Width = 560, Height = 580, Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };

        var root = new DockPanel { Margin = new Thickness(22) };
        var head = new StackPanel();
        DockPanel.SetDock(head, Dock.Top);
        var titleRow = new DockPanel { LastChildFill = false };
        titleRow.Children.Add(new TextBlock { Text = reg, FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        var countText = new TextBlock { Foreground = Res("FgMuted"), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(countText, Dock.Right);
        titleRow.Children.Add(countText);
        head.Children.Add(titleRow);

        var mode = "cookies";
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        var cookiesTab = new RadioButton { Content = Loc.T("Çerezler"), GroupName = "SiteDataTab", IsChecked = true, Style = (Style)FindResource("FilterPill") };
        var storageTab = new RadioButton { Content = Loc.T("Site depolama (localStorage)"), GroupName = "SiteDataTab", Style = (Style)FindResource("FilterPill") };
        tabs.Children.Add(cookiesTab);
        tabs.Children.Add(storageTab);
        head.Children.Add(tabs);

        var search = new TextBox { Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 10, 0, 10) };
        System.Windows.Automation.AutomationProperties.SetName(search, Loc.T("Çerezlerde ve depolamada ara"));
        head.Children.Add(search);
        root.Children.Add(head);

        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var delAll = new Button { Content = Loc.T("Tümünü sil"), Padding = new Thickness(14, 7, 14, 7) };
        var closeBtn = new Button { Content = Loc.T("Kapat"), IsCancel = true, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(8, 0, 0, 0) };
        closeBtn.Click += (_, _) => win.Close();
        footer.Children.Add(delAll);
        footer.Children.Add(closeBtn);
        root.Children.Add(footer);

        var list = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        void Render()
        {
            list.Children.Clear();
            var q = (search.Text ?? "").Trim();

            if (mode == "cookies")
            {
                var shown = allCookies.Where(c => q.Length == 0 ||
                    c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    c.Domain.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
                countText.Text = Loc.Fmt("{0} çerez", allCookies.Count);
                delAll.IsEnabled = allCookies.Count > 0;

                if (shown.Count == 0)
                {
                    list.Children.Add(new TextBlock { Text = Loc.T("Bu sitede çerez yok."), Foreground = Res("FgMuted"), Margin = new Thickness(4, 18, 4, 18), HorizontalAlignment = HorizontalAlignment.Center });
                    return;
                }
                foreach (var c in shown)
                {
                    var cookie = c;
                    var row = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 10, 9), Margin = new Thickness(0, 0, 0, 6) };
                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var info = new StackPanel();
                    info.Children.Add(new TextBlock { Text = cookie.Name, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
                    var flags = new List<string> { cookie.Domain + cookie.Path };
                    if (cookie.IsHttpOnly) flags.Add("HttpOnly");
                    if (cookie.IsSecure) flags.Add("Secure");
                    if (cookie.IsSession) flags.Add(Loc.T("Oturum"));
                    info.Children.Add(new TextBlock { Text = string.Join(" · ", flags), FontSize = 11.5, Foreground = Res("FgMuted"), TextTrimming = TextTrimming.CharacterEllipsis });
                    grid.Children.Add(info);

                    var del = new Button { Content = Loc.T("Sil"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    del.Click += (_, _) =>
                    {
                        if (core.IsMainProfile) CookieKeeper.Trace.UserDeleting(DateTimeOffset.UtcNow);
                        try { core.CookieManager.DeleteCookie(cookie); } catch { }
                        _ = CookieKeeper.AfterUserClearAsync(); // silinen çerez kasadan geri gelmesin
                        allCookies.Remove(cookie);
                        Render();
                    };
                    Grid.SetColumn(del, 1);
                    grid.Children.Add(del);
                    row.Child = grid;
                    list.Children.Add(row);
                }
            }
            else
            {
                var shown = localItems.Where(i => q.Length == 0 || i.Key.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
                countText.Text = Loc.Fmt("{0} anahtar", localItems.Count);
                delAll.IsEnabled = localItems.Count > 0;

                if (shown.Count == 0)
                {
                    list.Children.Add(new TextBlock { Text = Loc.T("Bu sitede localStorage kaydı yok."), Foreground = Res("FgMuted"), Margin = new Thickness(4, 18, 4, 18), HorizontalAlignment = HorizontalAlignment.Center });
                    return;
                }
                foreach (var entry in shown)
                {
                    var key = entry.Key;
                    var row = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 10, 9), Margin = new Thickness(0, 0, 0, 6) };
                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var info = new StackPanel();
                    info.Children.Add(new TextBlock { Text = key, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
                    info.Children.Add(new TextBlock { Text = Loc.Fmt("{0} karakter", entry.Length), FontSize = 11.5, Foreground = Res("FgMuted") });
                    grid.Children.Add(info);

                    var del = new Button { Content = Loc.T("Sil"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                    del.Click += async (_, _) =>
                    {
                        try { await core.ExecuteScriptAsync($"localStorage.removeItem({System.Text.Json.JsonSerializer.Serialize(key)})"); } catch { }
                        localItems.RemoveAll(x => x.Key == key);
                        Render();
                    };
                    Grid.SetColumn(del, 1);
                    grid.Children.Add(del);
                    row.Child = grid;
                    list.Children.Add(row);
                }
            }
        }

        cookiesTab.Checked += (_, _) => { mode = "cookies"; Render(); };
        storageTab.Checked += (_, _) => { mode = "storage"; Render(); };
        delAll.Click += async (_, _) =>
        {
            if (mode == "cookies")
            {
                if (core.IsMainProfile) CookieKeeper.Trace.UserDeleting(DateTimeOffset.UtcNow);
                foreach (var c in allCookies.ToList()) try { core.CookieManager.DeleteCookie(c); } catch { }
                await CookieKeeper.AfterUserClearAsync();
                allCookies.Clear();
            }
            else
            {
                try { await core.ExecuteScriptAsync("localStorage.clear()"); } catch { }
                localItems.Clear();
            }
            Render();
        };
        search.TextChanged += (_, _) => Render();
        Render();
        win.Content = root;
        win.ShowDialog();
    }

    // ---------------------------------------------------------------- Kullanıcı Betikleri (Userscripts)

    private async Task RunUserscriptsAsync(VetraWebCore core)
    {
        if (_isPrivate || !IsWebAddress(core.Source)) return;
        var matches = UserScriptStore.ForUrl(core.Source);
        foreach (var s in matches)
        {
            try { await core.ExecuteScriptAsync("(function(){\n" + s.Code + "\n})();"); } catch { }
        }
    }

    private void ShowUserscriptsDialog()
    {
        Brush Res(string k) => (Brush)FindResource(k);
        var scripts = UserScriptStore.Load();

        var win = new Window
        {
            Title = Loc.T("Kullanıcı betikleri"),
            Width = 560, Height = 540, Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };

        var root = new DockPanel { Margin = new Thickness(22) };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(head, Dock.Top);
        var addBtn = new Button { Content = Loc.T("+ Yeni betik"), Style = (Style)FindResource("PrimaryButton"), Padding = new Thickness(14, 7, 14, 7) };
        DockPanel.SetDock(addBtn, Dock.Right);
        head.Children.Add(addBtn);
        head.Children.Add(new TextBlock { Text = Loc.T("Eşleşen sitelerde sayfa yüklendiğinde otomatik çalışan yerel JavaScript betikleri."), Foreground = Res("FgMuted"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        root.Children.Add(head);

        var list = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        void Render()
        {
            list.Children.Clear();
            if (scripts.Count == 0)
            {
                list.Children.Add(new TextBlock { Text = Loc.T("Henüz kullanıcı betiği yok."), Foreground = Res("FgMuted"), Margin = new Thickness(4, 24, 4, 24), HorizontalAlignment = HorizontalAlignment.Center });
                return;
            }
            foreach (var item in scripts)
            {
                var s = item;
                var row = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 10, 10), Margin = new Thickness(0, 0, 0, 8) };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(s.Name) ? s.MatchPattern : s.Name, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
                info.Children.Add(new TextBlock { Text = s.MatchPattern, FontSize = 12, Foreground = Res("FgMuted"), TextTrimming = TextTrimming.CharacterEllipsis });
                grid.Children.Add(info);

                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(right, 1);
                var toggle = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = s.Enabled, Margin = new Thickness(0, 0, 8, 0) };
                System.Windows.Automation.AutomationProperties.SetName(toggle, s.Name);
                toggle.Checked += (_, _) => { s.Enabled = true; UserScriptStore.Save(scripts); };
                toggle.Unchecked += (_, _) => { s.Enabled = false; UserScriptStore.Save(scripts); };
                right.Children.Add(toggle);

                var edit = new Button { Content = Loc.T("Düzenle"), Padding = new Thickness(10, 5, 10, 5), Margin = new Thickness(0, 0, 6, 0) };
                edit.Click += (_, _) =>
                {
                    if (EditUserscriptModal(win, s)) { UserScriptStore.Save(scripts); Render(); }
                };
                right.Children.Add(edit);

                var del = new Button { Content = Loc.T("Sil"), Padding = new Thickness(10, 5, 10, 5) };
                del.Click += (_, _) => { scripts.Remove(s); UserScriptStore.Save(scripts); Render(); };
                right.Children.Add(del);

                grid.Children.Add(right);
                row.Child = grid;
                list.Children.Add(row);
            }
        }

        addBtn.Click += (_, _) =>
        {
            var fresh = new UserScriptItem { MatchPattern = HostOf(CurrentCore?.Source) ?? "*" };
            if (EditUserscriptModal(win, fresh))
            {
                scripts.Add(fresh);
                UserScriptStore.Save(scripts);
                Render();
            }
        };

        Render();
        win.Content = root;
        win.ShowDialog();
    }

    private bool EditUserscriptModal(Window owner, UserScriptItem item)
    {
        Brush Res(string k) => (Brush)FindResource(k);
        var nameBox = new TextBox { Text = item.Name, Margin = new Thickness(0, 4, 0, 10), MaxLength = 80 };
        var matchBox = new TextBox { Text = item.MatchPattern, Margin = new Thickness(0, 4, 0, 10), MaxLength = 200 };
        var codeBox = new TextBox
        {
            Text = item.Code, AcceptsReturn = true, AcceptsTab = true, Height = 180,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 12.5,
            Margin = new Thickness(0, 4, 0, 14),
        };

        var save = new Button { Content = Loc.T("Kaydet"), Style = (Style)FindResource("PrimaryButton"), Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Loc.T("Vazgeç"), IsCancel = true, Padding = new Thickness(18, 7, 18, 7) };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        btns.Children.Add(save); btns.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = Loc.T("Betik adı"), Foreground = Res("FgMuted"), FontSize = 12 });
        panel.Children.Add(nameBox);
        panel.Children.Add(new TextBlock { Text = Loc.T("Site deseni (ör. *.youtube.com ya da *)"), Foreground = Res("FgMuted"), FontSize = 12 });
        panel.Children.Add(matchBox);
        panel.Children.Add(new TextBlock { Text = Loc.T("JavaScript kodu"), Foreground = Res("FgMuted"), FontSize = 12 });
        panel.Children.Add(codeBox);
        panel.Children.Add(btns);

        var w = new Window
        {
            Title = Loc.T("Kullanıcı betiği"), Content = panel, Width = 500, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(codeBox.Text)) return;
            item.Name = (nameBox.Text ?? "").Trim();
            item.MatchPattern = string.IsNullOrWhiteSpace(matchBox.Text) ? "*" : matchBox.Text.Trim();
            item.Code = codeBox.Text;
            w.DialogResult = true;
        };
        return w.ShowDialog() == true;
    }

    // ---------------------------------------------------------------- Özel Klavye Kısayolları

    private void ShowShortcutsDialog()
    {
        Brush Res(string k) => (Brush)FindResource(k);
        var win = new Window
        {
            Title = Loc.T("Klavye kısayolları"),
            Width = 520, Height = 540, Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };

        var root = new DockPanel { Margin = new Thickness(22) };
        var footer = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        var resetAll = new Button { Content = Loc.T("Varsayılana sıfırla"), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
        var closeBtn = new Button { Content = Loc.T("Kapat"), IsCancel = true, Padding = new Thickness(14, 7, 14, 7) };
        closeBtn.Click += (_, _) => win.Close();
        footer.Children.Add(resetAll); footer.Children.Add(closeBtn);
        root.Children.Add(footer);

        var list = new StackPanel();
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        string? capturingCmd = null;
        Button? capturingBtn = null;

        void Render()
        {
            list.Children.Clear();
            capturingCmd = null;
            capturingBtn = null;
            foreach (var (cmd, label, defKey) in ShortcutMap.Editable)
            {
                var c = cmd;
                var bound = _prefs.CustomShortcuts.TryGetValue(c, out var v) ? v : defKey;
                var row = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 9, 10, 9), Margin = new Thickness(0, 0, 0, 6) };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                grid.Children.Add(new TextBlock { Text = Loc.T(label), Foreground = Res("Fg"), VerticalAlignment = VerticalAlignment.Center });

                var btn = new Button
                {
                    Content = string.IsNullOrEmpty(bound) ? Loc.T("Ata") : bound,
                    Padding = new Thickness(12, 5, 12, 5), MinWidth = 110,
                };
                btn.Click += (_, _) =>
                {
                    capturingCmd = c;
                    capturingBtn = btn;
                    btn.Content = Loc.T("Tuşlara basın…");
                };
                Grid.SetColumn(btn, 1);
                grid.Children.Add(btn);
                row.Child = grid;
                list.Children.Add(row);
            }
        }

        win.PreviewKeyDown += (_, e) =>
        {
            if (capturingCmd is null) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { Render(); e.Handled = true; return; }
            var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
            var combo = ShortcutMap.Format(key, ctrl, shift, alt);
            if (combo is null) return;
            _prefs.CustomShortcuts[capturingCmd] = combo;
            try { _prefs.Save(); } catch { }
            e.Handled = true;
            Render();
        };

        resetAll.Click += (_, _) =>
        {
            _prefs.CustomShortcuts.Clear();
            try { _prefs.Save(); } catch { }
            Render();
        };

        Render();
        win.Content = root;
        win.ShowDialog();
    }
}
