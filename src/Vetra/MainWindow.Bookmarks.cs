using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

/// <summary>Yer imleri çubuğu (Ctrl+Shift+B), klasörler ve HTML içe/dışa aktarma.</summary>
public partial class MainWindow
{
    private bool _bookmarksBarHooked;

    private void ApplyBookmarksBar()
    {
        if (!_bookmarksBarHooked)
        {
            _bookmarksBarHooked = true;
            _bookmarks.Changed += () => Dispatcher.BeginInvoke(RebuildBookmarksBar);
        }
        BookmarksBar.Visibility = _prefs.ShowBookmarksBar && !_fullscreen ? Visibility.Visible : Visibility.Collapsed;
        if (_prefs.ShowBookmarksBar) RebuildBookmarksBar();
    }

    private void ToggleBookmarksBar()
    {
        _prefs.ShowBookmarksBar = !_prefs.ShowBookmarksBar;
        try { _prefs.Save(); } catch { }
        ApplyBookmarksBar();
    }

    private Button BarButton(string text, bool folder, string? url = null)
    {
        var label = text.Length > 24 ? text[..24] + "…" : text;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (folder)
        {
            row.Children.Add(new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource("IconFolder"),
                Width = 13, Height = 13, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
                Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else if (url is not null && SiteIcons.ImageFor(url) is { } iconImg)
        {
            var img = new Image { Source = iconImg, Width = 14, Height = 14, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, System.Windows.Media.BitmapScalingMode.HighQuality);
            row.Children.Add(img);
        }
        else
        {
            row.Children.Add(new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource("IconGlobe"),
                Width = 13, Height = 13, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgDim"),
                Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
            });
        }
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });

