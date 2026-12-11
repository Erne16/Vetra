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
    // ---------------------------------------------------------------- Sekme yönetimi

    private async Task AddTabAsync(string? url, bool disposable = false, string? container = null, string? sharedProfile = null)
    {
        // Sayfa çizilene kadar WebView2 beyaz görünür: arka planı temanın rengine boyanır, yeni sekmede flaş olmaz.
        var view = new WebView2 { Visibility = Visibility.Collapsed, DefaultBackgroundColor = ThemeBackground() };
        var tab = new BrowserTab(view) { IsDisposable = disposable, ContainerName = container };
        Grid.SetColumnSpan(view, 3); // 3 sütunlu kapsayıcı (bölünmüş ekran için); bölünmemişken tüm genişliği kaplar
        ContentHost.Children.Add(view);
        _tabs.Add(tab);
        TabList.SelectedItem = tab;
        AnimateNewTab(tab);

        // Gizli pencerede ve çerez kasasında profil yalnızca bellekte tutulur (diske çerez yazılmaz).
        if (_isPrivate || disposable || container is not null || AppState.CookieSessionFolder is not null)
        {
            var options = _env!.CreateCoreWebView2ControllerOptions();
            // Konteyner: çerez kasası kapalıyken kalıcı (diskte, kendi profilinde); kasa açıkken kasa kuralı geçerli: bellekte, kapanınca silinir.
            options.IsInPrivateModeEnabled = _isPrivate || disposable || AppState.CookieSessionFolder is not null;
            if (container is not null) options.ProfileName = ContainerProfileName(container);
            if (disposable) options.ProfileName = tab.DisposableProfile = sharedProfile ?? "tek" + Guid.NewGuid().ToString("N")[..16]; // her sekmeye ayrı profil: çerez/depolama paylaşılmaz
            await view.EnsureCoreWebView2Async(_env, options);
        }
        else
        {
            await view.EnsureCoreWebView2Async(_env);
        }
        await ConfigureTabAsync(tab);
        HookSplitFocus(tab);

        if (url is null)
        {
            ShowStartPage(tab);
            AddressBox.Focus();
        }
        else
        {
            view.CoreWebView2.Navigate(url);
        }
        RefreshChrome(forceAddress: true);
    }

    private void ShowStartPage(BrowserTab tab)
    {
        if (tab.View.CoreWebView2 is not { } core) return;
        tab.IsStartPage = true;
        tab.StartToken = Guid.NewGuid().ToString("N");
        var topSites = TopSites();
        core.NavigateToString(StartPage.Build(tab.StartToken, SearchEngines.NameFor(_prefs), topSites, AppState.TotalBlocked, _prefs));
        if (!_isPrivate) _ = FetchMissingIconsAsync(topSites);
    }

    /// <summary>Simgesi olmayan kutucukların büyük simgesi sitenin kendisinden indirilir; gelince ana sayfalar yenilenir.</summary>
    private async Task FetchMissingIconsAsync(IReadOnlyList<(string Title, string Url)> topSites)
    {
        var urls = _prefs.StartShortcuts.Select(s => s.Url).Concat(topSites.Select(t => t.Url))
            .Where(u => !SiteIcons.Has(u)).Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
        if (urls.Count == 0) return;
        var results = await Task.WhenAll(urls.Select(u => SiteIcons.FetchAsync(u, userInitiated: false))); // kendiliğinden: sessizlik modunda atlanır
        if (!results.Any(ok => ok)) return;
        foreach (var tab in _tabs.Where(t => t.IsStartPage && t.View.CoreWebView2 is { } c && !IsWebAddress(c.Source)))
            ShowStartPage(tab);
    }

    /// <summary>Başlangıç sayfasındaki kısayollar: yerel geçmişte en çok gezilen siteler. Gizli pencerede gösterilmez.</summary>
    private IReadOnlyList<(string Title, string Url)> TopSites()
    {
        if (_isPrivate) return Array.Empty<(string, string)>();
        return _history.Items
            .Select(h => HostOf(h.Url))
            .Where(h => h is not null)
            .GroupBy(h => h!)
            .OrderByDescending(g => g.Count())
            .Take(8)
            .Select(g => (Title: g.Key.StartsWith("www.", StringComparison.Ordinal) ? g.Key[4..] : g.Key, Url: "https://" + g.Key + "/"))
            .ToList();
    }

    private async Task ConfigureTabAsync(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2;

        // Gizlilik: tarayıcı kendi başına parola/form verisi kaydetmesin.
        // Site bilgisi paneli sertifikayı DevTools'tan okur; bunun için ağ izlemesi açık olmalı (WebView2 yalnızca açıkken görülen isteklerin sertifikasını verir).
        try { await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}"); } catch { }
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;

        // Her sekmenin kendine özel gizli bir anahtarı var: sayfa betikleri bunu bilmediği için
        // tarayıcıya sahte komut (yeni sekme, sekme kapatma vb.) gönderemez.
        await core.AddScriptToExecuteOnDocumentCreatedAsync(KeyScript.Replace("__T__", tab.Token));
        await core.AddScriptToExecuteOnDocumentCreatedAsync(VaultScript.Replace("__T__", tab.Token));
        if (_prefs.PipButton) await core.AddScriptToExecuteOnDocumentCreatedAsync(PipScript);
        if (_prefs.AttentionShield) await core.AddScriptToExecuteOnDocumentCreatedAsync(AttentionScript());
        core.WebMessageReceived += (_, e) =>
        {
            if (tab != Current) return; // arka plandaki sekme kısayol tetikleyemez
            string message;
            try { message = e.TryGetWebMessageAsString(); } catch { return; }
            var sep = message.IndexOf('|');
            if (sep < 0) return;
            var token = message[..sep];
            var isStartPageMsg = tab.IsStartPage && !IsWebAddress(core.Source) && token == tab.StartToken;
            if (!isStartPageMsg && token != tab.Token) return;
            // Komut, WebView2'nin olay geri çağrısının dışında çalışsın: ayarlar/geçmiş gibi pencereler
            // modal açılır ve geri çağrının içinde beklemek web motorunun olay akışını tıkardı.
            var body = message[(sep + 1)..];
            Dispatcher.BeginInvoke(() => HandleMessage(body, isStartPageMsg));
        };

        core.DocumentTitleChanged += (_, _) =>
        {
            tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? "Yeni sekme" : core.DocumentTitle;
            if (!_isPrivate && !tab.NoTrace && IsWebAddress(core.Source)) _history.UpdateTitle(core.Source, core.DocumentTitle);
            if (tab == Current) UpdateWindowTitle();
        };
        core.SourceChanged += (_, _) =>
        {
            ApplySiteZoom(tab, core); // site için kaydedilmiş yakınlaştırma varsa uygulanır
            if (tab != Current) return;
            UpdateAddress(force: false);
            UpdateStar();
        };
        tab.View.ZoomFactorChanged += (_, _) => OnZoomChanged(tab, core);
        core.HistoryChanged += (_, _) => { if (tab == Current) UpdateNavButtons(); };
        core.FaviconChanged += async (_, _) =>
        {
            try
            {
                if (string.IsNullOrEmpty(core.FaviconUri)) { tab.Favicon = null; return; }
                using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (!_isPrivate && stream is not null && IsWebAddress(core.Source))
                {
                    // Ana sayfa kutucukları için simge saklanır (gizli pencerede saklanmaz).
                    using var copy = new MemoryStream();
                    await stream.CopyToAsync(copy);
                    SiteIcons.SaveFromBrowser(core.Source, copy.ToArray());
                    copy.Position = 0;
                    tab.Favicon = LoadImage(copy);
                }
                else tab.Favicon = LoadImage(stream);
            }
            catch
            {
                tab.Favicon = null; // simge alınamadıysa küre simgesi kalsın
            }
        };
        core.NavigationCompleted += (_, e) =>
        {
            // Adres temizleme/HTTPS yükseltme için iptal edilip yeniden başlatılan gezinmede çubuk kesintisiz sürsün.
            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled && tab.PendingRedirect) tab.PendingRedirect = false;
            else tab.IsLoading = false;
            if (tab == Current) UpdateLoadingUi();

            if (DebugTrace.Enabled && tab.NavStartTicks != 0)
                DebugTrace.Write($"nav host={HostOf(tab.TopLevelUrl)} ms={System.Diagnostics.Stopwatch.GetElapsedTime(tab.NavStartTicks).TotalMilliseconds:F0} ok={e.IsSuccess} requests={tab.TotalRequests} blocked={tab.BlockedCount}");
            if (e.IsSuccess)
            {
                tab.UpgradeTarget = null;
                tab.UpgradeOriginal = null;
                if (!_isPrivate && !tab.NoTrace && IsWebAddress(core.Source)) _history.Add(core.Source, core.DocumentTitle);
            }
            else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled &&
                     tab.UpgradeTarget is not null && tab.UpgradeOriginal is { } original)
            {
                // HTTPS'ye yükseltilen gezinme başarısız oldu: kullanıcıya açıkça sor.
                tab.UpgradeTarget = null;
                tab.UpgradeOriginal = null;
                Dispatcher.BeginInvoke(() => ShowHttpsFallback(tab, original));
            }
            if (tab == Current)
            {
                UpdateNavButtons();
                UpdateShield(); // sayfa yüklenince toplam istek sayısı da güncellensin
                if (e.IsSuccess && _pending is not null && _pendingNavigated) ShowPendingBar();
                else if (e.IsSuccess) _ = OfferTranslationAsync(tab, core);
            }
        };

        ApplyTrackingPrevention(core);
        // Yalnızca reklam/izleyici barındırabilecek istek türleri süzülür; video akışı (Media), yazı tipi, WebSocket gibi
        // ağır ve zararsız trafik arayüz iş parçacığını yormasın diye dışarıda bırakılır.
        foreach (var context in FilteredContexts)
            core.AddWebResourceRequestedFilter("*", context, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) => OnResourceRequested(tab, e);
        core.NavigationStarting += (_, e) => OnNavigationStarting(tab, core, e);
        // Sayfadaki video/oyun tam ekrana geçince pencere de tam ekran olur (sekme şeridi ve araç çubuğu gizlenir).
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (tab != Current) return;
            _htmlFullscreen = core.ContainsFullScreenElement;
            SetFullscreen(_htmlFullscreen);
        };
        core.DownloadStarting += (_, e) =>
        {
            tab.IsLoading = false; // indirmeye dönen gezinmede yüklenme çubuğu takılı kalmasın
            if (tab == Current) UpdateLoadingUi();
            OnDownloadStarting(e);
        };
        core.ContentLoading += (_, e) => ApplyCosmeticFilter(tab, core, e);
        core.ContextMenuRequested += (_, e) => { AddTranslateMenuItems(core, e); AddLinkMenuItems(e); };
        // Mağazadaki "Chrome'a ekle" düğmesi WebView2'de çalışmaz: uzantı sayfasında Vetra kendi "ekle" çubuğunu gösterir.
        core.SourceChanged += (_, _) => { if (tab == Current) OfferStoreInstall(core); };
        core.IsDocumentPlayingAudioChanged += (_, _) => { tab.IsAudible = core.IsDocumentPlayingAudio; UpdateMediaButton(); };
        core.IsMutedChanged += (_, _) => { tab.IsMuted = core.IsMuted; UpdateMediaButton(); };
        try
        {
            core.Find.MatchCountChanged += (_, _) => { if (tab == Current) UpdateFindCount(); };
            core.Find.ActiveMatchIndexChanged += (_, _) => { if (tab == Current) UpdateFindCount(); };
        }
        catch { /* eski WebView2 çalışma zamanı: sayfada bul desteklenmez */ }
        core.ProcessFailed += (_, e) => Dispatcher.BeginInvoke(() => OnProcessFailed(core, e));

        // Site izinleri (Ayarlar > Site izinleri): "engelle" ve "izin ver" sormadan uygulanır, "sor" WebView2'nin kendi istemine kalır.
        core.PermissionRequested += (_, e) =>
        {
            var key = e.PermissionKind switch
            {
                CoreWebView2PermissionKind.Camera => "camera",
                CoreWebView2PermissionKind.Microphone => "microphone",
                CoreWebView2PermissionKind.Geolocation => "geolocation",
                CoreWebView2PermissionKind.Notifications => "notifications",
                _ => null,
            };
            if (key is null) return;
            // Önce o siteye özel istisna ("origin|tür"), yoksa genel ayar.
            var origin = VaultEntry.OriginOf(e.Uri);
            var site = origin is null ? "ask" : _prefs.GetPermission(origin + "|" + key);
            switch (site != "ask" ? site : _prefs.GetPermission(key))
            {
                case "block": e.State = CoreWebView2PermissionState.Deny; break;
                case "allow": e.State = CoreWebView2PermissionState.Allow; break;
            }
        };

        // target=_blank ve window.open: yeni sekmede aç.
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            // Tek kullanımlık / konteyner sekmesinden açılan pencere aynı profili paylaşır (ör. giriş açılır pencereleri çalışsın, veri sızmasın).
            _ = AddTabAsync(e.Uri, tab.IsDisposable, tab.ContainerName, tab.DisposableProfile);
        };
    }

    private void CloseTab(BrowserTab tab)
    {
        var index = _tabs.IndexOf(tab);
        if (index < 0) return;

        var wasCurrent = tab == Current;
        if (wasCurrent)
        {
            CloseSuggestions();
            HideFillPopup();
            _pending = null;
            _pendingTimer?.Stop();
        }
        else if (_pending is not null && tab.View.CoreWebView2 is { } closedCore && VaultEntry.OriginOf(closedCore.Source) == _pending.Origin)
        {
            _pending = null;
            _pendingTimer?.Stop();
        }
        ForgetOnCloseIfListed(tab);
        RememberClosedTab(tab);
        Dispatcher.BeginInvoke(UpdateMediaButton, System.Windows.Threading.DispatcherPriority.Background);
        if (tab.SplitPartner is { } sp) { sp.SplitPartner = null; tab.SplitPartner = null; }
        _tabs.Remove(tab);
        ContentHost.Children.Remove(tab.View);
        if (tab.Page is not null) { ContentHost.Children.Remove(tab.Page); ApplySettingsEffects(); }
        // Tek kullanımlık sekmenin profili kapanınca silinir (çerez, depolama, önbellek). WebView2, Delete'in denetim
        // kapatılmadan ÖNCE çağrılmasını ister (sonra çağrılırsa hata verir); silme, denetim kapanınca yapılır.
        try { if (tab.IsDisposable) tab.View.CoreWebView2?.Profile.Delete(); } catch { }
        tab.View.Dispose();

        if (_tabs.Count == 0)
        {
            Close();
            return;
        }
        if (wasCurrent)
        {
            TabList.SelectedItem = _tabs[Math.Min(index, _tabs.Count - 1)];
        }
    }

    private void VTabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VTabList.SelectedItem is BrowserTab t && TabList.SelectedItem != t) TabList.SelectedItem = t;
    }

    private void ApplyVerticalTabs()
    {
        var on = _prefs.VerticalTabs && !_fullscreen;
        VTabPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        TabList.Visibility = _prefs.VerticalTabs ? Visibility.Collapsed : Visibility.Visible;
        if (VTabList.ItemsSource is null) VTabList.ItemsSource = _tabs;
        if (on) VTabList.SelectedItem = TabList.SelectedItem;
    }

    private void ToggleVerticalTabs()
    {
        _prefs.VerticalTabs = !_prefs.VerticalTabs;
        try { _prefs.Save(); } catch { }
        ApplyVerticalTabs();
    }

    private void TabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VTabList.SelectedItem != TabList.SelectedItem) VTabList.SelectedItem = TabList.SelectedItem;
        foreach (var tab in _tabs)
        {
            var shown = tab == Current || (Current?.SplitPartner == tab && tab.Page is null);
            if (tab.Page is not null)
            {
                var wasHidden = tab.Page.Visibility != Visibility.Visible;
                tab.Page.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                if (shown && wasHidden) Anim.FadeIn(tab.Page, 10, 200);
            }
            else tab.View.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }
        ApplySplitLayout();
        if (e.RemovedItems.OfType<BrowserTab>().Any(t => t.InternalKey == "ayarlar")) ApplySettingsEffects();
        foreach (var gone in e.RemovedItems.OfType<BrowserTab>())
        {
            gone.LastActiveUtc = DateTime.UtcNow;
            // Arka plandaki sekme daha az bellek kullanmaya çalışır (bölünmüş ekranda görünen eş hariç).
            if (gone.View.CoreWebView2 is { } bg && Current?.SplitPartner != gone) { try { bg.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; } catch { } }
        }
        if (Current is { } active && active.View.CoreWebView2 is { } fg)
        {
            try
            {
                fg.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
                if (active.IsSleeping) { fg.Resume(); active.IsSleeping = false; }
            }
            catch { }
        }
        RefreshChrome(forceAddress: true);

        HideInfoBar();
        HideFindBar();
        CloseSuggestions();
        HideFillPopup();
        _pending = null; // bekleyen şifre başka sekmeye taşınmasın

        // Sekme değişince (ya da biri kapanınca) odak sayfaya geçsin; yoksa klavye kısayolları sessizce durur.
        Dispatcher.BeginInvoke(() => { if (Current is { Page: { } page }) page.Focus(); else Current?.View.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private System.Drawing.Color ThemeBackground()
    {
        var c = FindResource("BgFrame") is System.Windows.Media.SolidColorBrush b ? b.Color : System.Windows.Media.Color.FromRgb(0x17, 0x18, 0x1C);
        return System.Drawing.Color.FromArgb(255, c.R, c.G, c.B);
    }

    /// <summary>Yeni sekme başlığı küçükten büyüyerek belirir.</summary>
    private void AnimateNewTab(BrowserTab tab)
    {
        if (!Anim.On) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (TabList.ItemContainerGenerator.ContainerFromItem(tab) is FrameworkElement item) Anim.Pop(item, 200, 0.82);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Uygulama sayfasını (ayarlar, geçmiş …) sekme olarak açar; zaten açıksa o sekmeye geçer.</summary>
    private BrowserTab OpenInternalTab(string key, string title, Func<System.Windows.FrameworkElement> create)
    {
        var existing = _tabs.FirstOrDefault(t => t.InternalKey == key);
        if (existing is not null) { TabList.SelectedItem = existing; return existing; }

        var page = create();
        var view = new WebView2 { Visibility = Visibility.Collapsed }; // başlatılmaz; yalnızca sekme yapısı bunu bekler
        var tab = new BrowserTab(view) { Page = page, InternalKey = key, Title = title };
        Grid.SetColumnSpan(view, 3); Grid.SetColumnSpan(page, 3);
        ContentHost.Children.Add(view);
        ContentHost.Children.Add(page);
        _tabs.Add(tab);
        TabList.SelectedItem = tab;
        AnimateNewTab(tab);
        return tab;
    }

    /// <summary>Ayarlar sekmesinde yapılan değişiklikler (arama motoru, izleme koruması) açık sayfalara uygulanır.</summary>
    private void ApplySettingsEffects()
    {
        ThemeManager.Apply(_prefs);
        AppNet.SilentMode = _prefs.SilentMode;
        ApplyToolbarPrefs();
        if (_prefs.ClearCookiesOnExit && AppState.CookieSessionFolder is not null) { try { File.Delete(AppState.CookieFile); } catch { } }
        var background = ThemeBackground();
        foreach (var t in _tabs) try { t.View.DefaultBackgroundColor = background; } catch { }
        foreach (var tab in _tabs.Where(t => t.IsStartPage && t.View.CoreWebView2 is { } sc && !IsWebAddress(sc.Source))) ShowStartPage(tab); // yeni görünüm
        Omnibox.SearchTemplate = SearchEngines.TemplateFor(_prefs);
        foreach (var tab in _tabs)
            if (tab.View.CoreWebView2 is { } core) ApplyTrackingPrevention(core);
    }

    /// <summary>Araç çubuğundaki isteğe bağlı düğmeler (koruma, şifreler, yer imi yıldızı) ayara göre gösterilir.</summary>
    private void ApplyToolbarPrefs()
    {
        ApplyBookmarksBar();
        ApplyVerticalTabs();
        ShieldBtn.Visibility = _prefs.ShowShieldButton ? Visibility.Visible : Visibility.Collapsed;
        VaultBtn.Visibility = _prefs.ShowVaultButton ? Visibility.Visible : Visibility.Collapsed;
        StarBtn.Visibility = _prefs.ShowBookmarkStar ? Visibility.Visible : Visibility.Collapsed;
        static Visibility V(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        HomeBtn.Visibility = V(_prefs.ShowHomeButton);
        HistoryBtn.Visibility = V(_prefs.ShowHistoryButton);
        BookmarksBtn.Visibility = V(_prefs.ShowBookmarksButton);
        TranslateBtn.Visibility = V(_prefs.ShowTranslateButton);
        PipBtn.Visibility = V(_prefs.ShowPipButton);
        ScreenshotBtn.Visibility = V(_prefs.ShowScreenshotButton);
        PrivateBtn.Visibility = V(_prefs.ShowPrivateButton && !_isPrivate);
        UpdateDownloadsButton();
    }

    private void Home_Click(object sender, RoutedEventArgs e) => GoHome();
    private void Translate_Click(object sender, RoutedEventArgs e) => TranslatePage();
    private void Pip_Click(object sender, RoutedEventArgs e) => _ = PictureInPictureAsync();
    private void Screenshot_Click(object sender, RoutedEventArgs e) => _ = SaveScreenshotAsync();
    private void Private_Click(object sender, RoutedEventArgs e) => OpenPrivateWindow();

    /// <summary>Ana sayfadaki bir kutucuğa sağ tık: kendi resmini seç, sitenin simgesine dön, kaldır/gizle.</summary>
    private void ShowTileMenu(string url)
    {
        if (!IsWebAddress(url) || url.Length > 2000) return;
        var shortcut = _prefs.StartShortcuts.FirstOrDefault(s => s.Url.Equals(url, StringComparison.OrdinalIgnoreCase));
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        menu.SetValue(Grid.IsSharedSizeScopeProperty, true);
        void Item(string icon, string header, Action action)
        {
            var glyph = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource(icon), Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            };
            var item = new MenuItem { Header = header, Icon = glyph, MinWidth = 220 };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        void Refresh() { foreach (var t in _tabs.Where(t => t.IsStartPage && t.View.CoreWebView2 is { } c && !IsWebAddress(c.Source))) ShowStartPage(t); }

        Item("IconCamera", "Resim seç…", () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = Loc.T("Kutucuk için resim seçin"),
                Filter = "Resimler (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico",
            };
            if (dialog.ShowDialog(this) != true) return;
            if (SiteIcons.SetCustom(url, dialog.FileName)) Refresh();
            else ShowToast("Bu resim kullanılamadı.");
        });
        if (SiteIcons.HasCustom(url)) Item("IconRefresh", "Sitenin kendi simgesine dön", () => { SiteIcons.ClearCustom(url); Refresh(); });
        menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        if (shortcut is not null)
            Item("IconClose", "Kısayolu kaldır", () => { _prefs.StartShortcuts.Remove(shortcut); _prefs.Save(); Refresh(); });
        else
            Item("IconClose", "Bu siteyi ana sayfada gösterme", () => { _prefs.StartHiddenSites.Add(url); _prefs.Save(); Refresh(); });
        menu.Opened += (_, _) => Anim.FadeIn(menu, -4, 140);
        menu.IsOpen = true;
    }

    /// <summary>Ana sayfadaki "Site ekle" kutucuğu: küçük bir pencerede adres sorulur ve kısayol kaydedilir.</summary>
    private void AddShortcutFromStartPage()
    {
        if (SiteDialog.Ask(this) is not { } site) return;
        _prefs.StartShortcuts.Add(site);
        _prefs.Save();
        _ = SiteIcons.FetchAsync(site.Url, userInitiated: true).ContinueWith(t => { if (t.Result) Dispatcher.BeginInvoke(() => ApplySettingsEffects()); });
        foreach (var tab in _tabs.Where(t => t.IsStartPage && t.View.CoreWebView2 is { } sc && !IsWebAddress(sc.Source))) ShowStartPage(tab);
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) => _ = AddTabAsync(null);

    /// <summary>Sekmeye orta tıklamak onu kapatır.</summary>
    // ---- Sekme sürükle-bırak: sırayı değiştirir; pencere dışına bırakılırsa yeni pencere, başka Vetra penceresine bırakılırsa oraya taşır.

    private Point _dragStartPoint;
    private BrowserTab? _dragCandidate;
    private bool _dragging;

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T) d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private void TabList_DragStart(object sender, MouseButtonEventArgs e)
    {
        _dragCandidate = null;
        if (e.OriginalSource is not DependencyObject source || FindAncestor<Button>(source) is not null) return; // kapat / ses düğmeleri
        if (ItemsControl.ContainerFromElement(TabList, source) is ListBoxItem { DataContext: BrowserTab tab })
        {
            _dragCandidate = tab;
            _dragStartPoint = e.GetPosition(TabList);
        }
    }

    private void TabList_DragMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is null || _dragging) return;
        var delta = e.GetPosition(TabList) - _dragStartPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var tab = _dragCandidate;
        _dragCandidate = null;
        _dragging = true;
        try
        {
            TabList.SelectedItem = tab;
            var effect = DragDrop.DoDragDrop(TabList, new DataObject("VetraTab", tab.Token), DragDropEffects.Move);
            if (effect == DragDropEffects.None) TryTearOff(tab);
        }
        finally { _dragging = false; }
    }

    /// <summary>Sürüklerken sekme, imlecin üstüne geldiği sıraya anında taşınır (sabitlenmişler yalnızca kendi bölgesinde).</summary>
    private void TabList_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!e.Data.GetDataPresent("VetraTab") || e.Data.GetData("VetraTab") is not string token || _tabs.FirstOrDefault(t => t.Token == token) is not { } tab)
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        e.Effects = DragDropEffects.Move;

        var x = e.GetPosition(TabList).X;
        var from = _tabs.IndexOf(tab);
        var pinned = _tabs.Count(t => t.IsPinned);
        for (var i = 0; i < _tabs.Count; i++)
        {
            if (TabList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container) continue;
            var left = container.TranslatePoint(new Point(0, 0), TabList).X;
            if (x < left || x >= left + container.ActualWidth) continue;
            var to = tab.IsPinned ? Math.Min(i, Math.Max(0, pinned - 1)) : Math.Max(i, pinned);
            if (to != from && to >= 0 && to < _tabs.Count) _tabs.Move(from, to);
            break;
        }
    }

    private void TryTearOff(BrowserTab tab)
    {
        if (tab.Page is not null || tab.View.CoreWebView2 is not { } core || !IsWebAddress(core.Source)) return;
        if (!NativeScreen.TryGetCursor(out var pixels)) return;

        // Başka bir Vetra penceresinin üstüne bırakıldıysa sekme oraya taşınır (aynı tür pencere: gizli ile normal karışmaz).
        foreach (var other in Application.Current.Windows.OfType<MainWindow>())
        {
            if (other == this || other._isPrivate != _isPrivate || !NativeScreen.WindowContains(other, pixels)) continue;
            other.OpenFromOutside(new string?[] { core.Source });
            CloseTab(tab);
            return;
        }
        if (NativeScreen.WindowContains(this, pixels)) return; // kendi penceresinin içinde, sekme çubuğu dışında: bir şey yapılmaz

        var window = new MainWindow(_isPrivate, core.Source, NativeScreen.ToDip(this, pixels));
        window.Show();
        CloseTab(tab);
    }

    private void TabList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement((ItemsControl)sender, source) is ListBoxItem { DataContext: BrowserTab tab })
        {
            CloseTab(tab);
            e.Handled = true;
        }
    }

    private void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: BrowserTab tab }) CloseTab(tab);
    }

    // ---------------------------------------------------------------- Kapatılan sekmeler, yenileme, ana sayfa

    // Yalnızca bellekte tutulur (diske yazılmaz); gizli pencerede de pencere kapanınca silinir.
    private readonly List<string> _closedTabs = new();

    private void RememberClosedTab(BrowserTab tab)
    {
        if (tab.NoTrace) return;
        string? source = null;
        try { source = tab.View.CoreWebView2?.Source; } catch { /* sekme zaten kapanmış olabilir */ }
        if (!IsWebAddress(source)) return;
        _closedTabs.Add(source!);
        if (_closedTabs.Count > 25) _closedTabs.RemoveAt(0);
    }

    private void ReopenClosedTab()
    {
        if (_closedTabs.Count == 0) return;
        var url = _closedTabs[^1];
        _closedTabs.RemoveAt(_closedTabs.Count - 1);
        _ = AddTabAsync(url);
    }

    /// <summary>Ctrl+F5 / Ctrl+Shift+R: önbelleği atlayarak yeniler.</summary>
    private async void HardReload()
    {
        var core = CurrentCore;
        if (core is null) return;
        try
        {
            await core.CallDevToolsProtocolMethodAsync("Page.reload", """{"ignoreCache":true}""");
        }
        catch
        {
            core.Reload();
        }
    }

    /// <summary>Alt+Home: geçerli sekmeyi başlangıç sayfasına götürür.</summary>
    private void GoHome()
    {
        if (CurrentCore is null || Current is null) return;
        ShowStartPage(Current);
        AddressBox.Focus();
    }

    /// <summary>Esc: tam ekrandan çıkar, yoksa yüklemeyi durdurur.</summary>
    private void StopOrExitFullscreen()
    {
        if (_fullscreen && !_htmlFullscreen) { SetFullscreen(false); return; }
        if (Current is { IsLoading: true } loading)
        {
            CurrentCore?.Stop();
            loading.IsLoading = false;
            UpdateLoadingUi();
        }
    }

    // ---------------------------------------------------------------- Sekme menüsü, ses, sabitleme

    private void TabAudio_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: BrowserTab tab } && tab.View.CoreWebView2 is { } core)
            core.IsMuted = !core.IsMuted;
    }

    private void TabList_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement((ItemsControl)sender, source) is not ListBoxItem { DataContext: BrowserTab tab } container) return;
        e.Handled = true;

        var menu = new ContextMenu { PlacementTarget = container };
        menu.SetValue(Grid.IsSharedSizeScopeProperty, true);
        void Item(string icon, string header, Action action, bool enabled = true)
        {
            var glyph = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource(icon), Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            };
            var item = new MenuItem { Header = header, Icon = glyph, IsEnabled = enabled, MinWidth = 240 };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        var core = tab.View.CoreWebView2;
        var index = _tabs.IndexOf(tab);
        Item("IconPlus", "Yeni sekme", () => _ = AddTabAsync(null));
        menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        Item("IconRefresh", "Yeniden yükle", () => core?.Reload(), core is not null);
        Item("IconCopy", "Sekmeyi çoğalt", () => { if (IsWebAddress(core?.Source)) _ = AddTabAsync(core!.Source); }, IsWebAddress(core?.Source));
        Item("IconPin", tab.IsPinned ? "Sabitlemeyi kaldır" : "Sekmeyi sabitle", () => TogglePin(tab));
        Item(core?.IsMuted == true ? "IconVolume" : "IconMute", core?.IsMuted == true ? "Sitenin sesini aç" : "Sitenin sesini kapat",
            () => { if (core is not null) core.IsMuted = !core.IsMuted; }, core is not null);
        menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        Item("IconClose", "Sekmeyi kapat", () => CloseTab(tab));
        Item("IconClose", "Diğer sekmeleri kapat", () => { foreach (var t in _tabs.Where(t => t != tab && !t.IsPinned).ToList()) CloseTab(t); }, _tabs.Count > 1);
        Item("IconClose", "Sağdaki sekmeleri kapat", () => { foreach (var t in _tabs.Skip(index + 1).Where(t => !t.IsPinned).ToList()) CloseTab(t); }, index < _tabs.Count - 1);
        menu.Opened += (_, _) => Anim.FadeIn(menu, -4, 140);
        menu.IsOpen = true;
    }

    /// <summary>Sabitlenen sekme sola, diğer sabitlenmişlerin yanına taşınır ve daralır.</summary>
    private void TogglePin(BrowserTab tab)
    {
        tab.IsPinned = !tab.IsPinned;
        var pinnedCount = _tabs.Count(t => t.IsPinned && t != tab);
        var target = tab.IsPinned ? pinnedCount : pinnedCount;
        var from = _tabs.IndexOf(tab);
        if (from != target) _tabs.Move(from, Math.Min(target, _tabs.Count - 1));
        TabList.SelectedItem = tab;
        TabList.Items.Refresh();
    }
}
