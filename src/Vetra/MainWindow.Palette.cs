using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vetra;

/// <summary>Komut paleti (Ctrl+K): komutlar, açık sekmeler, yer imleri ve geçmiş tek kutuda aranır.</summary>
public partial class MainWindow
{
    private sealed record PaletteItem(string Label, string Hint, Action Run);

    private Window? _palette;

    private List<PaletteItem> PaletteItems(string query)
    {
        var items = new List<PaletteItem>();
        void Cmd(string label, string hint, Action a, bool translate = true)
            => items.Add(new PaletteItem(translate ? Loc.T(label) : label, translate && hint.Length > 0 ? Loc.T(hint) : hint, a));
        bool web = IsWebAddress(CurrentCore?.Source);

        Cmd("Yeni sekme", "Ctrl+T", () => HandleShortcut("newtab"));
        Cmd("Yeni pencere", "Ctrl+N", () => HandleShortcut("newwindow"));
        Cmd("Gizli pencere aç", "Ctrl+Shift+N", () => HandleShortcut("privatewindow"));
        if (!_isPrivate) foreach (var cn in _prefs.Containers.ToList()) { var c = cn; Cmd(Loc.T("Ayrı hesap: ") + c, Loc.T("kendi girişleriyle açılır"), () => _ = AddTabAsync(null, container: c), translate: false); }
        if (!_isPrivate) Cmd("İz bırakmayan yeni sekme", "ayrı profil", () => _ = AddTabAsync(null, disposable: true));
        Cmd("Kapatılan sekmeyi yeniden aç", "Ctrl+Shift+T", () => HandleShortcut("reopentab"));
        Cmd("Ayarlar", "Ctrl+,", () => HandleShortcut("settings"));
        Cmd("Geçmiş", "Ctrl+H", () => HandleShortcut("history"));
        Cmd("Yer imleri", "Ctrl+Shift+O", () => HandleShortcut("bookmarks"));
        Cmd("Okuma listesi", "", ShowReadingList);
        Cmd(_prefs.ShowBookmarksBar ? "Yer imleri çubuğunu gizle" : "Yer imleri çubuğunu göster", "Ctrl+Shift+B", ToggleBookmarksBar);
        Cmd(_prefs.VerticalTabs ? "Sekmeleri üstte göster" : "Sekmeleri solda göster", "", ToggleVerticalTabs);
        Cmd("Hızlı notlar (kenar çubuğu)", "", () => HandleShortcut("sidenotes"));
        Cmd(_prefs.ShowSideRail ? "Sağ kenar çubuğunu gizle" : "Sağ kenar çubuğunu göster", "", () => HandleShortcut("togglesiderail"));
        foreach (var ws in _prefs.Workspaces.ToList())
        {
            var w = ws;
            Cmd(Loc.T("Çalışma alanı: ") + WorkspaceDisplayName(w), w.Id == ActiveWorkspaceId ? Loc.T("etkin") : "", () => SwitchWorkspace(w.Id), translate: false);
        }
        Cmd("Güncellemeleri denetle", "", () => _ = CheckForUpdatesAsync());
        if (Current is { Page: null }) Cmd(Current.SplitPartner is not null ? "Yan yana göstermeyi bitir" : "İki sekmeyi yan yana göster", "", () => _ = ToggleSplitAsync());
        Cmd("İndirmeler", "Ctrl+J", () => HandleShortcut("downloads"));
        if (_prefs.UsePasswords) Cmd("Şifreleri aç", "", () => _ = ShowVaultAsync());
        if (AppState.Vault.IsUnlocked) Cmd("Şifreleri kilitle", "", () => { AppState.Vault.Lock(); ShowToast("Şifreler kilitlendi."); });
        Cmd("Çerez ve site verilerini temizle…", "Ctrl+Shift+Del", () => HandleShortcut("cleardata"));
        Cmd("Tam ekran", "F11", () => HandleShortcut("fullscreen"));
        Cmd("Yakınlaştır", "Ctrl +", () => HandleShortcut("zoomin"));
        Cmd("Uzaklaştır", "Ctrl −", () => HandleShortcut("zoomout"));
        Cmd("Yakınlaştırmayı sıfırla", "Ctrl 0", () => HandleShortcut("zoomreset"));
        Cmd("Vetra'nın kendi bağlantıları", "", () => OpenSettingsPage(11));
        Cmd("Kendi kodlarınız…", "", ShowUserscriptsDialog);
        Cmd("Klavye kısayolları…", "", ShowShortcutsDialog);
        if (web)
        {
            Cmd("Sayfada bul", "Ctrl+F", () => HandleShortcut("find"));
            Cmd("Yazdır", "Ctrl+P", () => HandleShortcut("print"));
            Cmd("PDF olarak kaydet", "", () => HandleShortcut("savepdf"));
            Cmd("Sayfayı kaydet", "Ctrl+S", () => HandleShortcut("savepage"));
            Cmd("Sayfanın kodunu göster", "Ctrl+U", () => HandleShortcut("viewsource"));
            Cmd("Ekran görüntüsü al", "", () => HandleShortcut("screenshot"));
            Cmd("Tam sayfa ekran görüntüsü al", "", () => _ = SaveFullPageScreenshotAsync());
            Cmd("Sayfadan bir şeyi gizle", "", () => _ = StartElementPickerAsync());
            if (HasZappedRulesFor(HostOf(CurrentCore?.Source)))
                Cmd("Bu sitede gizlediklerimi geri getir", "", ResetZappedForCurrentSite);
            Cmd("Bu sayfayı yer imi yap / kaldır", "Ctrl+D", () => HandleShortcut("bookmark"));
            Cmd("Bu sayfa nerelere bağlandı", "", ShowXray);
            Cmd("Bu sitenin izinleri", "", ShowSitePermissions);
            Cmd("Bu sitenin kayıtları (çerezler)", "", () => _ = ShowSiteCookiesAsync());
            Cmd("Reklam engellemeyi aç / kapat", "", ToggleAdBlock);
            Cmd("Okuma modu", "", () => _ = OpenReaderAsync());
            Cmd(_prefs.IsForceDarkFor(HostOf(CurrentCore?.Source)) ? "Bu siteyi koyu göstermeyi bırak" : "Bu siteyi koyu göster", "", ToggleForceDarkCurrentSite);
            Cmd("Bu sayfanın QR kodu", "", () => _ = ShowQrPopupAsync(AddrQrBtn.IsVisible ? (FrameworkElement)AddrQrBtn : MenuBtn));
            Cmd("Okuma listesine ekle (internetsiz de okunur)", "", () => _ = AddToReadingListAsync());
            Cmd("Formu bilgilerimle doldur", "", () => _ = FillProfileAsync());
            if (!_isPrivate) Cmd("Bu siteyi uygulama olarak kur…", "", InstallAsApp);
            Cmd("Adresi kopyala", "Ctrl+Shift+C", () => HandleShortcut("copyurl"));
        }

        var result = Fuzzy.Rank(items, query, i => i.Label, 8);
        if (query.Trim().Length == 0) return result;

        foreach (var tab in Fuzzy.Rank(_tabs.Where(t => t.Page is null), query, t => t.Title + " " + (t.View.CoreWebView2?.Source ?? ""), 4))
        {
            var t = tab;
            result.Add(new PaletteItem(Loc.T("Sekme: ") + (string.IsNullOrWhiteSpace(t.Title) ? Loc.T("(başlıksız)") : t.Title), Loc.T("sekmeye git"), () => TabList.SelectedItem = t));
        }
        foreach (var b in Fuzzy.Rank(_bookmarks.Items, query, b => b.Title + " " + b.Url, 4))
        {
            var url = b.Url;
            result.Add(new PaletteItem(Loc.T("Yer imi: ") + b.Title, url, () => OpenBookmark(url, false)));
        }
        if (!_isPrivate)
            foreach (var h in Fuzzy.Rank(_history.Items.Take(1500), query, h => h.Title + " " + h.Url, 4))
            {
                var url = h.Url;
                result.Add(new PaletteItem(Loc.T("Geçmiş: ") + h.Title, url, () => OpenBookmark(url, false)));
            }
        return result;
    }

