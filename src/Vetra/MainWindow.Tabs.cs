using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Sekme yönetimi

    private async Task AddTabAsync(string? url, bool disposable = false, string? container = null, string? sharedProfile = null, bool lazy = false, string? lazyTitle = null, bool background = false)
    {
        if (lazy && url is not null)
        {
            var lazyView = new VetraWebView { Visibility = Visibility.Collapsed, DefaultBackgroundColor = ThemeBackground() };
            var lazyTab = new BrowserTab(lazyView) { LazyUrl = url, Workspace = ActiveWorkspaceId };
            lazyTab.Title = string.IsNullOrWhiteSpace(lazyTitle) ? (HostOf(url) ?? url) : lazyTitle;
            Grid.SetColumnSpan(lazyView, 3);
            ContentHost.Children.Add(lazyView);
            _tabs.Add(lazyTab);
            return;
        }

        // Sayfa çizilene kadar arka planı temanın rengine boyanır, yeni sekmede flaş olmaz.
        // Arka planda açılan sekme de yerleşime girer (Hidden): sayfa sıfır genişlikte değil, gerçek boyutuyla yüklenir.
        var view = new VetraWebView { Visibility = background ? Visibility.Hidden : Visibility.Collapsed, DefaultBackgroundColor = ThemeBackground() };
        var tab = new BrowserTab(view) { IsDisposable = disposable, ContainerName = container, Workspace = ActiveWorkspaceId };
        Grid.SetColumnSpan(view, 3); // 3 sütunlu kapsayıcı (bölünmüş ekran için); bölünmemişken tüm genişliği kaplar
        ContentHost.Children.Add(view);
        _tabs.Add(tab);
        if (background) tab.Title = HostOf(url) ?? tab.Title;
        else TabList.SelectedItem = tab;
        AnimateNewTab(tab);

        // Gizli pencerede ve tek kullanımlık sekmede profil yalnızca bellekte tutulur.
        if (_isPrivate || disposable || container is not null)
        {
            var options = _env!.CreateControllerOptions();
            options.IsInPrivateModeEnabled = _isPrivate || disposable;
            options.SessionKey = _sessionKey;
            if (container is not null) options.ProfileName = ContainerProfileName(container);
            if (disposable) options.ProfileName = tab.DisposableProfile = sharedProfile ?? "tek" + Guid.NewGuid().ToString("N")[..16];
            await view.EnsureCoreAsync(_env, options);
        }
        else
        {
            await view.EnsureCoreAsync(_env);
        }
        await ConfigureTabAsync(tab);
        HookSplitFocus(tab);

        await RestoreCookiesBeforeFirstPageAsync(tab);
        if (url is null)
        {
            ShowStartPage(tab);
            AddressBox.Focus();
        }
        else
        {
            await AwaitProtectionAsync(tab);
            view.CoreWebView2?.Navigate(url);
        }
        if (tab == Current) RefreshChrome(forceAddress: true);
    }

    /// <summary>Tembel geri yüklenen sekme ilk kez seçilince web motoru başlatılır ve adres açılır.</summary>
    private async Task EnsureTabLoadedAsync(BrowserTab tab)
    {
        var url = tab.LazyUrl;
        if (url is null) return;
        tab.LazyUrl = null; // ikinci kez başlatılmasın
        tab.IsSleeping = false;
        try
        {
            if (_isPrivate || tab.IsDisposable || tab.ContainerName is not null)
            {
                var options = _env!.CreateControllerOptions();
                options.IsInPrivateModeEnabled = _isPrivate || tab.IsDisposable;
                options.SessionKey = _sessionKey;
                if (tab.ContainerName is not null) options.ProfileName = ContainerProfileName(tab.ContainerName);
                if (tab.IsDisposable) options.ProfileName = tab.DisposableProfile ?? ("tek" + Guid.NewGuid().ToString("N")[..16]);
                await tab.View.EnsureCoreAsync(_env, options);
            }
            else
            {
                await tab.View.EnsureCoreAsync(_env);
            }
            await ConfigureTabAsync(tab);
            HookSplitFocus(tab);
            await RestoreCookiesBeforeFirstPageAsync(tab);
            await AwaitProtectionAsync(tab);
            tab.View.CoreWebView2?.Navigate(url);
            if (tab == Current) RefreshChrome(forceAddress: true); // bölünmüş ekranın öbür yarısı uyanırken adres çubuğuna yazılan silinmesin
        }
        catch { tab.LazyUrl = url; }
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

    /// <summary>Yanıt bekleyen izin sorusu. Dismiss: yanıtsız kaldı (reddedilir, kaydedilmez).</summary>
    private sealed record PermissionAsk(BrowserTab Tab, Action Show, Action Dismiss);

    // İzin soruları tek bilgi çubuğunu paylaşır: aynı anda gelenler sırayla sorulur, listenin başındaki görünür.
    private readonly List<PermissionAsk> _permAsks = new();

    private void AskPermission(PermissionAsk ask)
    {
        _permAsks.Add(ask);
        if (_permAsks.Count > 1) return;
        _permShownAt = Environment.TickCount64;
        ask.Show();
    }

    // Yeni soru, az önce basılan düğmenin yerinde belirir: çift tıklamanın ikincisi okunmamış soruya "izin ver" demiş olmasın.
    private long _permShownAt;
    private bool PermissionJustShown => _permAsks.Count > 0 && Environment.TickCount64 - _permShownAt < 500;

    /// <summary>Soru yanıtlandı ya da düştü: sıradaki gösterilir, yoksa çubuk kalkar.</summary>
    private void PermissionDone(PermissionAsk ask)
    {
        var visible = _permAsks.IndexOf(ask) == 0;
        if (!_permAsks.Remove(ask) || !visible) return;
        _permShownAt = Environment.TickCount64;
        HideInfoBar();
    }

    /// <summary>Sekmenin soruları anlamsızlaştı (yeni sayfa açıldı, sekme değişti ya da kapandı): sıradaki sorular beklemesin.</summary>
    private void DismissPermissions(BrowserTab? tab)
    {
        foreach (var ask in _permAsks.Where(a => a.Tab == tab).Reverse().ToList()) ask.Dismiss();
    }

    /// <summary>Gizli pencerede ve iz bırakmayan sekmede verilen izin kararları: yalnızca bu pencere açıkken geçerlidir, diske yazılmaz.</summary>
    private readonly Dictionary<string, string> _temporaryPermissions = new();
    private readonly HashSet<string> _temporaryPopups = new(StringComparer.OrdinalIgnoreCase);

    private string PermissionFor(BrowserTab tab, string origin, string key)
        => LeavesNoTrace(tab) && _temporaryPermissions.TryGetValue(origin + "|" + key, out var value) ? value : _prefs.GetPermission(origin + "|" + key);

    private bool LeavesNoTrace(BrowserTab tab) => _isPrivate || tab.NoTrace;

    /// <summary>
    /// Motor da verilen izinleri kendi ayarına yazar ve bir daha sormaz; Vetra'da sonradan değiştirilen izin bu yüzden etkisiz kalıyordu.
    /// Her sayfadan önce motorun kaydı Vetra'nınkiyle eşitlenir. Siteye özel karar yoksa site adı yazılmaz, eski kayıt silinir.
    /// </summary>
    private void SyncEnginePermissions(BrowserTab tab, VetraWebCore core, string url)
    {
        var origin = VaultEntry.OriginOf(url);
        if (origin.Length == 0) return;
        foreach (var (key, kind) in new[] { ("geolocation", VetraPermissionKind.Geolocation), ("notifications", VetraPermissionKind.Notifications), ("downloads", VetraPermissionKind.MultipleDownloads),
                     ("clipboard", VetraPermissionKind.Clipboard), ("localnetwork", VetraPermissionKind.LocalNetwork), ("loopback", VetraPermissionKind.LoopbackNetwork) })
            core.SetEnginePermission(origin, kind, StateOf(PermissionFor(tab, origin, key)), StateOf(_prefs.GetPermission(key)));

        core.ForgetUnansweredPermissions(origin);

        static VetraPermissionState StateOf(string value) => value switch { "allow" => VetraPermissionState.Allow, "block" => VetraPermissionState.Deny, _ => VetraPermissionState.Default };
    }

    /// <summary>İzin ayarı değişti: motor eski izni tuttuğu için açık sayfalarda da hemen eşitlenir (yoksa geri alınan izin sayfa yenilenene kadar sürerdi).</summary>
    public static void SyncOpenPages()
    {
        foreach (var window in Application.Current.Windows.OfType<MainWindow>())
            foreach (var tab in window._tabs)
                if (tab.View.CoreWebView2 is { } core && IsWebAddress(core.Source)) window.SyncEnginePermissions(tab, core, core.Source);
    }

    /// <summary>Ekran paylaşımı: her seferinde sorulur, hiçbir karar kaydedilmez. Motor yalnızca ekranın tamamını verebilir, soru bunu açıkça söyler.</summary>
    private void AskScreenCapture(BrowserTab tab, VetraPermissionRequestedEventArgs e)
    {
        if (VaultEntry.OriginOf(e.Uri).Length == 0) return;
        var deferral = e.GetDeferral();
        var decided = false;
        System.Windows.Threading.DispatcherTimer? timer = null;
        PermissionAsk? ask = null;
        void Finish(VetraPermissionState state)
        {
            if (decided) return;
            decided = true;
            timer?.Stop();
            if (state != VetraPermissionState.Default && tab == Current?.SplitPartner) tab.View.Focus();
            e.State = state;
            try { deferral.Complete(); } catch { }
            PermissionDone(ask!);
        }
        ask = new PermissionAsk(tab, () =>
        {
            ShowInfoBar(Loc.Fmt("{0}, ekranınızın tamamını görmek istiyor. Paylaşım, siteden durdurana ya da sekmeyi kapatana kadar sürer.", HostOf(e.Uri) ?? e.Uri),
                "Ekranı paylaş", () => Finish(VetraPermissionState.Allow), "Paylaşma", () => Finish(VetraPermissionState.Deny), "IconWindow");
            if (timer is not null) return;
            timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
            timer.Tick += (_, _) => Finish(VetraPermissionState.Default);
            timer.Start();
        }, () => Finish(VetraPermissionState.Default));
        AskPermission(ask);
    }

    private async Task ConfigureTabAsync(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2!;

        // Gizlilik: tarayıcı kendi başına parola/form verisi kaydetmesin.
        // Site bilgisi paneli sertifikayı DevTools'tan okur; bunun için ağ izlemesi açık olmalı (WebView2 yalnızca açıkken görülen isteklerin sertifikasını verir).
        try { await core.CallDevToolsProtocolMethodAsync("Network.enable", "{}"); } catch { }
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;

        // Her sekmenin kendine özel gizli bir anahtarı var: sayfa betikleri bunu bilmediği için
        // tarayıcıya sahte komut (yeni sekme, sekme kapatma vb.) gönderemez.
        tab.ProtectionScriptId = tab.ProtectionScript = tab.GestureScriptId = null; // uykudan uyanan sekmenin motoru yenidir, eski betikler onda yok
        await ApplyMouseGesturesAsync(tab, core);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(KeyScript.Replace("__T__", tab.Token));
        await core.AddScriptToExecuteOnDocumentCreatedAsync(VaultScript.Replace("__T__", tab.Token));
        if (_prefs.PipButton) await core.AddScriptToExecuteOnDocumentCreatedAsync(PipScript);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(AacScript(), foreignFrames: true);
        // En sona eklenir: listelerdeki "şu dinleyiciyi sustur" kuralları Vetra'nın kendi betiklerini (parola, hareketler) susturmasın.
        await ApplyPageProtectionAsync(tab, core);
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
            tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? Loc.T("Yeni sekme") : core.DocumentTitle;
            if (!_isPrivate && !tab.NoTrace && IsWebAddress(core.Source)) _history.UpdateTitle(core.Source, core.DocumentTitle);
            if (tab == Current) UpdateWindowTitle();
        };
        core.SourceChanged += (_, _) =>
        {
            ApplySiteZoom(tab, core); // site için kaydedilmiş yakınlaştırma varsa uygulanır
            _ = ApplyForceDarkAsync(core);
            if (tab != Current) return;
            UpdateAddress(force: false);
            UpdatePageActionButtons();
            UpdateStar();
        };
        tab.View.ZoomFactorChanged += (_, _) => OnZoomChanged(tab, core);
        core.HistoryChanged += (_, _) => { if (tab == Current) UpdateNavButtons(); };
        core.FaviconChanged += async (_, _) =>
        {
            try
            {
                if (string.IsNullOrEmpty(core.FaviconUri)) { tab.Favicon = null; return; }
                using var stream = await core.GetFaviconAsync(VetraFaviconImageFormat.Png);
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
            if (tab == Current) { DebugTrace.Mark("gezinme tamamlandı"); }
            // Adres temizleme/HTTPS yükseltme için iptal edilip yeniden başlatılan gezinmede çubuk kesintisiz sürsün.
            if (e.WebErrorStatus == VetraWebErrorStatus.OperationCanceled && tab.PendingRedirect) tab.PendingRedirect = false;
            else tab.IsLoading = false;
            if (tab == Current) UpdateLoadingUi();

            if (DebugTrace.Enabled && tab.NavStartTicks != 0)
                DebugTrace.Write($"nav host={HostOf(tab.TopLevelUrl)} ms={System.Diagnostics.Stopwatch.GetElapsedTime(tab.NavStartTicks).TotalMilliseconds:F0} ok={e.IsSuccess} requests={tab.TotalRequests} blocked={tab.BlockedCount}");
            if (e.IsSuccess)
            {
                tab.UpgradeTarget = null;
                tab.UpgradeOriginal = null;
                _ = ApplyForceDarkAsync(core);
                _ = RunUserscriptsAsync(core);
                RestoreScroll(tab, core);
                if (!_isPrivate && !tab.NoTrace && IsWebAddress(core.Source)) _history.Add(core.Source, core.DocumentTitle);
            }
            else if (e.WebErrorStatus != VetraWebErrorStatus.OperationCanceled &&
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
                if (e.IsSuccess && IsWebAddress(core.Source)) _ = CaptureTabPreviewDelayedAsync(tab);
                if (e.IsSuccess && _pending is not null && _pendingNavigated) ShowPendingBar();
                else if (e.IsSuccess) { OfferDrmNotice(tab); _ = OfferTranslationAsync(tab, core); }
            }
            else if (tab == Current?.SplitPartner && e.IsSuccess && _pending is not null && _pendingNavigated) ShowPendingBar();
        };

        ApplyTrackingPrevention(core);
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
            RestorePageAddress(tab, core, e.DownloadOperation);
            if (tab == Current) { UpdateLoadingUi(); UpdateShield(); }
            OnDownloadStarting(core, e);
        };
        core.ContentLoading += (_, e) => { DismissPermissions(tab); ApplyCosmeticFilter(tab, core, e); };
        core.ContextMenuRequested += (_, e) =>
        {
            AddTranslateMenuItems(core, e);
            AddLinkMenuItems(e);
            if (_env is not null && IsWebAddress(core.Source))
            {
                var zap = _env.CreateContextMenuItem(Loc.T("Öğe seç ve gizle (Zapper)"), null, VetraContextMenuItemKind.Command);
                zap.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = StartElementPickerAsync());
                e.MenuItems.Add(zap);
                if (HasZappedRulesFor(HostOf(core.Source)))
                {
                    var undoZap = _env.CreateContextMenuItem(Loc.T("Bu sitedeki gizlenenleri geri al"), null, VetraContextMenuItemKind.Command);
                    undoZap.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(ResetZappedForCurrentSite);
                    e.MenuItems.Add(undoZap);
                }
            }
        };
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
        core.StatusMessageChanged += (_, text) => { if (tab == Current) ShowStatusBubble(text); };

        // Site izinleri (Ayarlar > Site izinleri): "engelle" ve "izin ver" sormadan uygulanır, "sor" WebView2'nin kendi istemine kalır.
        core.PermissionRequested += (_, e) =>
        {
            if (e.PermissionKind == VetraPermissionKind.ScreenCapture) { AskScreenCapture(tab, e); return; }
            var key = e.PermissionKind switch
            {
                VetraPermissionKind.Camera => "camera",
                VetraPermissionKind.Microphone => "microphone",
                VetraPermissionKind.Geolocation => "geolocation",
                VetraPermissionKind.Notifications => "notifications",
                VetraPermissionKind.MultipleDownloads => "downloads",
                VetraPermissionKind.LocalNetwork => "localnetwork",
                VetraPermissionKind.LoopbackNetwork => "loopback",
                VetraPermissionKind.Clipboard => "clipboard",
                _ => null,
            };
            if (key is null) return;
            // Önce o siteye özel istisna ("origin|tür"), yoksa genel ayar.
            var origin = VaultEntry.OriginOf(e.Uri);
            var site = origin.Length == 0 ? "ask" : PermissionFor(tab, origin, key);
            switch (site != "ask" ? site : _prefs.GetPermission(key))
            {
                case "block": e.State = VetraPermissionState.Deny; break;
                case "allow": e.State = VetraPermissionState.Allow; break;
                default:
                    // "sor": CEF kendi istemini göstermez; Vetra bilgi çubuğunda sorar. Kararı o site için kaydeder (Ayarlar > Site izinleri'nden geri alınır).
                    if (e.ProbeOnly || origin.Length == 0) break;
                    var deferral = e.GetDeferral();
                    var what = e.PermissionKind switch
                    {
                        VetraPermissionKind.Camera => "kamerayı kullanmak",
                        VetraPermissionKind.Microphone => "mikrofonu kullanmak",
                        VetraPermissionKind.Geolocation => "konumunuza erişmek",
                        VetraPermissionKind.MultipleDownloads => "birden fazla dosya indirmek",
                        VetraPermissionKind.LocalNetwork => "ev ağınızdaki cihazlara (modem, yazıcı gibi) bağlanmak",
                        VetraPermissionKind.LoopbackNetwork => "bu bilgisayardaki programlara (e-imza uygulaması gibi) bağlanmak",
                        VetraPermissionKind.Clipboard => "panoya kopyaladıklarınızı okumak",
                        _ => "bildirim göndermek",
                    };
                    var siteName = HostOf(e.Uri) ?? e.Uri;
                    var icon = key is "camera" or "microphone" ? "IconCamera" : key == "downloads" ? "IconDownload" : key == "clipboard" ? "IconCopy" : key is "localnetwork" or "loopback" ? "IconGlobe" : "IconWindow";
                    var decided = false;
                    System.Windows.Threading.DispatcherTimer? timer = null;
                    PermissionAsk? ask = null;
                    void Finish(VetraPermissionState state) // Default: yanıtsız kaldı; reddedilir ama ne Vetra ne motor bunu "engelle" diye kaydeder
                    {
                        if (decided) return;
                        decided = true;
                        timer?.Stop();
                        if (state != VetraPermissionState.Default)
                        {
                            var value = state == VetraPermissionState.Allow ? "allow" : "block";
                            if (LeavesNoTrace(tab)) _temporaryPermissions[origin + "|" + key] = value;
                            else { _prefs.SetPermission(origin + "|" + key, value); try { _prefs.Save(); } catch { } }
                        }
                        if (state != VetraPermissionState.Default && tab == Current?.SplitPartner) tab.View.Focus(); // soru öbür yarınındı
                        e.State = state;
                        try { deferral.Complete(); } catch { }
                        PermissionDone(ask!);
                    }
                    ask = new PermissionAsk(tab, () =>
                    {
                        ShowInfoBar(Loc.Fmt("{0}, {1} istiyor.", siteName, Loc.T(what)), "İzin ver", () => Finish(VetraPermissionState.Allow), "Engelle", () => Finish(VetraPermissionState.Deny), icon);
                        if (timer is not null) return; // araya giren bir bildirimden sonra yeniden gösteriliyor
                        timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
                        timer.Tick += (_, _) => Finish(VetraPermissionState.Default);
                        timer.Start();
                    }, () => Finish(VetraPermissionState.Default));
                    AskPermission(ask);
                    break;
            }
        };

        // Sayfa odaktayken basılan tarayıcı kısayolları (F5, Ctrl+R, yakınlaştırma, Ctrl+T...): Chromium tuşları yutar, burada Vetra'ya iletilir.
        core.PreviewShortcut = (key, ctrl, shift, alt) =>
        {
            if (IsAltGr(ctrl, alt)) return false;
            var command = ShortcutMap.ResolveCustom(_prefs.CustomShortcuts, key, ctrl, shift, alt) ?? MapKey(key, ctrl, shift, alt);
            if (command is null) return false;
            Dispatcher.BeginInvoke(() => HandleShortcut(command));
            return command != "stop"; // Esc sayfaya da gitsin (açık pencereleri, tam ekranı kapatır)
        };

        // Dış uygulama açma ("bu site şunu açmak istiyor"): WebView2'nin kendi penceresinde "her zaman izin ver" yok; kendi çubuğumuzla soruyoruz.
        core.LaunchingExternalUriScheme += (_, e) =>
        {
            string scheme;
            try { scheme = new Uri(e.Uri).Scheme.ToLowerInvariant(); } catch { e.Cancel = true; return; }
            if (scheme is "file" or "javascript" or "data" or "vbscript" or "ms-msdt" or "search-ms" or "ms-officecmd") { e.Cancel = true; return; }
            var originKey = VaultEntry.OriginOf(e.InitiatingOrigin);
            var key = (originKey.Length > 0 ? originKey : e.InitiatingOrigin) + "|" + scheme;
            if (_prefs.ExternalAllowed.Contains(key, StringComparer.OrdinalIgnoreCase)) { e.GetDeferral().Complete(); return; } // daha önce "her zaman" denmiş: sormadan açılır
            if (tab != Current) { e.Cancel = true; return; }
            e.Cancel = true; // karar gelene kadar açılmaz
            var deferral = e.GetDeferral();
            var decided = false;
            void Finish(bool open, bool always)
            {
                if (decided) return;
                decided = true;
                if (always && !_prefs.ExternalAllowed.Contains(key, StringComparer.OrdinalIgnoreCase)) { _prefs.ExternalAllowed.Add(key); _prefs.Save(); }
                try { e.Cancel = !open; deferral.Complete(); } catch { }
                HideInfoBar();
            }
            Dispatcher.BeginInvoke(() =>
            {
                var site = HostOf(e.InitiatingOrigin) ?? e.InitiatingOrigin;
                ShowInfoBar(Loc.Fmt("{0}, “{1}” uygulamasını açmak istiyor.", site, scheme), "Aç", () => Finish(true, false), "Her zaman izin ver", () => Finish(true, true), "IconWindow");
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                timer.Tick += (_, _) => { timer.Stop(); Finish(false, false); };
                timer.Start();
            });
        };

        // target=_blank ve window.open: istenmeyen açılır pencereleri engelle, diğerlerini yeni sekmede aç.
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            if (_prefs.BlockPopups && IsWebAddress(core.Source) && IsWebAddress(e.Uri))
            {
                var srcHost = HostOf(core.Source);
                if (srcHost is not null && !_prefs.IsDisabledFor(srcHost) && !_prefs.IsPopupAllowedFor(srcHost) && !_temporaryPopups.Contains(srcHost) &&
                    // Kendiliğinden açılanlar ve sayfanın herhangi bir yerine tıklayınca açılan, listelerdeki reklam adresleri.
                    (!e.IsUserInitiated || _prefs.BlockAds && _filters.ShouldBlock(e.Uri, srcHost, ResType.Popup)))
                {
                    tab.BlockedCount++;
                    AppState.RecordBlocked(srcHost);
                    if (tab == Current)
                    {
                        UpdateShield();
                        Dispatcher.BeginInvoke(() => ShowInfoBar(
                            Loc.Fmt("{0} sitesinde bir açılır pencere engellendi.", srcHost),
                            "Aç", () => _ = AddTabAsync(e.Uri, tab.IsDisposable, tab.ContainerName, tab.DisposableProfile),
                            "Her zaman izin ver", () => { if (LeavesNoTrace(tab)) _temporaryPopups.Add(srcHost); else { _prefs.SetPopupAllowedFor(srcHost, true); _prefs.Save(); } _ = AddTabAsync(e.Uri, tab.IsDisposable, tab.ContainerName, tab.DisposableProfile); },
                            "IconShield"));
                    }
                    return;
                }
            }
            // Orta tık / Ctrl+tık: arka planda açılır (aktif sekme değişmez) ve hemen yüklenir; sekmeye geçince sayfa hazırdır.
            if (e.IsBackground && !tab.IsDisposable && tab.ContainerName is null && IsWebAddress(e.Uri))
            {
                _ = AddTabAsync(e.Uri, background: true);
                return;
            }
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
        var wasSplit = tab.SplitPartner is not null;
        if (tab.SplitPartner is { } sp) { sp.SplitPartner = null; tab.SplitPartner = null; sp.LastActiveUtc = DateTime.UtcNow; }
        _tabs.Remove(tab);
        DismissPermissions(tab);
        if (tab.Page is not null) { ContentHost.Children.Remove(tab.Page); ApplySettingsEffects(); }
        // Tek kullanımlık sekmenin profili kapanınca silinir (çerez, depolama, önbellek). WebView2, Delete'in denetim
        // kapatılmadan ÖNCE çağrılmasını ister (sonra çağrılırsa hata verir); silme, denetim kapanınca yapılır.
        try { if (tab.IsDisposable) tab.View.CoreWebView2?.Profile.Delete(); } catch { }
        tab.View.Dispose();
        ContentHost.Children.Remove(tab.View); // motor kapandıktan sonra: bkz. VetraWebView.CloseBrowser
        // Tek kullanımlık sekmenin bellek içi oturumu (çerezler dahil), aynı profili kullanan başka sekme kalmadıysa hemen bırakılır.
        if (tab.IsDisposable && tab.DisposableProfile is { } dp && !_tabs.Any(t => t.IsDisposable && t.DisposableProfile == dp))
            Vetra.Cef.VetraWebView.ReleaseDisposableSession(dp);

        if (_tabs.Count == 0)
        {
            Close();
            return;
        }
        RefreshGroupVisibility();
        if (wasCurrent)
        {
            var next = _tabs.Skip(index).FirstOrDefault(t => !t.IsHiddenByWorkspace)
                    ?? _tabs.Take(index).LastOrDefault(t => !t.IsHiddenByWorkspace)
                    ?? _tabs[Math.Min(index, _tabs.Count - 1)];
            if (next.IsHiddenByWorkspace)
            {
                _prefs.ActiveWorkspace = next.Workspace;
                _prefs.Save();
                UpdateWorkspaceButton();
                ApplyWorkspaceVisibility();
                RefreshGroupVisibility();
            }
            TabList.SelectedItem = next;
        }
        else if (wasSplit) ApplySplitLayout(); // kapanan yarının yeri boş kalmasın
    }

    private void TabList_MouseEnter(object sender, MouseEventArgs e)
    {
        if (Current is { } cur) _ = CaptureTabPreviewAsync(cur, force: false);
    }

    private async Task CaptureTabPreviewDelayedAsync(BrowserTab tab)
    {
        await Task.Delay(450);
        if (_tabs.Contains(tab) && tab == Current) await CaptureTabPreviewAsync(tab, force: true);
    }

    private async Task CaptureTabPreviewAsync(BrowserTab tab, bool force = false)
    {
        if (tab.Page is not null || tab.IsSleeping || tab.IsStartPage || tab.View.Visibility != Visibility.Visible) return;
        if (tab.View.CoreWebView2 is not { } core || !IsWebAddress(core.Source)) return;
        if (!force && (DateTime.UtcNow - tab.LastPreviewUtc).TotalSeconds < 2.5) return;

        tab.LastPreviewUtc = DateTime.UtcNow;
        try
        {
            using var ms = new MemoryStream();
            await core.CapturePreviewAsync(VetraCaptureImageFormat.Jpeg, ms);
            ms.Position = 0;
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 280;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            tab.Preview = bmp;
        }
        catch { }
    }

    private void VTabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VTabList.SelectedItem is BrowserTab t && TabList.SelectedItem != t) TabList.SelectedItem = t;
    }

    private void ApplyVerticalTabs()
    {
        var on = _prefs.VerticalTabs && !_fullscreen && !_appMode;
        VTabPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        VTabTopHeader.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        TabList.Visibility = _prefs.VerticalTabs || _appMode ? Visibility.Collapsed : Visibility.Visible;
        NewTabBtn.Visibility = _prefs.VerticalTabs || _appMode ? Visibility.Collapsed : Visibility.Visible;
        if (on)
        {
            if (_prefs.VerticalTabsCompact)
            {
                VTabCol.MinWidth = 0;
                VTabCol.MaxWidth = double.PositiveInfinity;
                VTabCol.Width = new GridLength(56);
                VTabSplitter.Visibility = Visibility.Collapsed;
                VTabTitleText.Visibility = Visibility.Collapsed;
                VTabHorizontalBtn.Visibility = Visibility.Collapsed;
                VNewTabText.Visibility = Visibility.Collapsed;
                VNewTabBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
                VNewTabBtn.Padding = new Thickness(0);
                VTabList.ItemTemplate = (DataTemplate)FindResource("VTabCompactHeader");
                VTabCompactIcon.Data = (System.Windows.Media.Geometry)FindResource("IconChevronRight");
            }
            else
            {
                var w = Math.Clamp(_prefs.VerticalTabsWidth, 160, 380);
                VTabCol.MinWidth = 160;
                VTabCol.MaxWidth = 380;
                VTabCol.Width = new GridLength(w);
                VTabSplitter.Visibility = Visibility.Visible;
                VTabTitleText.Visibility = Visibility.Visible;
                VTabHorizontalBtn.Visibility = Visibility.Visible;
                VNewTabText.Visibility = Visibility.Visible;
                VNewTabBtn.HorizontalContentAlignment = HorizontalAlignment.Left;
                VNewTabBtn.Padding = new Thickness(10, 0, 10, 0);
                VTabList.ItemTemplate = (DataTemplate)FindResource("TabHeader");
                VTabCompactIcon.Data = (System.Windows.Media.Geometry)FindResource("IconChevronLeft");
            }
            if (VTabList.ItemsSource is null) VTabList.ItemsSource = _tabs;
            VTabList.SelectedItem = TabList.SelectedItem;
        }
        else
        {
            VTabSplitter.Visibility = Visibility.Collapsed;
            VTabCol.MinWidth = 0;
            VTabCol.MaxWidth = double.PositiveInfinity;
            VTabCol.Width = GridLength.Auto;
        }
    }

    private void VTabCompact_Click(object sender, RoutedEventArgs e)
    {
        _prefs.VerticalTabsCompact = !_prefs.VerticalTabsCompact;
        try { _prefs.Save(); } catch { }
        ApplyVerticalTabs();
    }

    private void VTabHorizontal_Click(object sender, RoutedEventArgs e) => ToggleVerticalTabs();

    private void VTabSplitter_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        if (!_prefs.VerticalTabsCompact && VTabCol.ActualWidth >= 150)
        {
            _prefs.VerticalTabsWidth = Math.Round(Math.Clamp(VTabCol.ActualWidth, 160, 380));
            try { _prefs.Save(); } catch { }
        }
    }

    private void ToggleVerticalTabs()
    {
        _prefs.VerticalTabs = !_prefs.VerticalTabs;
        try { _prefs.Save(); } catch { }
        ApplyVerticalTabs();
    }

    private void TabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        HideStatusBubble();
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
            else tab.View.Visibility = shown ? Visibility.Visible : tab.View.CoreWebView2 is null ? Visibility.Hidden : Visibility.Collapsed;
        }
        if (Current is { LazyUrl: not null } lazyActive) _ = EnsureTabLoadedAsync(lazyActive);
        ApplySplitLayout();
        RefreshGroupVisibility();
        if (e.RemovedItems.OfType<BrowserTab>().Any(t => t.InternalKey == "ayarlar")) ApplySettingsEffects();
        foreach (var gone in e.RemovedItems.OfType<BrowserTab>())
        {
            gone.LastActiveUtc = DateTime.UtcNow;
            if (gone.SplitPartner is { } half) half.LastActiveUtc = DateTime.UtcNow; // öbür yarı da az önce ekrandaydı, hemen uyutulmasın
            // Arka plandaki sekme daha az bellek kullanmaya çalışır (bölünmüş ekranda görünen eş hariç).
            if (gone.View.CoreWebView2 is { } bg && Current?.SplitPartner != gone) { try { bg.MemoryUsageTargetLevel = VetraMemoryUsageTargetLevel.Low; } catch { } }
        }
        if (Current is { } active && active.View.CoreWebView2 is { } fg)
        {
            try
            {
                fg.MemoryUsageTargetLevel = VetraMemoryUsageTargetLevel.Normal;
                if (active.IsSleeping) active.IsSleeping = false;
            }
            catch { }
        }
        RefreshChrome(forceAddress: true);

        foreach (var left in _permAsks.Select(a => a.Tab).Where(t => t != Current && t != Current?.SplitPartner).Distinct().ToList()) DismissPermissions(left);
        // Bölünmüş ekranda öbür yarıya tıklamak sekme değiştirmek sayılmaz: kaydedilmeyi bekleyen şifrenin teklifi kaybolmasın.
        var otherHalf = Current?.SplitPartner is { } visible && e.RemovedItems.Contains(visible);
        if (!otherHalf || _pending is null)
        {
            HideInfoBar();
            _pending = null; // bekleyen şifre başka sekmeye taşınmasın
            OfferDrmNotice(Current); // arka planda açılmış olabilir
        }
        HideFindBar();
        CloseSuggestions();
        HideFillPopup();

        // Sekme değişince (ya da biri kapanınca) odak sayfaya geçsin; yoksa klavye kısayolları sessizce durur.
        Dispatcher.BeginInvoke(() => { if (_dragging) return; if (Current is { Page: { } page }) page.Focus(); else Current?.View.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    private System.Drawing.Color ThemeBackground()
    {
        var c = FindResource("BgFrame") is System.Windows.Media.SolidColorBrush b ? b.Color : System.Windows.Media.Color.FromRgb(0x17, 0x18, 0x1C);
        return System.Drawing.Color.FromArgb(255, c.R, c.G, c.B);
    }

    /// <summary>Yeni sekme başlığı küçükten büyüyerek belirir.</summary>
    private void AnimateNewTab(BrowserTab tab)
    {
        if (!Anim.On || !_revealed) return; // açılışta gizliyken ilk sekme animasyonla gelmez (üst şerit sonradan beliriyordu)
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
        var view = new VetraWebView { Visibility = Visibility.Collapsed }; // başlatılmaz; yalnızca sekme yapısı bunu bekler
        var tab = new BrowserTab(view) { Page = page, InternalKey = key, Title = Loc.T(title) };
        Grid.SetColumnSpan(view, 3); Grid.SetColumnSpan(page, 3);
        ContentHost.Children.Add(view);
        ContentHost.Children.Add(page);
        _tabs.Add(tab);
        ApplyUiScale();
        TabList.SelectedItem = tab;
        AnimateNewTab(tab);
        return tab;
    }

    /// <summary>Ayarlar sekmesinde yapılan değişiklikler (arama motoru, izleme koruması) açık sayfalara uygulanır.</summary>
    private void ApplySettingsEffects()
    {
        ThemeManager.Apply(_prefs);
        foreach (Window w in Application.Current.Windows)
        {
            if (!w.AllowsTransparency) WindowStyling.Apply(w);
            if (w is MainWindow main) foreach (var t in main._tabs) t.RefreshThemeIcon();
        }
        AppNet.SilentMode = _prefs.SilentMode;
        ApplyToolbarPrefs();
        if (_prefs.ClearCookiesOnExit && AppState.CookieVaultActive) CookieKeeper.DeleteFiles();
        var background = ThemeBackground();
        foreach (var t in _tabs) try { t.View.DefaultBackgroundColor = background; } catch { }
        foreach (var tab in _tabs.Where(t => t.IsStartPage && t.View.CoreWebView2 is { } sc && !IsWebAddress(sc.Source))) ShowStartPage(tab); // yeni görünüm
        Omnibox.SearchTemplate = SearchEngines.TemplateFor(_prefs);
        foreach (var tab in _tabs)
            if (tab.View.CoreWebView2 is { } core)
            {
                ApplyTrackingPrevention(core);
                _ = ApplyPageProtectionAsync(tab, core);
                _ = ApplyMouseGesturesAsync(tab, core);
                if (IsWebAddress(core.Source))
                {
                    core.Settings.IsScriptEnabled = !_prefs.IsJsDisabledFor(HostOf(core.Source));
                    _ = ApplyForceDarkAsync(core);
                    ApplySiteZoom(tab, core);
                }
            }
        // Kalkanın kapalı olduğu siteler sekmelere eklenen betiğin içindedir: diğer pencerelerin sekmeleri de yenilenir.
        foreach (var other in Application.Current.Windows.OfType<MainWindow>().Where(w => w != this).ToList())
            foreach (var tab in other._tabs.ToList())
                if (tab.View.CoreWebView2 is { } core) { ApplyTrackingPrevention(core); _ = ApplyPageProtectionAsync(tab, core); }
        SyncWorkspacesFromSettings();
        SyncSidePanelsFromSettings();
        UpdateZoomIndicator();
    }

    /// <summary>Araç çubuğundaki isteğe bağlı düğmeler (koruma, şifreler, yer imi yıldızı) ayara göre gösterilir.</summary>
    private void ApplyToolbarPrefs()
    {
        ApplyChromeStyle();
        ApplyBookmarksBar();
        ApplyVerticalTabs();
        ApplySideRailVisibility();
        ShieldBtn.Visibility = _prefs.ShowShieldButton ? Visibility.Visible : Visibility.Collapsed;
        VaultBtn.Visibility = _prefs.ShowVaultButton ? Visibility.Visible : Visibility.Collapsed;
        StarBtn.Visibility = _prefs.ShowBookmarkStar ? Visibility.Visible : Visibility.Collapsed;
        static Visibility V(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        HomeBtn.Visibility = V(_prefs.ShowHomeButton);
        HistoryBtn.Visibility = V(_prefs.ShowHistoryButton);
        BookmarksBtn.Visibility = V(_prefs.ShowBookmarksButton);
        TranslateBtn.Visibility = V(_prefs.ShowTranslateButton);
        ExtensionsBtn.Visibility = V(_prefs.ShowExtensionsButton && !_isPrivate && !_appMode); // gizli pencerede uzantı yok
        PipBtn.Visibility = V(_prefs.ShowPipButton);
        ScreenshotBtn.Visibility = V(_prefs.ShowScreenshotButton);
        PrivateBtn.Visibility = V(_prefs.ShowPrivateButton && !_isPrivate);
        UpdateDownloadsButton();
    }

    /// <summary>
    /// Arayüz ölçeği: Vetra'nın kendi arayüzü (menüler, sekmeler, ayarlar) büyür/küçülür, web sayfaları %100 kalır.
    /// Chromium penceresi ölçeği uygulamadığı için sayfa alanına ters ölçek verilir; Vetra'nın kendi sayfaları (ayarlar vb.) ayrıca ölçeklenir.
    /// </summary>
    private void ApplyUiScale()
    {
        var s = _prefs.UiScale is >= 50 and <= 200 ? _prefs.UiScale / 100.0 : 1.0;
        var scaled = Math.Abs(s - 1.0) > 0.001;
        System.Windows.Media.Transform Fwd() => scaled ? new System.Windows.Media.ScaleTransform(s, s) : System.Windows.Media.Transform.Identity;
        if (Content is FrameworkElement shell) shell.LayoutTransform = Fwd();
        ContentInnerBorder.LayoutTransform = scaled ? new System.Windows.Media.ScaleTransform(1 / s, 1 / s) : System.Windows.Media.Transform.Identity;
        foreach (var t in _tabs)
            if (t.Page is FrameworkElement pg) pg.LayoutTransform = Fwd();
    }

    private void ApplyChromeStyle()
    {
        var (tabH, addrH, tbPad, newTabMargin) = _prefs.UiDensity switch
        {
            "compact" => (34.0, 30.0, new Thickness(6, 4, 6, 4), new Thickness(4, 2, 0, 0)),
            "comfortable" => (46.0, 40.0, new Thickness(10, 8, 10, 9), new Thickness(6, 8, 0, 0)),
            _ => (42.0, 36.0, new Thickness(8, 6, 8, 7), new Thickness(6, 6, 0, 0)),
        };

        ApplyUiScale();

        TabStrip.Height = tabH;
        if (System.Windows.Shell.WindowChrome.GetWindowChrome(this) is { } wc) wc.CaptionHeight = tabH;
        ToolbarBar.Padding = tbPad;
        AddressPill.Height = addrH;
        NewTabBtn.Margin = newTabMargin;

        AddressPill.CornerRadius = _prefs.AddressBarStyle switch
        {
            "square" => new CornerRadius(5),
            "rounded" => new CornerRadius(11),
            _ => new CornerRadius(addrH / 2.0),
        };

        var unified = _prefs.UiStyle is "studio" or "zen" or "floating" or "editorial";
        var gamer = _prefs.UiStyle == "gamer";
        var accentBrush = (System.Windows.Media.Brush)FindResource("Accent");
        var borderBrush = (System.Windows.Media.Brush)FindResource("Border");

        AddressPill.MaxWidth = _prefs.UiStyle switch
        {
            "zen" => 640,
            "floating" => 680,
            "editorial" => 720,
            _ => double.PositiveInfinity,
        };
        AddressPill.HorizontalAlignment = HorizontalAlignment.Stretch;

        ToolbarBar.Background = (System.Windows.Media.Brush)FindResource(unified ? "BgFrame" : "BgToolbar");
        ToolbarBar.BorderBrush = gamer ? accentBrush : borderBrush;
        ToolbarBar.BorderThickness = gamer ? new Thickness(0, 0, 0, 1.5)
            : _prefs.UiStyle == "classic" ? new Thickness(0, 0, 0, 1) : new Thickness(0);
        VTabPanel.BorderBrush = gamer ? accentBrush : borderBrush;
        VTabPanel.BorderThickness = unified ? new Thickness(0) : new Thickness(0, 0, 1, 0);

        var framed = _prefs.ContentFrame && !_fullscreen && !_appMode;
        if (framed)
        {
            ContentFrameBorder.Padding = _prefs.VerticalTabs ? new Thickness(2, 0, 8, 8) : new Thickness(8, 0, 8, 8);
            ContentInnerBorder.BorderBrush = gamer ? accentBrush : borderBrush;
            ContentInnerBorder.BorderThickness = new Thickness(gamer ? 1.5 : 1);
            ContentInnerBorder.CornerRadius = new CornerRadius(gamer ? 6 : 10);
        }
        else
        {
            ContentFrameBorder.Padding = new Thickness(0);
            ContentInnerBorder.BorderThickness = new Thickness(0);
            ContentInnerBorder.CornerRadius = new CornerRadius(0);
        }
    }

    private void Home_Click(object sender, RoutedEventArgs e) => GoHome();
    private void Translate_Click(object sender, RoutedEventArgs e) => ShowTranslatePopup(TranslateBtn);
    private void Pip_Click(object sender, RoutedEventArgs e) => _ = PictureInPictureAsync();
    private void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(ScreenshotBtn) || CurrentCore is null) return;
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        PopupWindow? popup = null;
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(new TextBlock { Text = Loc.T("Ekran görüntüsü"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), Margin = new Thickness(4, 0, 4, 8) });
        Button Opt(string label, Action action, bool enabled = true)
        {
            var b = new Button { Content = Loc.T(label), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 0, 6), HorizontalContentAlignment = HorizontalAlignment.Left, IsEnabled = enabled };
            b.Click += (_, _) => { popup?.CloseOnce(); action(); };
            return b;
        }
        root.Children.Add(Opt("Görünen alan", () => _ = SaveScreenshotAsync()));
        root.Children.Add(Opt("Tam sayfa (kaydırmalı)", () => _ = SaveFullPageScreenshotAsync(), CurrentCore is not null && IsWebAddress(CurrentCore.Source)));
        popup = new PopupWindow(this, ScreenshotBtn, root, 240);
        _ = popup.ShowAsync();
    }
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
            var item = new MenuItem { Header = Loc.T(header), Icon = glyph, MinWidth = 220 };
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

    private void NewTab_RightClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var menu = new ContextMenu { PlacementTarget = NewTabBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string icon, string text, Action a, bool enabled = true)
        {
            var glyph = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource(icon), Width = 14, Height = 14, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            };
            var mi = new MenuItem { Header = Loc.T(text), Icon = glyph, IsEnabled = enabled, MinWidth = 220 };
            mi.Click += (_, _) => a();
            menu.Items.Add(mi);
        }
        Add("IconPlus", "Yeni sekme", () => _ = AddTabAsync(null));
        Add("IconIncognitoTab", "Yeni tek kullanımlık sekme", () => _ = AddTabAsync(null, disposable: true), !_isPrivate);
        Add("IconRefresh", "Son kapatılanı aç", ReopenClosedTab, _closedTabs.Count > 0);
        menu.IsOpen = true;
    }

    /// <summary>Sekmeye orta tıklamak onu kapatır.</summary>
    // ---- Brave/Chrome tarzı sekme sürükle-bırak: imleçle birlikte akıcı kayma; şerit dışına çekilince anında canlı pencere açılıp sürüklenir.

    private Point _dragStartPoint;
    private Point _dragAnchor;
    private BrowserTab? _dragCandidate;
    private BrowserTab? _dragTab;
    private ListBox? _dragListBox;
    private FrameworkElement? _dragContainer;
    private System.Windows.Media.TranslateTransform? _dragTransform;
    private Window? _dragGhost;
    private bool _dragging;

    private static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T) d = System.Windows.Media.VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private void TabList_DragStart(object sender, MouseButtonEventArgs e)
    {
        FinishTabDrag();
        if (sender is not ListBox listBox) return;
        if (e.OriginalSource is not DependencyObject source || FindAncestor<Button>(source) is not null) return; // kapat / ses / grup düğmeleri
        if (ItemsControl.ContainerFromElement(listBox, source) is ListBoxItem { DataContext: BrowserTab tab })
        {
            _dragCandidate = tab;
            _dragListBox = listBox;
            _dragStartPoint = e.GetPosition(listBox);
        }
    }

    private void TabList_DragMove(object sender, MouseEventArgs e)
    {
        if (sender is not ListBox listBox || !ReferenceEquals(listBox, _dragListBox)) return;
        if (e.LeftButton != MouseButtonState.Pressed) { TabList_DragEnd(sender, null!); return; }

        var pos = e.GetPosition(listBox);
        if (!_dragging)
        {
            if (_dragCandidate is null) return;
            var startDelta = pos - _dragStartPoint;
            if (Math.Abs(startDelta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(startDelta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

            _dragTab = _dragCandidate;
            _dragCandidate = null;
            _dragging = true;
            _dragAnchor = pos;
            listBox.SelectedItem = _dragTab;
            AttachDragContainer(listBox, _dragTab);
            Mouse.Capture(listBox);
        }

        if (_dragTab is null) { FinishTabDrag(); return; }
        var isVertical = ReferenceEquals(listBox, VTabList);

        var pulledOut = isVertical
            ? pos.X < -36 || pos.X > listBox.ActualWidth + 36
            : pos.Y < -36 || pos.Y > listBox.ActualHeight + 36;

        if (pulledOut && !_dragTab.IsDisposable && _dragTab.Page is null)
        {
            if (_dragContainer is not null) _dragContainer.Opacity = 0.35;
            if (_dragTransform is not null) _dragTransform.X = _dragTransform.Y = 0;
            UpdateDragGhost(_dragTab);
            return;
        }

        CloseDragGhost();
        if (_dragContainer is not null) _dragContainer.Opacity = 1.0;

        // Şerit içinde akıcı kaydırma ve sıra değiştirme
        var deltaCoord = isVertical ? pos.Y - _dragAnchor.Y : pos.X - _dragAnchor.X;
        var limit = isVertical ? Math.Max(40, listBox.ActualHeight) : Math.Max(40, listBox.ActualWidth);
        deltaCoord = Math.Clamp(deltaCoord, -limit, limit);
        if (_dragTransform is not null)
        {
            if (isVertical) _dragTransform.Y = deltaCoord;
            else _dragTransform.X = deltaCoord;
        }

        var from = _tabs.IndexOf(_dragTab);
        if (from < 0) return;
        var step = deltaCoord > 0 ? 1 : deltaCoord < 0 ? -1 : 0;
        if (step == 0) return;

        var target = from + step;
        var pinned = _tabs.Count(t => t.IsPinned);
        var minIdx = _dragTab.IsPinned ? 0 : pinned;
        var maxIdx = _dragTab.IsPinned ? Math.Max(0, pinned - 1) : _tabs.Count - 1;
        while (target >= minIdx && target <= maxIdx && _tabs[target].IsHiddenInStrip) target += step;
        if (target < minIdx || target > maxIdx) return;

        if (listBox.ItemContainerGenerator.ContainerFromIndex(target) is not FrameworkElement neighbor) return;
        var nSize = isVertical ? neighbor.ActualHeight : neighbor.ActualWidth;
        if (nSize <= 0 || Math.Abs(deltaCoord) < nSize * 0.55) return;

        _tabs.Move(from, target);
        listBox.UpdateLayout();
        if (isVertical) _dragAnchor.Y += step * nSize;
        else _dragAnchor.X += step * nSize;
        AttachDragContainer(listBox, _dragTab);
        if (_dragTransform is not null)
        {
            var newDelta = isVertical ? pos.Y - _dragAnchor.Y : pos.X - _dragAnchor.X;
            if (isVertical) _dragTransform.Y = newDelta;
            else _dragTransform.X = newDelta;
        }
    }

    private void UpdateDragGhost(BrowserTab tab)
    {
        if (!NativeScreen.TryGetCursor(out var pixels)) return;
        var cursorDip = NativeScreen.ToDip(this, pixels);

        if (_dragGhost is null)
        {
            System.Windows.Media.Brush Res(string key) => (System.Windows.Media.Brush)FindResource(key);
            var tabBar = new Border
            {
                Background = Res("BgToolbar"),
                BorderBrush = Res("Border"),
                BorderThickness = new Thickness(1, 1, 1, 0),
                CornerRadius = new CornerRadius(10, 10, 0, 0),
                Padding = new Thickness(10, 7, 12, 7),
            };
            var tabStack = new StackPanel();
            tabStack.Children.Add(new Border { Height = 2, Background = Res("Accent"), CornerRadius = new CornerRadius(1), Margin = new Thickness(0, 0, 0, 6) });
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (tab.Favicon is not null)
            {
                var img = new Image { Source = tab.Favicon, Width = 15, Height = 15, Margin = new Thickness(0, 0, 8, 0) };
                System.Windows.Media.RenderOptions.SetBitmapScalingMode(img, System.Windows.Media.BitmapScalingMode.HighQuality);
                row.Children.Add(img);
            }
            else
            {
                row.Children.Add(new System.Windows.Shapes.Path
                {
                    Data = (System.Windows.Media.Geometry)FindResource("IconGlobe"),
                    Fill = Res("FgMuted"), Width = 14, Height = 14, Stretch = System.Windows.Media.Stretch.Uniform,
                    Margin = new Thickness(0, 0, 8, 0),
                });
            }
            row.Children.Add(new TextBlock
            {
                Text = tab.DisplayTitle, Foreground = Res("Fg"), FontSize = 12.5, FontWeight = FontWeights.SemiBold,
                MaxWidth = 175, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            });
            tabStack.Children.Add(row);
            tabBar.Child = tabStack;

            var previewBody = new Border
            {
                Height = 38,
                Background = Res("BgFrame"),
                BorderBrush = Res("Border"),
                BorderThickness = new Thickness(1, 0, 1, 1),
                CornerRadius = new CornerRadius(0, 0, 10, 10),
            };
            var card = new StackPanel { Width = 230, Opacity = 0.92, Margin = new Thickness(10) };
            card.Children.Add(tabBar);
            card.Children.Add(previewBody);
            card.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 18, ShadowDepth = 5, Opacity = 0.45, Color = System.Windows.Media.Colors.Black,
            };

            _dragGhost = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = System.Windows.Media.Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = false,
                IsHitTestVisible = false,
                SizeToContent = SizeToContent.WidthAndHeight,
                Content = card,
            };
            _dragGhost.Show();
        }
        _dragGhost.Left = cursorDip.X - 90;
        _dragGhost.Top = cursorDip.Y - 20;
    }

    private void CloseDragGhost()
    {
        if (_dragGhost is null) return;
        try { _dragGhost.Close(); } catch { }
        _dragGhost = null;
    }

    private void AttachDragContainer(ListBox listBox, BrowserTab tab)
    {
        var next = listBox.ItemContainerGenerator.ContainerFromItem(tab) as FrameworkElement;
        if (!ReferenceEquals(_dragContainer, next) && _dragContainer is not null)
        {
            _dragContainer.Opacity = 1.0;
            _dragContainer.RenderTransform = null;
            Panel.SetZIndex(_dragContainer, 0);
        }
        _dragContainer = next;
        if (_dragContainer is not null)
        {
            _dragTransform ??= new System.Windows.Media.TranslateTransform();
            _dragContainer.RenderTransform = _dragTransform;
            Panel.SetZIndex(_dragContainer, 100);
        }
    }

    private void TabList_DragEnd(object sender, MouseButtonEventArgs? e)
    {
        var tab = _dragTab;
        var lb = _dragListBox;
        var wasPulledOut = _dragGhost is not null;
        var isVertical = lb is not null && ReferenceEquals(lb, VTabList);
        var endedOutsideDisposable = false;
        if (tab is { IsDisposable: true } && lb is not null && e is not null)
        {
            var pos = e.GetPosition(lb);
            endedOutsideDisposable = isVertical
                ? pos.X < -36 || pos.X > lb.ActualWidth + 36
                : pos.Y < -36 || pos.Y > lb.ActualHeight + 36;
        }
        FinishTabDrag();

        if (endedOutsideDisposable)
        {
            ShowToast("Tek kullanımlık sekmeler başka pencereye taşınamaz.");
            return;
        }
        if (!wasPulledOut || tab is null || tab.Page is not null) return;
        if (!NativeScreen.TryGetCursor(out var pixels)) return;

        string? url = tab.View.CoreWebView2 is { } core && IsWebAddress(core.Source) ? core.Source : null;
        var cursorDip = NativeScreen.ToDip(this, pixels);

        // Başka bir Vetra penceresinin üzerine bırakıldıysa sekme oraya taşınır (aynı tür pencere: gizli ile normal karışmaz).
        foreach (var other in Application.Current.Windows.OfType<MainWindow>())
        {
            if (other == this || other._isPrivate != _isPrivate || !NativeScreen.WindowContains(other, pixels)) continue;
            other.OpenFromOutside(url is null ? Array.Empty<string?>() : new string?[] { url }, tab.ContainerName);
            CloseTab(tab);
            return;
        }

        if (_tabs.Count <= 1)
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            var maxLeft = Math.Max(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 200);
            var maxTop = Math.Max(SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 120);
            Left = Math.Clamp(cursorDip.X - 140, SystemParameters.VirtualScreenLeft, maxLeft);
            Top = Math.Clamp(cursorDip.Y - 20, SystemParameters.VirtualScreenTop, maxTop);
            return;
        }

        var window = new MainWindow(_isPrivate, url, cursorDip, tab.ContainerName);
        window.Show();
        window.Activate();
        CloseTab(tab);
    }

    private void TabList_DragCancel(object sender, MouseEventArgs e) => FinishTabDrag();

    private void FinishTabDrag()
    {
        CloseDragGhost();
        var lb = _dragListBox;
        if (_dragContainer is not null)
        {
            _dragContainer.Opacity = 1.0;
            _dragContainer.RenderTransform = null;
            Panel.SetZIndex(_dragContainer, 0);
        }
        _dragContainer = null;
        _dragTransform = null;
        _dragCandidate = null;
        _dragTab = null;
        _dragListBox = null;
        _dragging = false;
        if (lb is not null && Mouse.Captured == lb) Mouse.Capture(null);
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

    /// <summary>Sağ tık yalnızca menüyü açar, sekmeyi değiştirmez; değiştirince "Etkin sekmeyle yan yana böl" hiç görünmüyordu.</summary>
    private void TabList_RightDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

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
            var item = new MenuItem { Header = Loc.T(header), Icon = glyph, IsEnabled = enabled, MinWidth = 240 };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        var core = tab.View.CoreWebView2!;
        var index = _tabs.IndexOf(tab);
        Item("IconPlus", "Sağa yeni sekme", async () =>
        {
            await AddTabAsync(null, tab.IsDisposable, tab.ContainerName, tab.DisposableProfile);
            var from = _tabs.Count - 1;
            if (from > index + 1 && from < _tabs.Count) _tabs.Move(from, index + 1);
        });
        menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        Item("IconRefresh", "Yeniden yükle", () => core?.Reload(), core is not null);
        Item("IconCopy", "Sekmeyi çoğalt", () => { if (IsWebAddress(core?.Source)) _ = AddTabAsync(core!.Source, tab.IsDisposable, tab.ContainerName, tab.DisposableProfile); }, IsWebAddress(core?.Source));
        if (tab != Current && tab.Page is null && Current is { Page: null })
            Item("IconSplit", "Etkin sekmeyle yan yana böl", () => SplitWithTab(tab));
        Item("IconPin", tab.IsPinned ? "Sabitlemeyi kaldır" : "Sekmeyi sabitle", () => TogglePin(tab));

        var groupMenu = new MenuItem
        {
            Header = Loc.T("Gruba ekle"),
            Icon = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource("IconGroup"), Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            },
            MinWidth = 240,
        };
        var existingGroups = _tabs.Where(t => t.HasGroup)
            .GroupBy(t => t.GroupName!, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (Name: g.First().GroupName!, Color: g.First().GroupColor ?? BrowserTab.GroupColors[0].Hex))
            .ToList();
        foreach (var g in existingGroups)
        {
            var gName = g.Name;
            var gColor = g.Color;
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 10, Height = 10,
                Fill = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(gColor)),
            };
            var gi = new MenuItem { Header = gName, Icon = dot, MinWidth = 200 };
            gi.Click += (_, _) => AssignTabGroup(tab, gName, gColor);
            groupMenu.Items.Add(gi);
        }
        if (existingGroups.Count > 0) groupMenu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        var newGroupItem = new MenuItem { Header = Loc.T("Yeni grup…"), MinWidth = 200 };
        newGroupItem.Click += (_, _) => CreateAndAssignTabGroup(tab);
        groupMenu.Items.Add(newGroupItem);
        menu.Items.Add(groupMenu);

        _prefs.EnsureWorkspaces();
        if (_prefs.Workspaces.Count > 1)
        {
            var wsMenu = new MenuItem
            {
                Header = Loc.T("Çalışma alanına taşı"),
                Icon = new System.Windows.Shapes.Path
                {
                    Data = (System.Windows.Media.Geometry)FindResource("IconSidebar"),
                    Width = 15,
                    Height = 15,
                    Stretch = System.Windows.Media.Stretch.Uniform,
                    Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
                },
                MinWidth = 240,
            };
            foreach (var ws in _prefs.Workspaces)
            {
                var wId = ws.Id;
                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 10,
                    Height = 10,
                    Fill = BrushFromHex(ws.Color, (System.Windows.Media.Brush)FindResource("Accent")),
                };
                var wi = new MenuItem
                {
                    Header = WorkspaceDisplayName(ws),
                    Icon = dot,
                    IsEnabled = !string.Equals(tab.Workspace, wId, StringComparison.Ordinal),
                    MinWidth = 200,
                };
                wi.Click += (_, _) => MoveTabToWorkspace(tab, wId);
                wsMenu.Items.Add(wi);
            }
            menu.Items.Add(wsMenu);
        }

        if (tab.HasGroup)
        {
            var gName = tab.GroupName!;
            var gColor = tab.GroupColor ?? BrowserTab.GroupColors[0].Hex;
            var isCollapsed = _collapsedGroups.Contains(gName);
            Item("IconPlus", "Grupta yeni sekme aç", () => _ = AddTabInGroupAsync(gName, gColor));
            Item("IconGroup", isCollapsed ? "Grubu aç" : "Grubu daralt", () => ToggleGroupCollapse(gName));
            Item("IconSettings", "Grubu düzenle…", () => EditTabGroup(gName, gColor));
            Item("IconClose", "Gruptan çıkar", () => { tab.GroupName = null; tab.GroupColor = null; RefreshGroupVisibility(); });
            Item("IconClose", "Grubu dağıt", () => UngroupAll(gName));
            Item("IconClose", "Grubu kapat", () => CloseTabGroup(gName));
        }

        Item(core?.IsMuted == true ? "IconVolume" : "IconMute", core?.IsMuted == true ? "Sitenin sesini aç" : "Sitenin sesini kapat",
            () => { if (core is not null) core.IsMuted = !core.IsMuted; }, core is not null);
        var tabUrl = core?.Source;
        Item("IconStar", tabUrl is not null && _bookmarks.Contains(tabUrl) ? "Yer imini kaldır" : "Sekmeyi yer imlerine ekle",
            () => { _bookmarks.Toggle(tabUrl!, string.IsNullOrWhiteSpace(tab.Title) ? tabUrl! : tab.Title); UpdateStar(); if (_prefs.ShowBookmarksBar) RebuildBookmarksBar(); },
            IsWebAddress(tabUrl) && !tab.NoTrace);
        menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        Item("IconClose", "Sekmeyi kapat", () => CloseTab(tab));
        Item("IconClose", "Diğer sekmeleri kapat", () => { foreach (var t in _tabs.Where(t => t != tab && !t.IsPinned).ToList()) CloseTab(t); }, _tabs.Count > 1);
        Item("IconClose", "Sağdaki sekmeleri kapat", () => { foreach (var t in _tabs.Skip(index + 1).Where(t => !t.IsPinned).ToList()) CloseTab(t); }, index < _tabs.Count - 1);
        if (_closedTabs.Count > 0)
        {
            menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
            Item("IconRefresh", "Kapatılan sekmeyi yeniden aç", ReopenClosedTab);
        }
        menu.Opened += (_, _) => Anim.FadeIn(menu, -4, 140);
        menu.IsOpen = true;
    }

    private readonly HashSet<string> _collapsedGroups = new(StringComparer.CurrentCultureIgnoreCase);

    private void GroupDot_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: BrowserTab tab } && !string.IsNullOrEmpty(tab.GroupName))
            ToggleGroupCollapse(tab.GroupName);
    }

    private void GroupDot_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not BrowserTab tab || !tab.HasGroup) return;
        e.Handled = true;

        var gName = tab.GroupName!;
        var gColor = tab.GroupColor ?? BrowserTab.GroupColors[0].Hex;
        var isCollapsed = _collapsedGroups.Contains(gName);

        var menu = new ContextMenu { PlacementTarget = fe, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.SetValue(Grid.IsSharedSizeScopeProperty, true);
        void Item(string icon, string header, Action action)
        {
            var glyph = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource(icon),
                Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            };
            var item = new MenuItem { Header = Loc.T(header), Icon = glyph, MinWidth = 220 };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Item("IconGroup", isCollapsed ? "Grubu aç" : "Grubu daralt", () => ToggleGroupCollapse(gName));
        Item("IconPlus", "Grupta yeni sekme aç", () => _ = AddTabInGroupAsync(gName, gColor));
        Item("IconSettings", "Grubu düzenle…", () => EditTabGroup(gName, gColor));
        menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        Item("IconClose", "Grubu dağıt", () => UngroupAll(gName));
        Item("IconClose", "Grubu kapat", () => CloseTabGroup(gName));
        menu.Opened += (_, _) => Anim.FadeIn(menu, -4, 140);
        menu.IsOpen = true;
    }

    private async Task AddTabInGroupAsync(string groupName, string groupColor)
    {
        await AddTabAsync(null);
        if (_tabs.LastOrDefault() is { } added)
        {
            _collapsedGroups.Remove(groupName);
            AssignTabGroup(added, groupName, groupColor);
        }
    }

    private void EditTabGroup(string oldName, string oldColor)
    {
        if (ShowGroupDialog("Grubu düzenle", oldName, oldColor) is not { } result) return;
        foreach (var t in _tabs)
        {
            if (string.Equals(t.GroupName, oldName, StringComparison.CurrentCultureIgnoreCase))
            {
                t.GroupName = result.Name;
                t.GroupColor = result.Hex;
            }
        }
        if (_collapsedGroups.Remove(oldName)) _collapsedGroups.Add(result.Name);
        RefreshGroupVisibility();
    }

    private void UngroupAll(string groupName)
    {
        foreach (var t in _tabs)
        {
            if (string.Equals(t.GroupName, groupName, StringComparison.CurrentCultureIgnoreCase))
            {
                t.GroupName = null;
                t.GroupColor = null;
            }
        }
        _collapsedGroups.Remove(groupName);
        RefreshGroupVisibility();
    }

    private void CloseTabGroup(string groupName)
    {
        foreach (var t in _tabs.Where(t => !t.IsPinned && string.Equals(t.GroupName, groupName, StringComparison.CurrentCultureIgnoreCase)).ToList())
            CloseTab(t);
    }

    private void ToggleGroupCollapse(string groupName)
    {
        if (!_collapsedGroups.Add(groupName)) _collapsedGroups.Remove(groupName);
        RefreshGroupVisibility();
    }

    private void RefreshGroupVisibility()
    {
        var counts = new Dictionary<string, int>(StringComparer.CurrentCultureIgnoreCase);
        var firstSeen = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var t in _tabs)
            if (!t.IsHiddenByWorkspace && !string.IsNullOrEmpty(t.GroupName))
                counts[t.GroupName] = counts.GetValueOrDefault(t.GroupName) + 1;

        var active = Current;
        foreach (var t in _tabs)
        {
            if (t.IsHiddenByWorkspace || string.IsNullOrEmpty(t.GroupName))
            {
                t.GroupBadge = null;
                t.IsHiddenByGroup = false;
                continue;
            }
            var collapsed = _collapsedGroups.Contains(t.GroupName);
            var isFirst = firstSeen.Add(t.GroupName);
            var count = counts[t.GroupName];
            t.GroupBadge = isFirst ? (collapsed ? $"▸ {t.GroupName} ({count})" : $"{t.GroupName} ({count})") : null;
            t.IsHiddenByGroup = collapsed && !isFirst && t != active && active?.SplitPartner != t;
        }
    }

    private void AssignTabGroup(BrowserTab tab, string name, string colorHex)
    {
        tab.GroupName = name;
        tab.GroupColor = colorHex;
        // Sekmeyi aynı gruptaki diğer sekmelerin yanına getir (sabitlenmiş bölgenin dışına çıkmadan).
        var from = _tabs.IndexOf(tab);
        var pinned = _tabs.Count(t => t.IsPinned);
        var lastSibling = -1;
        for (var i = 0; i < _tabs.Count; i++)
        {
            if (_tabs[i] != tab && _tabs[i].IsPinned == tab.IsPinned && string.Equals(_tabs[i].GroupName, name, StringComparison.CurrentCultureIgnoreCase))
                lastSibling = i;
        }
        if (lastSibling >= 0)
        {
            var target = from < lastSibling ? lastSibling : lastSibling + 1;
            if (tab.IsPinned) target = Math.Min(target, Math.Max(0, pinned - 1));
            else target = Math.Max(target, pinned);
            if (target != from && target >= 0 && target < _tabs.Count) _tabs.Move(from, target);
        }
        RefreshGroupVisibility();
    }

    private void CreateAndAssignTabGroup(BrowserTab tab)
    {
        if (ShowGroupDialog("Yeni grup", "", BrowserTab.GroupColors[0].Hex) is { } result)
            AssignTabGroup(tab, result.Name, result.Hex);
    }

    private (string Name, string Hex)? ShowGroupDialog(string title, string initialName, string initialColor)
    {
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        var box = new TextBox { Text = initialName, Margin = new Thickness(0, 6, 0, 14), MaxLength = 40 };
        var selectedHex = string.IsNullOrWhiteSpace(initialColor) ? BrowserTab.GroupColors[0].Hex : initialColor;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 16) };
        var borders = new List<(Border B, string Hex)>();
        void SelectColor(string hex)
        {
            selectedHex = hex;
            foreach (var (b, h) in borders)
                b.BorderBrush = h.Equals(hex, StringComparison.OrdinalIgnoreCase) ? Res("Fg") : System.Windows.Media.Brushes.Transparent;
        }
        foreach (var (cname, hex) in BrowserTab.GroupColors)
        {
            var h = hex;
            var sw = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
                Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(2),
                Background = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(h)),
                Cursor = Cursors.Hand,
                ToolTip = Loc.T(cname),
            };
            sw.MouseLeftButtonUp += (_, _) => SelectColor(h);
            borders.Add((sw, h));
            swatches.Children.Add(sw);
        }
        SelectColor(selectedHex);

        var ok = new Button { Content = Loc.T("Tamam"), IsDefault = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 4, 8, 0) };
        var cancel = new Button { Content = Loc.T("Vazgeç"), IsCancel = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 4, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = Loc.T("Grup adı"), Foreground = Res("FgMuted") });
        panel.Children.Add(box);
        panel.Children.Add(new TextBlock { Text = Loc.T("Grup rengi"), Foreground = Res("FgMuted") });
        panel.Children.Add(swatches);
        panel.Children.Add(buttons);

        (string Name, string Hex)? output = null;
        var w = new Window
        {
            Title = Loc.T(title), Content = panel, Width = 360, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        ok.Click += (_, _) =>
        {
            var gName = box.Text.Trim();
            if (gName.Length == 0) return;
            output = (gName, selectedHex);
            w.DialogResult = true;
        };
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? output : null;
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