        return new Button
        {
            Content = row, ToolTip = text, Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, 2, 0),
            Background = System.Windows.Media.Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = (System.Windows.Media.Brush)FindResource("Fg"),
            FontSize = 12.5, Cursor = Cursors.Hand,
        };
    }

    private void RebuildBookmarksBar()
    {
        if (!_prefs.ShowBookmarksBar) return;
        BookmarksBarPanel.Children.Clear();
        var items = _bookmarks.Items;
        if (items.Count == 0)
        {
            BookmarksBarPanel.Children.Add(new TextBlock { Text = Loc.T("Yer imleri burada görünür: bir sayfada Ctrl+D'ye basın."), Foreground = (System.Windows.Media.Brush)FindResource("FgDim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
            return;
        }
        foreach (var entry in items.Where(i => string.IsNullOrEmpty(i.Folder)))
        {
            var b = BarButton(entry.Title, false, entry.Url);
            var e = entry;
            b.Click += (_, _) => OpenBookmark(e.Url, false);
            b.PreviewMouseDown += (_, ev) => { if (ev.ChangedButton == MouseButton.Middle) { OpenBookmark(e.Url, true); ev.Handled = true; } };
            b.ContextMenu = BookmarkMenu(e);
            BookmarksBarPanel.Children.Add(b);
        }
        foreach (var folder in _bookmarks.Folders)
        {
            var b = BarButton(folder, true);
            var name = folder;
            b.PreviewMouseDown += (_, ev) =>
            {
                if (ev.ChangedButton != MouseButton.Middle) return;
                ev.Handled = true;
                foreach (var entry in _bookmarks.Items.Where(i => string.Equals(i.Folder, name, StringComparison.OrdinalIgnoreCase)).Take(15).ToList())
                    OpenBookmark(entry.Url, true);
            };
            b.Click += (_, _) =>
            {
                var menu = new ContextMenu { PlacementTarget = b, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                foreach (var e in _bookmarks.Items.Where(i => string.Equals(i.Folder, name, StringComparison.OrdinalIgnoreCase)))
                {
                    var entry = e;
                    var mi = new MenuItem { Header = entry.Title.Length > 50 ? entry.Title[..50] + "…" : entry.Title, ToolTip = entry.Url, MinWidth = 220 };
                    if (SiteIcons.ImageFor(entry.Url) is { } img)
                        mi.Icon = new Image { Source = img, Width = 15, Height = 15 };
                    mi.Click += (_, _) => OpenBookmark(entry.Url, false);
                    mi.ContextMenu = BookmarkMenu(entry);
                    menu.Items.Add(mi);
                }
                menu.IsOpen = true;
            };
            BookmarksBarPanel.Children.Add(b);
        }
    }

    private void OpenBookmark(string url, bool newTab)
    {
        if (!IsWebAddress(url)) return;
        if (newTab || Current is null || CurrentCore is null) _ = AddTabAsync(url);
        else CurrentCore.Navigate(url);
    }

    private ContextMenu BookmarkMenu(PageEntry entry)
    {
        var menu = new ContextMenu();
        var open = new MenuItem { Header = Loc.T("Yeni sekmede aç") };
        open.Click += (_, _) => OpenBookmark(entry.Url, true);
        var move = new MenuItem { Header = Loc.T("Klasöre taşı") };
        var root = new MenuItem { Header = Loc.T("Klasörsüz (çubukta göster)") };
        root.Click += (_, _) => _bookmarks.SetFolder(entry, null);
        move.Items.Add(root);
        foreach (var f in _bookmarks.Folders)
        {
            var name = f;
            var mi = new MenuItem { Header = name };
            mi.Click += (_, _) => _bookmarks.SetFolder(entry, name);
            move.Items.Add(mi);
        }
        var fresh = new MenuItem { Header = Loc.T("Yeni klasör…") };
        fresh.Click += (_, _) =>
        {
            var name = AskFolderName();
            if (name is not null) _bookmarks.SetFolder(entry, name);
        };
        move.Items.Add(fresh);
        var del = new MenuItem { Header = Loc.T("Sil") };
        del.Click += (_, _) => { _bookmarks.Remove(entry); UpdateStar(); };
        menu.Items.Add(open);
        menu.Items.Add(move);
        menu.Items.Add(new Separator());
        menu.Items.Add(del);
        return menu;
    }

    private string? AskFolderName(string label = "Klasör adı", string title = "Yeni klasör")
    {
        var box = new TextBox { Margin = new Thickness(0, 6, 0, 0), MaxLength = 60 };
        var ok = new Button { Content = Loc.T("Tamam"), IsDefault = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 16, 8, 0) };
        var cancel = new Button { Content = Loc.T("Vazgeç"), IsCancel = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 16, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = Loc.T(label), Foreground = (System.Windows.Media.Brush)FindResource("FgMuted") });
        panel.Children.Add(box); panel.Children.Add(buttons);
        var w = new Window
        {
            Title = Loc.T(title), Content = panel, Width = 360, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        string? result = null;
        ok.Click += (_, _) => { if (box.Text.Trim().Length > 0) { result = box.Text.Trim(); w.DialogResult = true; } };
        w.Loaded += (_, _) => box.Focus();
        w.ShowDialog();
        return result;
    }

    // ---- Gizlilik röntgeni: sayfanın istek attığı üçüncü taraflar + "bu siteyi unut"

    private void ShowXray()
    {
        if (Current is not { } tab || CurrentCore is not { } core) return;
        var host = HostOf(core.Source);
        if (host is null) return;
        var groups = ThirdParties.Group(tab.ThirdParty.ToDictionary(k => k.Key, v => v.Value));
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);

        var win = new Window
        {
            Title = Loc.T("Bu sayfa nerelere bağlandı?"), Width = 520, Height = 560, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        var root = new DockPanel { Margin = new Thickness(22) };
        var head = new StackPanel();
        DockPanel.SetDock(head, Dock.Top);
        head.Children.Add(new TextBlock { Text = host, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        head.Children.Add(new TextBlock
        {
            Text = groups.Count == 0 ? "Bu sayfa başka alan adlarına istek atmadı (ya da sayfa henüz yüklenmedi)."
                : Loc.Fmt("Bu sayfa {0} başka siteye bağlanmak istedi. Kırmızı olanları Vetra durdurdu.", groups.Count),
            TextWrapping = TextWrapping.Wrap, Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 12),
        });
        root.Children.Add(head);

        var forget = new Button { Content = Loc.T("Bu sitenin kayıtlarını sil"), Padding = new Thickness(16, 8, 16, 8), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        DockPanel.SetDock(forget, Dock.Bottom);
        forget.Click += async (_, _) =>
        {
            if (Msg.Show(win, Loc.Fmt("{0} sitesinin bu bilgisayardaki bütün kayıtları silinsin mi? Siteden çıkış yapılır.", ThirdParties.Registrable(host)), "Siteyi unut", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            forget.IsEnabled = false;
            var n = await ForgetSiteAsync(core, host);
            forget.Content = Loc.Fmt("Silindi ({0} kayıt)", n);
        };
        root.Children.Add(forget);
        var reg0 = ThirdParties.Registrable(host);
        var auto = new CheckBox { Content = Loc.T("Sekmesi kapanınca bu siteyi unut"), Margin = new Thickness(0, 12, 0, 0), Foreground = Res("Fg"), IsChecked = _prefs.ClearOnCloseSites.Contains(reg0, StringComparer.OrdinalIgnoreCase) };
        auto.Click += (_, _) =>
        {
            _prefs.ClearOnCloseSites.RemoveAll(s => string.Equals(s, reg0, StringComparison.OrdinalIgnoreCase));
            if (auto.IsChecked == true && _prefs.ClearOnCloseSites.Count < 200) _prefs.ClearOnCloseSites.Add(reg0);
            try { _prefs.Save(); } catch { }
        };
        DockPanel.SetDock(auto, Dock.Bottom);
        root.Children.Add(auto);

        var list = new StackPanel();
        foreach (var g in groups)
        {
            var row = new Border { Background = Res("BgField"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 5) };
            var s = new StackPanel();
            var line = new DockPanel();
            var count = new TextBlock { Text = g.Blocked > 0 ? Loc.Fmt("{0} bağlantı, {1} tanesi durduruldu", g.Requests, g.Blocked) : Loc.Fmt("{0} bağlantı", g.Requests), FontSize = 12, Foreground = g.Blocked > 0 ? Res("Danger") : Res("FgMuted"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(count);
            line.Children.Add(new TextBlock { Text = g.Name, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
            s.Children.Add(line);
            if (g.Domains.Count > 1 || g.Domains[0] != g.Name)
                s.Children.Add(new TextBlock { Text = string.Join(", ", g.Domains), FontSize = 11.5, Foreground = Res("FgDim"), TextTrimming = TextTrimming.CharacterEllipsis });
            row.Child = s;
            list.Children.Add(row);
        }
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        win.Content = root;
        win.ShowDialog();
    }

    /// <summary>Sekme kapanırken: site "kapanınca sil" listesindeyse ve aynı sitenin başka sekmesi yoksa verileri silinir.</summary>
    private void ForgetOnCloseIfListed(BrowserTab tab)
    {
        try
        {
            if (_prefs.ClearOnCloseSites.Count == 0 || tab.View.CoreWebView2 is not { } core) return;
            var host = HostOf(core.Source);
            var reg = ThirdParties.Registrable(host);
            if (host is null || !_prefs.ClearOnCloseSites.Contains(reg, StringComparer.OrdinalIgnoreCase)) return;
            if (_tabs.Any(t => t != tab && t.View.CoreWebView2 is { } c && ThirdParties.Registrable(HostOf(c.Source)) == reg)) return;
            RunBlocking(ForgetSiteAsync(core, host), TimeSpan.FromSeconds(3));
        }
        catch { }
    }

    /// <summary>Sitenin (ve alt alan adlarının) çerezlerini siler; CDP ile yerel depolama, IndexedDB, önbellek vb. temizlenir. Silinen çerez sayısını döner.</summary>
    private async Task<int> ForgetSiteAsync(VetraWebCore core, string host)
    {
        var reg = ThirdParties.Registrable(host);
        var removed = 0;
        if (core.IsMainProfile) CookieKeeper.Trace.UserDeleting(DateTimeOffset.UtcNow);
        try
        {
            foreach (var c in await core.CookieManager.GetCookiesAsync(null))
            {
                var d = c.Domain.TrimStart('.');
                if (ThirdParties.Registrable(d) != reg) continue;
                core.CookieManager.DeleteCookie(c);
                removed++;
            }
        }
        catch { }
        try
        {
            var origin = VaultEntry.OriginOf(core.Source);
            if (origin.Length > 0)
                await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", System.Text.Json.JsonSerializer.Serialize(new { origin, storageTypes = "all" }));
        }
        catch { }
        if (removed > 0) await CookieKeeper.AfterUserClearAsync(); // silinen çerezler kasadan geri gelmesin
        return removed;
    }

    // ---- Site izinleri paneli (bu site için kamera, mikrofon, konum, bildirim)

    private void ShowSitePermissions()
    {
        var origin = VaultEntry.OriginOf(CurrentCore?.Source);
        if (origin is null || Current is not { } tab) return;
        var win = new Window
        {
            Title = Loc.T("Site izinleri"), Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = origin, FontWeight = FontWeights.SemiBold, Foreground = (System.Windows.Media.Brush)FindResource("Fg"), Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(new TextBlock { Text = Loc.T("Buradaki seçim yalnızca bu site için geçerlidir. \"Genel ayar\" derseniz bütün sitelerdeki gibi davranır."), TextWrapping = TextWrapping.Wrap, Foreground = (System.Windows.Media.Brush)FindResource("FgMuted"), Margin = new Thickness(0, 0, 0, 12) });
        foreach (var (kind, label) in new[] { ("camera", "Kamera"), ("microphone", "Mikrofon"), ("geolocation", "Konum"), ("notifications", "Bildirimler"), ("downloads", "Birden fazla indirme"), ("clipboard", "Panoyu okuma"), ("localnetwork", "Ev ağı"), ("loopback", "Bu bilgisayardaki programlar") })
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)FindResource("Fg") });
            var combo = new ComboBox { Width = 160, ItemsSource = new[] { "Genel ayar", "Engelle", "İzin ver" } };
            combo.SelectedIndex = PermissionFor(tab, origin, kind) switch { "block" => 1, "allow" => 2, _ => 0 };
            combo.SelectionChanged += (_, _) =>
            {
                var value = combo.SelectedIndex switch { 1 => "block", 2 => "allow", _ => "ask" };
                if (LeavesNoTrace(tab)) _temporaryPermissions[origin + "|" + kind] = value; // gizli pencerede site adı diske yazılmaz
                else { _prefs.SetPermission(origin + "|" + kind, value); try { _prefs.Save(); } catch { } }
                SyncOpenPages();
            };
            Grid.SetColumn(combo, 1); row.Children.Add(combo);
            panel.Children.Add(row);
        }
        panel.Children.Add(new TextBlock { Text = Loc.T("Değişiklik, sayfa bir sonraki izin istediğinde geçerli olur."), Foreground = (System.Windows.Media.Brush)FindResource("FgDim"), FontSize = 12, Margin = new Thickness(0, 10, 0, 0) });
        win.Content = panel;
        win.ShowDialog();
    }

    // ---- Ses çalan sekmeler (modern medya kontrol kartı)

    private void Media_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(MediaBtn)) return;
        ShowMediaTabs();
    }

    /// <summary>Araç çubuğundaki hoparlör düğmesi yalnızca ses çalan (ya da susturulmuş) bir sekme varken görünür.</summary>
    private void UpdateMediaButton()
        => MediaBtn.Visibility = _tabs.Any(t => t.IsAudible || t.IsMuted) && !_fullscreen ? Visibility.Visible : Visibility.Collapsed;

    private void ShowMediaTabs()
    {
        var list = _tabs.Where(t => t.IsAudible || t.IsMuted).ToList();
        if (list.Count == 0) return;
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);

        PopupWindow? popup = null;
        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        root.Children.Add(new TextBlock
        {
            Text = Loc.T("Ses çalan sekmeler"),
            FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), Margin = new Thickness(0, 0, 0, 12),
        });

        var cards = new StackPanel();
        foreach (var tab in list)
        {
            var t = tab;
            var url = t.TopLevelUrl ?? t.View.CoreWebView2?.Source ?? "";
            var host = HostOf(url) ?? "";
            if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
            var title = string.IsNullOrWhiteSpace(t.Title) ? Loc.T("(başlıksız)") : t.Title;

            var card = new Border
            {
                Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8),
            };
            var box = new StackPanel();

            var top = new Grid { Cursor = Cursors.Hand };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var av = SiteAvatar.Create(url, title, 30);
            av.Margin = new Thickness(0, 0, 10, 0);
            top.Children.Add(av);
            var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(txt, 1);
            txt.Children.Add(new TextBlock { Text = title, Foreground = Res("Fg"), FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (host.Length > 0) txt.Children.Add(new TextBlock { Text = host, Foreground = Res("FgMuted"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
            top.Children.Add(txt);
            top.MouseLeftButtonUp += (_, _) => { TabList.SelectedItem = t; popup?.CloseOnce(); };
            box.Children.Add(top);

            var controls = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            Button CtrlBtn(string text, Func<Task> act)
            {
                var b = new Button { Content = Loc.T(text), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 6, 4), FontSize = 12 };
                b.Click += async (_, _) => await act();
                controls.Children.Add(b);
                return b;
            }
            CtrlBtn("10 saniye geri", async () => { try { if (t.View.CoreWebView2 is { } c) await c.ExecuteScriptAsync("document.querySelectorAll('video,audio').forEach(m=>{try{m.currentTime=Math.max(0,m.currentTime-10)}catch(e){}})"); } catch { } });
            var playPause = CtrlBtn(t.IsAudible ? "Duraklat" : "Oynat", () => Task.CompletedTask);
            playPause.Click += async (_, _) =>
            {
                try
                {
                    if (t.View.CoreWebView2 is not { } c) return;
                    var res = await c.ExecuteScriptAsync("(function(){var m=[...document.querySelectorAll('video,audio')].find(x=>!x.paused)||document.querySelector('video,audio');if(!m)return '';if(m.paused){m.play();return 'playing'}else{m.pause();return 'paused'}})()");
                    if (res.Contains("playing")) playPause.Content = Loc.T("Duraklat");
                    else if (res.Contains("paused")) playPause.Content = Loc.T("Oynat");
                }
                catch { }
            };
            CtrlBtn("10 saniye ileri", async () => { try { if (t.View.CoreWebView2 is { } c) await c.ExecuteScriptAsync("document.querySelectorAll('video,audio').forEach(m=>{try{m.currentTime=m.currentTime+10}catch(e){}})"); } catch { } });
            CtrlBtn("Küçük pencere", async () => { try { if (t.View.CoreWebView2 is { } c) await c.ExecuteScriptAsync("window.__vetraPip&&window.__vetraPip()"); } catch { } });
            var mute = CtrlBtn(t.IsMuted ? "Sesi aç" : "Sustur", () => Task.CompletedTask);
            mute.Click += (_, _) =>
            {
                if (t.View.CoreWebView2 is not { } c) return;
                c.IsMuted = !c.IsMuted;
                mute.Content = Loc.T(c.IsMuted ? "Sesi aç" : "Sustur");
            };

            box.Children.Add(controls);
            card.Child = box;
            cards.Children.Add(card);
        }
        root.Children.Add(new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = cards });

        popup = new PopupWindow(this, MediaBtn.IsVisible ? MediaBtn : MenuBtn, root, 360);
        _ = popup.ShowAsync();
    }

    // ---- Başka tarayıcıdan yer imi ve geçmiş alma (şifrelere ve çerezlere dokunulmaz)

    private async void ImportBrowserBookmarks()
    {
        var profiles = BrowserImporter.DetectProfiles();
        if (profiles.Count == 0)
        {
            ShowToast("Bu bilgisayarda yer imi alınabilecek başka bir tarayıcı bulunamadı.");
            return;
        }

        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        var win = new Window
        {
            Title = Loc.T("Başka tarayıcıdan al"),
            Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };

        var root = new StackPanel { Margin = new Thickness(24) };
        root.Children.Add(new TextBlock { Text = Loc.T("Başka tarayıcıdan al"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        root.Children.Add(new TextBlock
        {
            Text = Loc.T("Neyi, hangi tarayıcıdan alacağınızı seçin. Her şey bu bilgisayarda kalır; şifreleriniz ve girişleriniz alınmaz."),
            Foreground = Res("FgMuted"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 14),
        });

        CheckBox What(string text, bool on) => new() { IsChecked = on, Margin = new Thickness(0, 0, 22, 0), Foreground = Res("Fg"), Content = Loc.T(text) };
        var wantBookmarks = What("Yer imleri", true);
        var wantHistory = What("Geçmiş", false); // özel bilgi: kullanıcı isterse alınır
        var what = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        what.Children.Add(wantBookmarks);
        what.Children.Add(wantHistory);
        root.Children.Add(what);

        var checks = new List<(CheckBox Box, DetectedBrowserProfile Profile)>();
        var list = new StackPanel();
        foreach (var p in profiles)
        {
            var cb = new CheckBox
            {
                IsChecked = true,
                Margin = new Thickness(0, 0, 0, 8),
                Foreground = Res("Fg"),
                Content = p.BookmarkCount is { } n ? Loc.Fmt("{0} ({1}) — {2} yer imi", p.Browser, p.ProfileName, n) : $"{p.Browser} ({p.ProfileName})",
            };
            checks.Add((cb, p));
            list.Children.Add(cb);
        }
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = Loc.T("İptal"), IsCancel = true, Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 0, 8, 0) };
        var importBtn = new Button { Content = Loc.T("Al"), Style = (Style)FindResource("PrimaryButton"), IsDefault = true, Padding = new Thickness(18, 7, 18, 7) };
        var selected = new List<DetectedBrowserProfile>();
        importBtn.Click += (_, _) =>
        {
            selected = checks.Where(c => c.Box.IsChecked == true).Select(c => c.Profile).ToList();
            win.DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(importBtn);
        root.Children.Add(buttons);
        win.Content = root;

        if (win.ShowDialog() != true || selected.Count == 0) return;

        bool bookmarks = wantBookmarks.IsChecked == true, history = wantHistory.IsChecked == true;
        if (!bookmarks && !history) return;
        ShowToast("Alınıyor…");
        var items = new List<BookmarkHtml.Item>();
        var visits = new List<PageEntry>();
        var failed = new List<string>();
        await Task.Run(() => // büyük profillerde arayüz donmasın
        {
            foreach (var prof in selected)
            {
                try
                {
                    if (bookmarks) items.AddRange(BrowserImporter.ReadBookmarks(prof));
                    if (history) visits.AddRange(BrowserImporter.ReadHistory(prof));
                }
                catch { failed.Add(prof.Browser); }
            }
        });
        var parts = new List<string>();
        if (bookmarks) parts.Add(Loc.Fmt("{0} yer imi eklendi.", _bookmarks.Import(items).Item1));
        if (history) parts.Add(Loc.Fmt("{0} geçmiş kaydı eklendi.", _history.Import(visits)));
        if (failed.Count > 0) parts.Add(Loc.Fmt("Okunamayan: {0}. O tarayıcıyı kapatıp yeniden deneyin.", string.Join(", ", failed.Distinct())));
        ShowToast(string.Join(" ", parts));
        UpdateStar();
    }

    // ---- HTML içe / dışa aktarma (Chrome, Edge, Brave, Firefox "yer imlerini dışa aktar" dosyası)

    private void ImportBookmarksHtml()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = Loc.T("Yer imleri dosyası seç"), Filter = "Yer imi dosyası (*.html;*.htm)|*.html;*.htm" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dlg.FileName).Length > 64 * 1024 * 1024) { ShowToast("Dosya çok büyük."); return; }
            var items = BookmarkHtml.Parse(File.ReadAllText(dlg.FileName));
            var (added, skipped) = _bookmarks.Import(items);
            ShowToast(items.Count == 0 ? "Bu dosyada yer imi bulunamadı." : Loc.Fmt("{0} yer imi eklendi", added) + (skipped > 0 ? Loc.Fmt(", {0} tanesi zaten vardı.", skipped) : "."));
            UpdateStar();
        }
        catch (Exception ex) { ShowToast("Alınamadı: " + ex.Message); }
    }

    private void ExportBookmarksHtml()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Title = Loc.T("Yer imlerini dosyaya kaydet"), Filter = "Yer imi dosyası (*.html)|*.html", FileName = "vetra-yer-imleri.html" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, BookmarkHtml.Write(_bookmarks.Items), new System.Text.UTF8Encoding(false));
            ShowToast("Yer imleri kaydedildi.");
        }
        catch (Exception ex) { ShowToast("Kaydedilemedi: " + ex.Message); }
    }
}