    private void ShowPalette()
    {
        if (_palette is not null) { _palette.Close(); return; }
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        var box = new TextBox { FontSize = 16, Padding = new Thickness(12, 10, 12, 10) };
        var list = new ListBox { MaxHeight = 360, Margin = new Thickness(0, 8, 0, 0), BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent };
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.T("Ne yapmak istiyorsunuz?"));
        var panel = new StackPanel { Margin = new Thickness(14) };
        panel.Children.Add(box); panel.Children.Add(list);
        var frame = new Border
        {
            Background = Res("BgRaised"),
            BorderBrush = Res("Border"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = panel,
        };

        var win = new Window
        {
            Width = 580, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Owner = this, AllowsTransparency = true, Background = System.Windows.Media.Brushes.Transparent, Content = frame, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        var origin = new Point(Left, Top);
        if (PresentationSource.FromVisual(this) is { CompositionTarget: { } ct })
        {
            var screenTopLeft = PointToScreen(new Point(0, 0));
            origin = ct.TransformFromDevice.Transform(screenTopLeft);
        }
        win.Left = origin.X + (ActualWidth - 580) / 2;
        win.Top = origin.Y + 110;

        void Refresh()
        {
            list.Items.Clear();
            foreach (var it in PaletteItems(box.Text))
            {
                var row = new DockPanel { LastChildFill = true, Margin = new Thickness(2, 3, 2, 3) };
                var hint = new TextBlock { Text = it.Hint, Foreground = Res("FgDim"), FontSize = 12, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis };
                DockPanel.SetDock(hint, Dock.Right);
                row.Children.Add(hint);
                row.Children.Add(new TextBlock { Text = it.Label, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
                list.Items.Add(new ListBoxItem { Content = row, Tag = it });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        var closing = false;
        void ClosePalette()
        {
            if (closing) return;
            closing = true;
            var wasActive = win.IsActive;
            NativeScreen.BringOwnerToFrontBeforeClose(win, this, forceFocusToOwner: wasActive);
            try { win.Close(); } catch { }
            NativeScreen.EnsureOwnerStillInFrontAfterClose(this, hadOtherVetraPopup: false);
        }
        void Run()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: PaletteItem it }) return;
            ClosePalette();
            Dispatcher.BeginInvoke(it.Run, System.Windows.Threading.DispatcherPriority.Background);
        }
        box.TextChanged += (_, _) => Refresh();
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { ClosePalette(); e.Handled = true; }
            else if (e.Key == Key.Enter) { Run(); e.Handled = true; }
            else if (e.Key is Key.Down or Key.Up && list.Items.Count > 0)
            {
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, list.Items.Count - 1);
                list.ScrollIntoView(list.SelectedItem);
                e.Handled = true;
            }
        };
        list.PreviewMouseLeftButtonUp += (_, _) => Run();
        win.Deactivated += (_, _) =>
        {
            if (_palette != win || closing) return;
            win.Opacity = 0;
            win.IsHitTestVisible = false;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, ClosePalette);
        };
        win.Closed += (_, _) => { _palette = null; };
        _palette = win;
        Refresh();
        win.Loaded += (_, _) => box.Focus();
        win.Show();
    }
}
