using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Ayarlar, gizli pencere, indirmeler

    // ---------------------------------------------------------------- Menü (hamburger)

    private long _menuClosedAt;

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        // Menü açıkken düğmeye tekrar basmak menüyü kapatır (kapanma, tıklamadan hemen önce olur; yeniden açılmasın).
        if (Environment.TickCount64 - _menuClosedAt < 350) return;
        var menu = new ContextMenu { PlacementTarget = MenuBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Custom };
        // Menü, düğmenin sağ kenarına hizalanır (pencerenin dışına taşmaz).
        menu.CustomPopupPlacementCallback = (popup, target, _) => new[]
        {
            new System.Windows.Controls.Primitives.CustomPopupPlacement(
                new Point(target.Width - popup.Width + 10, target.Height + 2),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Vertical),
        };
        menu.SetValue(Grid.IsSharedSizeScopeProperty, true);

        System.Windows.Shapes.Path Glyph(string icon) => new()
        {
            Data = (System.Windows.Media.Geometry)FindResource(icon),
            Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform,
            Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
        };

        MenuItem MakeItem(string icon, string header, string gesture = "", Action? action = null, bool enabled = true, bool translate = true)
        {
            var item = new MenuItem
            {
                Header = translate ? Loc.T(header) : header,
                Icon = Glyph(icon),
                InputGestureText = gesture,
                IsEnabled = enabled,
                MinWidth = 260,
            };
            if (action is not null) item.Click += (_, _) => action();
            return item;
        }

        MenuItem MakeSubmenu(string icon, string header, bool enabled = true)
        {
            return new MenuItem
            {
                Header = Loc.T(header),
                Icon = Glyph(icon),
                IsEnabled = enabled,
                MinWidth = 260,
            };
        }

        static Separator Sep() => new() { Margin = new Thickness(10, 4, 10, 4) };

        var web = IsWebAddress(CurrentCore?.Source);
        var hasCore = CurrentCore is not null;

        menu.Items.Add(MakeItem("IconPlus", "Yeni sekme", "Ctrl+T", () => HandleShortcut("newtab")));
        menu.Items.Add(MakeItem("IconWindow", "Yeni pencere", "Ctrl+N", () => HandleShortcut("newwindow")));
        menu.Items.Add(MakeItem("IconPrivate", "Yeni gizli pencere", "Ctrl+Shift+N", OpenPrivateWindow));

        var tabsMenu = MakeSubmenu("IconSidebar", "Sekmeler ve görünüm");
        tabsMenu.Items.Add(MakeItem("IconIncognitoTab", "İz bırakmayan yeni sekme", "", () => _ = AddTabAsync(null, disposable: true), !_isPrivate));

        var containerMenu = MakeSubmenu("IconGroup", "Ayrı hesapla yeni sekme", !_isPrivate);
        if (!_isPrivate)
        {
            foreach (var name in _prefs.Containers.ToList())
            {
                var n = name;
                containerMenu.Items.Add(MakeItem("IconGroup", "◆ " + n, "", () => _ = AddTabAsync(null, container: n), translate: false));
            }
            if (_prefs.Containers.Count > 0) containerMenu.Items.Add(Sep());
            containerMenu.Items.Add(MakeItem("IconPlus", "Yeni ayrı hesap…", "", AddContainer));
            if (_prefs.Containers.Count > 0)
            {
                var delContainer = MakeSubmenu("IconClose", "Ayrı hesabı sil");
                foreach (var name in _prefs.Containers.ToList())
                {
                    var n = name;
                    delContainer.Items.Add(MakeItem("IconClose", n, "", () => _ = DeleteContainerAsync(n), translate: false));
                }
                containerMenu.Items.Add(delContainer);
            }
        }
        tabsMenu.Items.Add(containerMenu);
        tabsMenu.Items.Add(Sep());
        tabsMenu.Items.Add(MakeItem("IconSplit", Current?.SplitPartner is not null ? "Yan yana göstermeyi bitir" : "İki sekmeyi yan yana göster", "", () => _ = ToggleSplitAsync(), Current is { Page: null }));
        tabsMenu.Items.Add(MakeItem("IconSidebar", _prefs.VerticalTabs ? "Sekmeleri üstte göster" : "Sekmeleri solda göster", "", ToggleVerticalTabs));
        tabsMenu.Items.Add(MakeItem("IconVolume", "Ses çalan sekmeler…", "", ShowMediaTabs, _tabs.Any(t => t.IsAudible || t.IsMuted)));

        var recentMenu = MakeSubmenu("IconHistory", "Son kapatılan sekmeler", _closedTabs.Count > 0);
        if (_closedTabs.Count > 0)
        {
            for (var i = _closedTabs.Count - 1; i >= Math.Max(0, _closedTabs.Count - 10); i--)
            {
                var idx = i;
                var url = _closedTabs[idx];
                var label = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host + (u.AbsolutePath.Length > 1 ? u.AbsolutePath : "") : url;
                if (label.Length > 42) label = label[..42] + "…";
                recentMenu.Items.Add(MakeItem("IconGlobe", label, "", () =>
                {
                    if (idx < _closedTabs.Count && _closedTabs[idx] == url) _closedTabs.RemoveAt(idx);
                    _ = AddTabAsync(url);
                }, translate: false));
            }
            recentMenu.Items.Add(Sep());
            recentMenu.Items.Add(MakeItem("IconRefresh", "Son kapatılanı aç", "Ctrl+Shift+T", ReopenClosedTab));
        }
        tabsMenu.Items.Add(recentMenu);
        menu.Items.Add(tabsMenu);

        menu.Items.Add(Sep());
        menu.Items.Add(MakeItem("IconHistory", "Geçmiş", "Ctrl+H", ShowHistory));
        menu.Items.Add(MakeItem("IconDownload", "İndirmeler", "Ctrl+J", ShowDownloadsPage));

        var bmMenu = MakeSubmenu("IconBookmarks", "Yer imleri");
        bmMenu.Items.Add(MakeItem("IconBookmarks", "Yer imleri", "Ctrl+Shift+O", ShowBookmarks));
        bmMenu.Items.Add(MakeItem("IconFolder", _prefs.ShowBookmarksBar ? "Yer imleri çubuğunu gizle" : "Yer imleri çubuğunu göster", "Ctrl+Shift+B", ToggleBookmarksBar));
        bmMenu.Items.Add(Sep());
        bmMenu.Items.Add(MakeItem("IconReader", "Okuma listesi", "", ShowReadingList));
        bmMenu.Items.Add(MakeItem("IconPlus", "Okuma listesine ekle (internetsiz de okunur)", "", () => _ = AddToReadingListAsync(), web));
        bmMenu.Items.Add(Sep());
        bmMenu.Items.Add(MakeItem("IconDownload", "Başka tarayıcıdan yer imi ve geçmiş al…", "", ImportBrowserBookmarks));
        bmMenu.Items.Add(MakeItem("IconDownload", "Yer imlerini dosyadan al…", "", ImportBookmarksHtml));
        bmMenu.Items.Add(MakeItem("IconCopy", "Yer imlerini dosyaya kaydet…", "", ExportBookmarksHtml));
        menu.Items.Add(bmMenu);

        if (_prefs.UsePasswords) menu.Items.Add(MakeItem("IconKey", "Şifreler", "", OpenVaultTab));

        var privacyMenu = MakeSubmenu("IconShield", "Gizlilik ve koruma");
        privacyMenu.Items.Add(MakeItem("IconShield", "Gizlilik ve koruma", "", () => Shield_Click(this, new RoutedEventArgs())));
        privacyMenu.Items.Add(MakeItem("IconShield", _prefs.BlockAds ? "Reklam engellemeyi kapat" : "Reklam engellemeyi aç", "", ToggleAdBlock));
        privacyMenu.Items.Add(MakeItem("IconGlobe", "Bu sayfa nerelere bağlandı…", "", ShowXray, web));
        privacyMenu.Items.Add(MakeItem("IconLock", "Bu sitenin izinleri…", "", ShowSitePermissions, web));
        privacyMenu.Items.Add(MakeItem("IconShield", "Bu sitenin kayıtları (çerezler)…", "", () => _ = ShowSiteCookiesAsync(), web));
        privacyMenu.Items.Add(Sep());
        privacyMenu.Items.Add(MakeItem("IconInfo", "Vetra'nın kendi bağlantıları", "", () => OpenSettingsPage(11)));
        menu.Items.Add(privacyMenu);

        menu.Items.Add(Sep());
        menu.Items.Add(BuildZoomMenuRow(menu, hasCore));
        menu.Items.Add(Sep());

        menu.Items.Add(MakeItem("IconCommand", "Her şeyi ara", "Ctrl+K", ShowPalette));
        menu.Items.Add(MakeItem("IconSearch", "Sayfada bul", "Ctrl+F", ShowFindBar, hasCore));

        var toolsMenu = MakeSubmenu("IconCode", "Sayfa araçları");
        toolsMenu.Items.Add(MakeItem("IconReader", "Okuma modu", "", () => HandleShortcut("reader"), web));
        toolsMenu.Items.Add(MakeItem("IconPip", "Videoyu küçük pencerede oynat", "Alt+P", () => _ = PictureInPictureAsync(), hasCore));
        var darkActive = web && _prefs.IsForceDarkFor(HostOf(CurrentCore?.Source));
        toolsMenu.Items.Add(MakeItem("IconMoon", darkActive ? "Bu siteyi koyu göstermeyi bırak" : "Bu siteyi koyu göster", "", ToggleForceDarkCurrentSite, web));
        toolsMenu.Items.Add(MakeItem("IconQr", "Bu sayfanın QR kodu", "", () => _ = ShowQrPopupAsync(AddrQrBtn.IsVisible ? (FrameworkElement)AddrQrBtn : MenuBtn), web));
        toolsMenu.Items.Add(MakeItem("IconTranslate", Loc.Fmt("Sayfayı {0} diline çevir (Google Çeviri)", Languages.NameOf(TranslateTarget)), "", TranslatePage, web, translate: false));
        toolsMenu.Items.Add(MakeItem("IconCamera", "Ekran görüntüsü al", "", () => _ = SaveScreenshotAsync(), hasCore));
        toolsMenu.Items.Add(MakeItem("IconCamera", "Tam sayfa ekran görüntüsü al", "", () => _ = SaveFullPageScreenshotAsync(), web));
        toolsMenu.Items.Add(MakeItem("IconShield", "Sayfadan bir şeyi gizle", "", () => _ = StartElementPickerAsync(), web));
        toolsMenu.Items.Add(MakeItem("IconRefresh", "Bu sitede gizlediklerimi geri getir", "", ResetZappedForCurrentSite, web && HasZappedRulesFor(HostOf(CurrentCore?.Source))));
        toolsMenu.Items.Add(MakeItem("IconKey", "Formu bilgilerimle doldur", "", () => _ = FillProfileAsync(), web));
        toolsMenu.Items.Add(MakeItem("IconCode", "Kendi kodlarınız…", "", ShowUserscriptsDialog));
        toolsMenu.Items.Add(MakeItem("IconCommand", "Klavye kısayolları…", "", ShowShortcutsDialog));
        toolsMenu.Items.Add(MakeItem("IconWindow", "Bu siteyi uygulama olarak kur…", "", InstallAsApp, web && !_isPrivate));
        toolsMenu.Items.Add(Sep());
        toolsMenu.Items.Add(MakeItem("IconFolder", "Dosya aç…", "Ctrl+O", OpenLocalFile, true));
        toolsMenu.Items.Add(MakeItem("IconPrint", "Yazdır…", "Ctrl+P", () => HandleShortcut("print"), hasCore));
        toolsMenu.Items.Add(MakeItem("IconDownload", "Sayfayı kaydet…", "Ctrl+S", () => HandleShortcut("savepage"), web));
        toolsMenu.Items.Add(MakeItem("IconPrint", "PDF olarak kaydet…", "", () => HandleShortcut("savepdf"), web));
        toolsMenu.Items.Add(MakeItem("IconCode", "Sayfanın kodunu göster", "Ctrl+U", () => HandleShortcut("viewsource"), web));
        toolsMenu.Items.Add(MakeItem("IconCode", "Geliştirici araçları (site yapanlar için)", "F12", () => HandleShortcut("devtools"), hasCore));
        menu.Items.Add(toolsMenu);

        menu.Items.Add(Sep());
        menu.Items.Add(MakeItem("IconSettings", "Ayarlar", "Ctrl+,", ShowSettings));
        menu.Items.Add(MakeItem("IconRefresh", "Güncellemeleri denetle", "", () => _ = CheckForUpdatesAsync()));

        menu.Opened += (_, _) => Anim.FadeIn(menu, -6, 150);
        menu.Closed += (_, _) => _menuClosedAt = Environment.TickCount64;
        menu.IsOpen = true;
    }

    private UIElement BuildZoomMenuRow(ContextMenu menu, bool hasCore)
    {
        var row = new Grid { Margin = new Thickness(15, 3, 10, 3), MinWidth = 260 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new System.Windows.Shapes.Path
        {
            Data = (System.Windows.Media.Geometry)FindResource("IconZoomIn"),
            Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform,
            Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
        });

        var title = new TextBlock
        {
            Text = Loc.T("Yakınlaştır"),
            Foreground = (System.Windows.Media.Brush)FindResource(hasCore ? "Fg" : "FgDim"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(title, 1);
        row.Children.Add(title);

        var pct = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = double.NaN, MinWidth = 46, Height = 28, Margin = new Thickness(2, 0, 2, 0), Padding = new Thickness(6, 0, 6, 0),
            IsEnabled = hasCore,
            ToolTip = Loc.T("Yakınlaştırmayı sıfırla"),
        };
        void UpdatePct() => pct.Content = $"%{Math.Round((Current?.View.ZoomFactor ?? 1.0) * 100)}";
        UpdatePct();

        Button ZoomBtnStep(string text, string tip, double delta)
        {
            var b = new Button
            {
                Content = text, Style = (Style)FindResource("IconButton"),
                Width = 28, Height = 28, Margin = new Thickness(0), FontSize = 14, FontWeight = FontWeights.SemiBold,
                IsEnabled = hasCore, ToolTip = Loc.T(tip),
            };
            b.Click += (_, _) => { ChangeZoom(delta); UpdatePct(); };
            return b;
        }
        pct.Click += (_, _) => { ChangeZoom(0); UpdatePct(); };

        var fs = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = 28, Height = 28, Margin = new Thickness(4, 0, 0, 0),
            ToolTip = Loc.T("Tam ekran") + " (F11)",
            Content = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource("IconFullscreen"),
                Width = 14, Height = 14, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            },
        };
        fs.Click += (_, _) => { menu.IsOpen = false; HandleShortcut("fullscreen"); };

        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        controls.Children.Add(ZoomBtnStep("−", "Uzaklaştır", -0.1));
        controls.Children.Add(pct);
        controls.Children.Add(ZoomBtnStep("+", "Yakınlaştır", +0.1));
        controls.Children.Add(new Border { Width = 1, Height = 16, Background = (System.Windows.Media.Brush)FindResource("Border"), Margin = new Thickness(6, 0, 2, 0) });
        controls.Children.Add(fs);
        Grid.SetColumn(controls, 2);
        row.Children.Add(controls);

        return row;
    }

    private void OpenSettingsPage(int pageIndex)
    {
        ShowSettings();
        if (_tabs.FirstOrDefault(t => t.InternalKey == "ayarlar")?.Page is SettingsPage page) page.ShowPage(pageIndex);
    }

    /// <summary>Ana sayfadaki "Özelleştir": ayarların ana sayfayla ilgili bölümü.</summary>
    private void OpenStartPageSettings()
    {
        ShowSettings();
        if (_tabs.FirstOrDefault(t => t.InternalKey == "ayarlar")?.Page is SettingsPage page) page.OpenStartPageSection();
    }

    private void ChangeZoom(double delta)
    {
        if (Current is not { } tab || tab.View.CoreWebView2 is null) return;
        tab.View.ZoomFactor = delta == 0 ? _prefs.EffectiveDefaultZoom() : Math.Clamp(Math.Round(tab.View.ZoomFactor + delta, 2), 0.25, 5.0);
        // WebView2, ZoomFactorChanged olayını yalnızca kullanıcı (Ctrl+tekerlek, tarayıcı kısayolu) değiştirince verir; kodla
        // değiştirince vermez (denendi). Bu yüzden gösterge ve site kaydı burada elle güncellenir.
        OnZoomChanged(tab, tab.View.CoreWebView2);
    }

    private void ShowSettings()
    {
        // Ayarlar anında kaydedilir; sekmeden ayrılınca ya da sekme kapanınca sonuçları açık sayfalara uygulanır.
        OpenInternalTab("ayarlar", "Ayarlar", () =>
        {
            var page = new SettingsPage(_prefs, ClearDataAsync, _env?.BrowserVersionString ?? CefRuntimeHost.EngineVersion, OpenVaultTab);
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == "ayarlar") is { } t) CloseTab(t); };
            page.Changed += ApplySettingsEffects; // tema, ana sayfa vb. değişiklikler hemen görünsün
            page.ProfileProvider = () => _isPrivate ? null : _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null)?.Profile;
            page.OpenUrl = url => _ = AddTabAsync(url);
            page.OpenShortcuts = ShowShortcutsDialog;
            page.OpenPasswords = OpenPasswords;
            page.OpenHome = () => _ = AddTabAsync(null);
            page.OpenUserscripts = ShowUserscriptsDialog;
            page.EmbeddedListFactory = key => key == "gecmis"
                ? new ListPage("Geçmiş", () => _history.Items, url => _ = AddTabAsync(url), _history.Remove, ClearHistory, "Tüm geçmiş silinsin mi? Bu işlem geri alınamaz.", showDateGroups: true)
                : new ListPage("Yer imleri", () => _bookmarks.Items, url => _ = AddTabAsync(url), b => { _bookmarks.Remove(b); UpdateStar(); }, () => { _bookmarks.Clear(); UpdateStar(); }, "Tüm yer imleri silinsin mi? Bu işlem geri alınamaz.");
            return page;
        });
    }

    private void OpenPrivateWindow() => new MainWindow(isPrivate: true).Show();

    /// <summary>Web motoru süreçleri çökerse sayfayı toparlamaya çalışır.</summary>
    private readonly Dictionary<VetraWebCore, long> _lastCrashReload = new();

    private void OnProcessFailed(VetraWebCore core, VetraProcessFailedEventArgs e)
    {
        switch (e.ProcessFailedKind)
        {
            case VetraProcessFailedKind.RenderProcessExited:
            case VetraProcessFailedKind.RenderProcessUnresponsive:
                // Aynı sayfa üst üste çökerse sonsuz yenileme döngüsüne girmesin: 20 sn içinde ikinci çökmede yenilenmez.
                var now = Environment.TickCount64;
                if (_lastCrashReload.TryGetValue(core, out var last) && now - last < 20_000)
                {
                    ShowToast(Loc.T("Bu sayfa birkaç kez kapandı. Yeniden denemek için F5'e basın."));
                    break;
                }
                _lastCrashReload[core] = now;
                try { core.Reload(); } catch { /* sekme kapanmış olabilir */ }
                break;
            case VetraProcessFailedKind.BrowserProcessExited:
                Msg.Show(this,
                    Loc.T("Vetra'nın sayfaları açan parçası durdu. Bu pencere kapanacak, sonra Vetra'yı yeniden açabilirsiniz."),
                    Loc.T("Vetra"), MessageBoxButton.OK, MessageBoxImage.Warning);
                _exitCleanupDone = true;
                Close();
                break;
        }
    }


    /// <summary>
    /// Çalıştırılabilir ya da şifresiz (http) indirmelerde, başlamadan önce kullanıcıya sorar.
    /// <paramref name="quiet"/>: indirmeler paneli açılmaz (uzantı penceresi kapanır, indirme yarıda kalırdı).
    /// </summary>
    private async void OnDownloadStarting(VetraWebCore core, VetraDownloadStartingEventArgs e, bool quiet = false)
    {
        var replaces = Retrying.FirstOrDefault(r => r.Url == e.DownloadOperation.OriginalUri || r.Url == e.DownloadOperation.Uri);
        if (replaces is not null) { Retrying.Remove(replaces); Replacing.Add(replaces); }
        string? claimed = null;
        try
        {
            CheckRiskyDownload(e);
            if (e.Cancel) return;
            e.Handled = true;
            ApplyDownloadFolder(e);
            ClaimedPaths.Add(claimed = e.ResultFilePath);
            if (_prefs.AskDownloadLocation)
            {
                AskDownloadLocation(e);
                if (e.Cancel) return;
                ClaimedPaths.Remove(claimed);
                e.ResultFilePath = FreePath(e.ResultFilePath, replaceExisting: true); // iki kaydetme penceresinde aynı ad seçilmiş olabilir
                ClaimedPaths.Add(claimed = e.ResultFilePath);
            }
            var deferral = e.GetDeferral();
            // Gizli pencereden kalan bir kaydı yeniden indirmek onu diske yazılır hale getirmez.
            await StartDownloadAsync(core, e, deferral, !_isPrivate && Current?.NoTrace != true && replaces?.Persist != false, replaces, quiet);
        }
        catch (Exception ex) { DebugTrace.Write("indirme: " + ex.Message); }
        finally
        {
            if (claimed is not null) ClaimedPaths.Remove(claimed);
            if (replaces is not null) Replacing.Remove(replaces);
        }
    }

    private VetraWebCore? PickCore(VetraWebCore? preferred)
    {
        if (preferred is not null) { try { _ = preferred.Source; return preferred; } catch { /* sekme kapanmış */ } }
        return CurrentCore ?? _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null);
    }

    /// <summary>Çok bağlantılı indirmenin istek başlıkları: tarayıcının kendi çerezleri yalnızca kendi sitelerine gider.</summary>
    private SegmentedDownload.HeaderProvider DownloadHeaders(VetraWebCore? core, string? referer) => async uri =>
    {
        var headers = new Dictionary<string, string>();
        var c = PickCore(core);
        if (c is null) return headers;
        try { headers["User-Agent"] = c.Settings.UserAgent; } catch { }
        try
        {
            var cookies = await c.CookieManager.GetCookiesAsync(uri.GetLeftPart(UriPartial.Path));
            if (cookies.Count > 0) headers["Cookie"] = string.Join("; ", cookies.Select(k => k.Name + "=" + k.Value));
        }
        catch { }
        if (!string.IsNullOrEmpty(referer)) headers["Referer"] = referer;
        return headers;
    };

    /// <summary>Adı seçilmiş ama listeye henüz eklenmemiş indirmeler: aynı anda başlayan aynı adlı iki indirme tek dosyaya yazmasın.</summary>
    private static readonly HashSet<string> ClaimedPaths = new(StringComparer.OrdinalIgnoreCase);

    private async Task StartDownloadAsync(VetraWebCore core, VetraDownloadStartingEventArgs e, VetraDeferral deferral, bool persist, DownloadItem? replaces, bool quiet)
    {
        DownloadItem? item = null;
        string? error = null;
        var path = e.ResultFilePath;
        try
        {
            var url = e.DownloadOperation.Uri;
            if (_prefs.FastDownloads && IsWebAddress(url))
            {
                try
                {
                    string? page = null;
                    // Yeniden indirmede core, o an açık olan ilgisiz bir sekmedir: adresi indirme sunucusuna gitmez.
                    try { page = replaces is null && IsWebAddress(core.Source) ? core.Source : null; } catch { }
                    var segmented = await SegmentedDownload.TryCreateAsync(url, path, DownloadHeaders(core, page), _prefs.DownloadConnections,
                        Prefs.NormalizeProxy(_prefs.ProxyServer), e.DownloadOperation.MimeType, _prefs.DownloadSpeedLimitKBps);
                    if (segmented is not null)
                    {
                        e.Cancel = true;   // web motorunun kendi (tek bağlantılı) indirmesi yerine Vetra'nınki
                        item = new DownloadItem(segmented, path, url, persist);
                    }
                }
                catch (IOException ex) { e.Cancel = true; error = ex.Message; }
            }
            if (item is null && !e.Cancel) item = new DownloadItem(new WebViewLive(e.DownloadOperation), path, url, persist);
        }
        finally { deferral.Complete(); } // buradan listeye eklenene kadar araya başka iş girmez

        if (error is not null) { ShowToast("Bilgisayarınızda yeterli boş yer yok."); return; }
        if (item is null) return;
        if (replaces is not null) DownloadsPanel.Remove(replaces, deleteFile: false);
        DownloadsPanel.Items.Add(item);
        item.PropertyChanged += (_, _) => Dispatcher.BeginInvoke(UpdateDownloadsButton);
        if (item.Live is SegmentedDownload seg) { DownloadsPanel.Persist(); seg.Start(); }
        UpdateDownloadsButton();
        DownloadsDot.Visibility = Visibility.Visible;
        if (quiet) ShowToast(Loc.Fmt("İndiriliyor: {0}", item.Name));
        else _ = ShowDownloadsAsync();
    }

    /// <summary>Önceki oturumdan kalan yarım indirmeyi kaldığı yerden sürdürür.</summary>
    private void ResumeSavedDownload(DownloadItem item)
    {
        var segmented = SegmentedDownload.LoadPartial(item.Url, item.Path, DownloadHeaders(null, null), _prefs.DownloadConnections, Prefs.NormalizeProxy(_prefs.ProxyServer), _prefs.DownloadSpeedLimitKBps);
        if (segmented is null) { ShowToast("Yarım kalan indirme dosyası bulunamadı."); return; }
        item.Attach(segmented);
        segmented.Resume();
    }

    /// <summary>Yeniden indirilmesi istenip henüz başlamayanlar ve yenisi hazırlananlar: ikinci tıklama aynı dosyayı bir daha indirmesin.</summary>
    private static readonly List<DownloadItem> Retrying = new(), Replacing = new();

    /// <summary>
    /// İptal edilen, yarıda kalan ya da dosyası silinen indirmeyi aynı adresten baştan başlatır. Eski kayıt, yenisi gerçekten başlayınca
    /// kalkar; site yanıt vermezse motor hiçbir şey bildirmez, bu yüzden bir süre sonra haber verilir.
    /// </summary>
    private async void RetryDownload(DownloadItem item)
    {
        if (PickCore(null) is not { } core) { ShowToast("Yeniden indirmek için açık bir sekme gerekli."); return; }
        if (Retrying.Contains(item) || Replacing.Contains(item)) return;
        Retrying.Add(item);
        core.StartDownload(item.Url);
        await Task.Delay(TimeSpan.FromSeconds(12));
        if (!Retrying.Remove(item)) return;
        ShowToast("İndirme başlamadı: site yanıt vermiyor ya da bağlantının süresi dolmuş.");
    }

    /// <summary>
    /// Dosya, ayarlardan seçilen klasöre (yoksa Windows'un İndirilenler klasörüne) kaydedilir. Aynı adda bir dosya varsa ya da o adla
    /// süren bir indirme varsa "ad (1).uzantı" olur: motor, verilen yoldaki eski dosyanın üstüne sormadan yazar.
    /// </summary>
    private void ApplyDownloadFolder(VetraDownloadStartingEventArgs e)
    {
        var name = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrEmpty(name)) return;
        var folder = Path.GetDirectoryName(e.ResultFilePath) ?? "";
        if (!string.IsNullOrWhiteSpace(_prefs.DownloadFolder))
        {
            try { folder = Directory.CreateDirectory(_prefs.DownloadFolder).FullName; }
            catch { /* klasör kullanılamıyorsa Windows'un varsayılan klasörü kalır */ }
        }
        e.ResultFilePath = FreePath(Path.Combine(folder, name), replaceExisting: false);
    }

    /// <summary>Başka bir indirmenin yazdığı (ve kullanıcı üzerine yazmayı onaylamadıysa, zaten var olan) dosyanın yerine boş bir ad bulur.</summary>
    private static string FreePath(string path, bool replaceExisting)
    {
        bool InUse(string p) => ClaimedPaths.Contains(p) || DownloadsPanel.Items.Any(i => i.IsActive && string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase));
        if (!InUse(path) && (replaceExisting || !File.Exists(path))) return path;
        var folder = Path.GetDirectoryName(path) ?? "";
        for (var i = 1; i < 1000; i++)
        {
            var next = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(path)} ({i}){Path.GetExtension(path)}");
            if (!InUse(next) && !File.Exists(next)) return next;
        }
        return path;
    }

    /// <summary>"Nereye kaydedilsin" açıksa kaydetme penceresini gösterir; vazgeçilirse indirme iptal olur.</summary>
    private void AskDownloadLocation(VetraDownloadStartingEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Title = Loc.T("İndirmeyi kaydet"), FileName = Path.GetFileName(e.ResultFilePath), InitialDirectory = Path.GetDirectoryName(e.ResultFilePath) };
            if (dlg.ShowDialog(this) == true) e.ResultFilePath = dlg.FileName;
            else e.Cancel = true;
        }
        finally { deferral.Complete(); }
    }

    private void CheckRiskyDownload(VetraDownloadStartingEventArgs e)
    {
        if (!_prefs.WarnRiskyDownloads) return; // kullanıcı uyarıyı Ayarlar'dan kapatmış
        var name = Path.GetFileName(e.ResultFilePath ?? "");
        var risky = SafePaths.IsRisky(name);
        var uri = e.DownloadOperation.Uri;
        var host = HostOf(uri);
        var insecure = uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                       host is not null && host != "localhost" && !System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _);
        if (!risky && !insecure) return;

        var reasons = new List<string>();
        if (risky) reasons.Add("Bu dosya türü bilgisayarınızda çalıştırılabilir ve zarar verebilir.");
        if (insecure) reasons.Add("Dosya şifrelenmemiş (http) bağlantıdan iniyor; yolda değiştirilmiş olabilir.");

        var deferral = e.GetDeferral();
        try
        {
            var answer = Msg.Show(this,
                Loc.Fmt("Dosya: {0}\nGeldiği yer: {1}\n\n{2}\n\nİndirilsin mi?", name, host, string.Join("\n", reasons)),
                Loc.T("İndirme uyarısı"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) e.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void Shield_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(ShieldBtn)) return;
        var top = Current?.TopLevelUrl;
        var host = IsWebAddress(top) ? HostOf(top) : null;
        var panel = new PrivacyPanel(_prefs, host, _filters, Current?.BlockedCount ?? 0,
            AppState.TotalBlocked, AppState.TopBlocked(8));
        var popup = new PopupWindow(this, ShieldBtn, panel, 540);
        panel.OpenCookiesRequested += () => { popup.CloseOnce(); _ = ShowSiteCookiesAsync(); };
        panel.GetVetraRequested += () => { popup.CloseOnce(); _ = CheckForUpdatesAsync(); };
        panel.ExtensionRequested += () => { popup.CloseOnce(); AnswerExtension(); };
        panel.SilenceSwitched += () =>
        {
            foreach (var page in Application.Current.Windows.OfType<MainWindow>().SelectMany(w => w._tabs).Select(t => t.Page).OfType<SettingsPage>()) page.Reload();
        };
        var shown = Current; // panel başka sekmeye tıklanarak kapanabilir: yenilenecek sayfa, panelin açıldığı sayfadır
        panel.SiteSwitched += () => _ = ApplyShieldAsync(reload: true, shown); // panel açıkken hemen geçerli olur
        await popup.ShowAsync();
        panel.Commit();
        await ApplyShieldAsync(reload: panel.NeedsReload, shown);
    }

    /// <summary>Kalkanda bekleyen uzantının yeni izinleri sorulur; onaylanırsa yeni sürüm bir sonraki açılışta kullanılır.</summary>
    private void AnswerExtension()
    {
        if (UpdateCenter.AsksForMore.Count == 0) return;
        var folder = UpdateCenter.AsksForMore[0].Folder;
        if (!System.IO.Directory.Exists(folder)) { UpdateCenter.ExtensionAnswered(folder); return; }
        if (!Extensions.ConfirmPermissions(this, folder)) return; // istemedi: kalkanda durur, eski sürüm çalışmaya devam eder
        Extensions.MarkReady(folder);
        UpdateCenter.ExtensionAnswered(folder);
        ShowToast("Uzantı, Vetra'yı bir sonraki açışınızda güncellenecek.");
    }

    /// <summary>
    /// Kalkan ayarlarını bütün pencerelerdeki açık sekmelere uygular; istenirse <paramref name="page"/> sekmesini önbelleği atlayarak yeniler.
    /// Önce o sekme biter: donmuş başka bir sekme değişikliği geciktirmez.
    /// </summary>
    private async Task ApplyShieldAsync(bool reload, BrowserTab? page)
    {
        async Task Apply(BrowserTab tab)
        {
            if (tab.View.CoreWebView2 is not { } core) return;
            ApplyTrackingPrevention(core);
            if (IsWebAddress(core.Source)) core.Settings.IsScriptEnabled = !_prefs.IsJsDisabledFor(HostOf(core.Source));
            await ApplyPageProtectionAsync(tab, core);
        }

        if (page is not null)
        {
            await Task.WhenAny(Apply(page), Task.Delay(3000));
            if (reload && page.View.CoreWebView2 is { } core) try { core.Reload(ignoreCache: true); } catch { /* sekme bu arada kapandı */ }
        }
        foreach (var window in Application.Current.Windows.OfType<MainWindow>().ToList())
        {
            foreach (var tab in window._tabs.Where(t => t != page).ToList()) _ = Apply(tab);
            window.UpdateShield();
        }
    }

    // ---------------------------------------------------------------- Yer imleri ve geçmiş

    private static bool IsWebAddress(string? url)
        => url is not null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                               url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private void Star_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(StarBtn)) return;
        ToggleBookmark();
    }
    private void Bookmarks_Click(object sender, RoutedEventArgs e) => ShowBookmarks();

    private void ToggleBookmark()
    {
        var url = CurrentCore?.Source;
        if (!IsWebAddress(url)) return;
        var entry = _bookmarks.Find(url!);
        if (entry is null)
        {
            _bookmarks.Toggle(url!, Current?.Title ?? url!);
            UpdateStar();
            entry = _bookmarks.Find(url!);
        }
        if (entry is not null) ShowBookmarkPopup(entry);
    }

    private void ShowBookmarkPopup(PageEntry entry)
    {
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        PopupWindow? popup = null;
        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
        root.Children.Add(new TextBlock { Text = Loc.T("Yer imi"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), Margin = new Thickness(0, 0, 0, 12) });

        root.Children.Add(new TextBlock { Text = Loc.T("Ad"), Foreground = Res("FgMuted"), FontSize = 12 });
        var titleBox = new TextBox { Text = entry.Title, Margin = new Thickness(0, 4, 0, 10), Padding = new Thickness(10, 7, 10, 7) };
        System.Windows.Automation.AutomationProperties.SetName(titleBox, Loc.T("Ad"));
        root.Children.Add(titleBox);

        root.Children.Add(new TextBlock { Text = Loc.T("Klasör"), Foreground = Res("FgMuted"), FontSize = 12 });
        var noFolder = Loc.T("Klasörsüz (çubukta göster)");
        var folderBox = new ComboBox { IsEditable = true, Margin = new Thickness(0, 4, 0, 14) };
        System.Windows.Automation.AutomationProperties.SetName(folderBox, Loc.T("Klasör"));
        folderBox.Items.Add(noFolder);
        foreach (var f in _bookmarks.Folders) folderBox.Items.Add(f);
        folderBox.Text = string.IsNullOrEmpty(entry.Folder) ? noFolder : entry.Folder;
        root.Children.Add(folderBox);

        var del = new Button { Content = Loc.T("Yer imini kaldır"), Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(0, 0, 8, 0) };
        del.Click += (_, _) => { _bookmarks.Remove(entry); UpdateStar(); popup?.CloseOnce(); };

        var ok = new Button { Content = Loc.T("Tamam"), IsDefault = true, Style = (Style)FindResource("PrimaryButton"), Padding = new Thickness(16, 7, 16, 7) };
        ok.Click += (_, _) =>
        {
            var folderText = folderBox.Text?.Trim();
            var folder = string.IsNullOrEmpty(folderText) || folderText == noFolder ? null : folderText;
            _bookmarks.Update(entry, titleBox.Text ?? entry.Url, folder);
            UpdateStar();
            popup?.CloseOnce();
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(del);
        row.Children.Add(ok);
        root.Children.Add(row);

        popup = new PopupWindow(this, StarBtn.IsVisible ? (FrameworkElement)StarBtn : MenuBtn, root, 330);
        _ = popup.ShowAsync();
        titleBox.Dispatcher.BeginInvoke(() => { titleBox.Focus(); titleBox.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private void UpdateStar()
    {
        var url = CurrentCore?.Source;
        var marked = IsWebAddress(url) && _bookmarks.Contains(url!);
        StarIcon.Data = (System.Windows.Media.Geometry)FindResource(marked ? "IconStarFilled" : "IconStar");
        if (marked) StarIcon.Fill = (System.Windows.Media.Brush)FindResource("Gold");
        else StarIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
        StarBtn.IsEnabled = IsWebAddress(url);
    }

    private void OpenInCurrentTab(string url)
    {
        if (CurrentCore is not null) CurrentCore.Navigate(url);
        else _ = AddTabAsync(url);
    }

    private void ShowBookmarks()
    {
        OpenListTab("yerimleri", "Yer imleri", () => _bookmarks.Items,
            entry => { _bookmarks.Remove(entry); UpdateStar(); },
            () => { _bookmarks.Clear(); UpdateStar(); },
            Loc.T("Tüm yer imleri silinsin mi? Bu işlem geri alınamaz."));
    }

    private void ClearHistory()
    {
        _history.Clear();
        try { File.Delete(CookieKeeper.LogFile); } catch { } // Vetra'nın hangi saatlerde kullanıldığını gösteren küçük kayıt
    }

    private void ShowHistory()
    {
        OpenListTab("gecmis", "Geçmiş", () => _history.Items, _history.Remove, ClearHistory,
            Loc.T("Tüm geçmiş silinsin mi? Bu işlem geri alınamaz."));
    }

    private void OpenListTab(string key, string title, Func<IReadOnlyList<PageEntry>> source, Action<PageEntry> remove, Action clear, string question)
    {
        // Bir kayda tıklayınca adres yeni sekmede açılır; liste sekmesi yerinde kalır.
        OpenInternalTab(key, title, () =>
        {
            var page = new ListPage(title, source, url => _ = AddTabAsync(url), remove, clear, question, showDateGroups: key == "gecmis");
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == key) is { } t) CloseTab(t); };
            return page;
        });
    }
}
