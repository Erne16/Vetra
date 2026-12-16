using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Vetra;

public partial class MainWindow : Window
{
    // Sayfa içindeyken de tarayıcı kısayollarının çalışması için her sayfaya enjekte edilir.
    // Sayfa yalnızca önceden tanımlı kısa komut adları gönderebilir.
    private const string KeyScript = """
        (function () {
          // Gönderme işlevi betik başlarken yakalanır: sayfa sonradan window.chrome.webview.postMessage'ı değiştirip
          // gizli anahtarı dinleyemesin.
          var post = window.chrome.webview.postMessage.bind(window.chrome.webview);
          addEventListener('keydown', function (e) {
            // Sayfa betiklerinin uydurduğu (sentetik) tuş olayları tarayıcı komutu tetikleyemez.
            if (!e.isTrusted) return;
            var k = (e.key || '').toLowerCase(), c = e.ctrlKey || e.metaKey, s = e.shiftKey, a = e.altKey,
                m = null, pass = false;
            if (c && !a && !s) {
              if (k === 't') m = 'newtab';
              else if (k === 'w' || k === 'f4') m = 'closetab';
              else if (k === 'l' || k === 'e') m = 'address';
              else if (k === 'd') m = 'bookmark';
              else if (k === 'h') m = 'history';
              else if (k === ',') m = 'settings';
              else if (k === 'tab' || k === 'pagedown') m = 'nexttab';
              else if (k === 'pageup') m = 'prevtab';
              else if (k === 'n') m = 'newwindow';
              else if (k === 'p') m = 'print';
              else if (k === 'k') m = 'palette';
              else if (k === 's') m = 'savepage';
              else if (k === 'u') m = 'viewsource';
              else if (k === 'f') m = 'find';
              else if (k === 'j') m = 'downloads';
              else if (k === 'f5') m = 'hardreload';
              else if (k.length === 1 && k >= '1' && k <= '9') m = 'tab' + k;
            } else if (c && s && !a) {
              if (k === 'tab') m = 'prevtab';
              else if (k === 'o') m = 'bookmarks';
              else if (k === 'b') m = 'bookmarksbar';
              else if (k === 'n') m = 'privatewindow';
              else if (k === 't') m = 'reopentab';
              else if (k === 'r') m = 'hardreload';
              else if (k === 'w') m = 'closewindow';
              else if (k === 'i' || k === 'j') m = 'devtools';
              else if (k === 'c') m = 'copyurl';
              else if (k === 'delete') m = 'cleardata';
            } else if (a && !c && !s) {
              if (k === 'arrowleft') m = 'back';
              else if (k === 'arrowright') m = 'forward';
              else if (k === 'd') m = 'address';
              else if (k === 'home') m = 'home';
            } else if (c && a && !s) {
              if (k.length === 1 && k >= '1' && k <= '9') m = 'ws' + k;
            } else if (!c && !a && !s) {
              if (k === 'f6') m = 'address';
              else if (k === 'f11') m = 'fullscreen';
              else if (k === 'f12') m = 'devtools';
              else if (k === 'escape') { m = 'stop'; pass = true; } // Esc sayfada da çalışsın: engellenmez
            }
            if (m) {
              if (!pass) e.preventDefault();
              post('__T__|' + m);
            }
          }, true);
          addEventListener('click', function (e) {
            if (!e.isTrusted || e.button !== 0 || !e.altKey || e.ctrlKey || e.shiftKey || e.metaKey) return;
            var el = e.target && e.target.closest ? e.target.closest('a[href]') : null;
            if (!el || !el.href) return;
            if (/^https?:\/\//i.test(el.href)) {
              e.preventDefault();
              e.stopPropagation();
              post('__T__|glance|' + el.href);
            }
          }, true);
        })();
        """;

    private readonly ObservableCollection<BrowserTab> _tabs = new();
    private readonly BookmarkStore _bookmarks = AppState.Bookmarks;
    private readonly HistoryStore _history = AppState.History;
    private readonly Prefs _prefs = AppState.Settings;
    private readonly FilterEngine _filters = AppState.Filters;
    private readonly HashSet<string> _httpAllowed = new(StringComparer.OrdinalIgnoreCase); // oturum boyunca "HTTP ile devam" denen siteler
    private readonly bool _isPrivate;
    private readonly string? _privateFolder;
    private bool _exitCleanupDone;
    private CoreWebView2Environment? _env;

    /// <summary>XAML başlangıcı için: normal pencere.</summary>
    public MainWindow() : this(false) { }

    // Sekme pencere dışına sürüklenip bırakılınca açılan yeni pencere: açılacak adres, imleç konumu (WPF birimi) ve konteyner adı.
    private readonly string? _startUrl;
    private readonly Point? _startAt;
    private readonly string? _startContainer;
    private readonly bool _appMode;

    public MainWindow(bool isPrivate, string? startUrl = null, Point? startAt = null, string? startContainer = null, bool appMode = false)
    {
        _isPrivate = isPrivate;
        _startUrl = startUrl;
        _startAt = startAt;
        _startContainer = isPrivate ? null : startContainer;
        _appMode = appMode && !isPrivate && startUrl is not null;
        // Gizli pencere her seferinde geçici ve ayrı bir veri klasörü kullanır; kapanınca silinir.
        if (isPrivate) _privateFolder = Path.Combine(Path.GetTempPath(), "Vetra-private-" + Guid.NewGuid().ToString("N"));
        InitializeComponent();
        TabList.ItemsSource = _tabs;
        StateChanged += (_, _) => OnWindowStateChanged();
        Deactivated += (_, _) => { CloseSuggestions(); HideFillPopup(); };
        RestorePlacement();
        OnWindowStateChanged(); // büyütülmüş açılışta düğme simgesi ve kenar payı doğru olsun
        AppState.HookVault(); // kasanın otomatik kilidi (boşta kalma, oturum kilidi, uyku)
        _onVaultLocked = () => Dispatcher.BeginInvoke(() =>
        {
            _pending = null;
            _pendingTimer?.Stop();
            HideFillPopup();
            HideInfoBar();
        });
        AppState.Vault.Locked += _onVaultLocked;
        PrivateBadge.Visibility = isPrivate ? Visibility.Visible : Visibility.Collapsed;
        if (isPrivate)
        {
            // Gizli pencere: sekme şeridi ve başlık çubuğu hafif mor tonda, normal pencereden hemen ayırt edilsin.
            Tag = WindowStyling.PrivateTag;
            TabStrip.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1F, 0x18, 0x2E));
        }
        if (_appMode)
        {
            TabList.Visibility = Visibility.Collapsed;
            NewTabBtn.Visibility = Visibility.Collapsed;
            ToolbarBar.Visibility = Visibility.Collapsed;
            BookmarksBar.Visibility = Visibility.Collapsed;
            VTabPanel.Visibility = Visibility.Collapsed;
            AppBar.Visibility = Visibility.Visible;
        }
        Omnibox.SearchTemplate = SearchEngines.TemplateFor(_prefs);
        RefreshProfileBadge();

        // Sayfa yüklendikten sonra gelen istekler de kalkandaki sayılara yansısın (saniyede bir, ucuz).
        // Zamanlayıcı pencere kapanınca durdurulur (Window_Closed); yoksa kapanan pencere bellekte kalırdı.
        _shieldTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _shieldTimer.Tick += (_, _) => UpdateShield();
        _shieldTimer.Start();
        _sleepTimer = new System.Windows.Threading.DispatcherTimer { Interval = SleepSecondsOverride is < 60 ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(1) };
        _sleepTimer.Tick += (_, _) => SleepIdleTabs();
        _sleepTimer.Start();
    }

    public bool IsPrivate => _isPrivate;
    public bool IsAppMode => _appMode;

    /// <summary>Başka bir açılıştan gelen adresler yeni sekmelerde açılır ve pencere öne gelir.</summary>
    public async void OpenFromOutside(IReadOnlyList<string?> urls, string? container = null)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (urls.Count == 0) { await AddTabAsync(null, container: _isPrivate ? null : container); return; }
        foreach (var url in urls) if (url is not null) await AddTabAsync(url, container: _isPrivate ? null : container);
    }

    private static bool _defaultOffered;

    /// <summary>Vetra varsayılan tarayıcı değilse açılışta bir kez sorar (ayar kapatılabilir).</summary>
    private async void OfferDefaultBrowser()
    {
        if (_defaultOffered || !_prefs.AskDefaultBrowser || DefaultBrowser.IsDefault()) return;
        _defaultOffered = true;
        await Task.Delay(TimeSpan.FromSeconds(3));
        if (_infoPrimary is not null) return; // başka bir öneri gösteriliyorsa araya girme
        ShowInfoBar("Vetra varsayılan tarayıcınız değil. Bağlantılar Vetra'da açılsın mı?", "Varsayılan yap", MakeDefaultBrowser,
            "Bir daha sorma", () => { _prefs.AskDefaultBrowser = false; _prefs.Save(); }, "IconGlobe");
    }

    public static void MakeDefaultBrowser()
    {
        try { DefaultBrowser.Register(); } catch { }
        DefaultBrowser.OpenWindowsSettings();
    }

    // ---------------------------------------------------------------- Başlık çubuğu düğmeleri

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Büyütülmüş pencerede simgeyi "eski boyut"a çevirir ve çerçeve taşmasını telafi eder.</summary>
    private void OnWindowStateChanged()
    {
        var maximized = WindowState == WindowState.Maximized;
        MaxIcon.Data = (System.Windows.Media.Geometry)FindResource(maximized ? "IconWinRestore" : "IconWinMax");
        MaxBtn.ToolTip = Loc.T(maximized ? "Önceki boyut" : "Ekranı kapla");
        System.Windows.Automation.AutomationProperties.SetName(MaxBtn, Loc.T(maximized ? "Önceki boyut" : "Büyüt"));

        // Çerçevesiz pencere büyütülünce Windows pencereyi yeniden boyutlandırma çerçevesi kadar ekran dışına taşır;
        // içeriği o kadar içeri çekerek sekmelerin ve düğmelerin kesilmesini önleriz.
        RootGrid.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);

        // Pencere küçültülünce tüm sekmeler düşük bellek moduna geçer ve uygulama belleği küçülür; geri gelince seçili sekme normale döner.
        var minimized = WindowState == WindowState.Minimized;
        foreach (var tab in _tabs)
        {
            if (tab.View.CoreWebView2 is not { } core) continue;
            try { core.MemoryUsageTargetLevel = minimized || tab != Current ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; } catch { }
        }
        if (minimized) _ = Task.Run(MemoryTrim.Run);
    }

    private readonly Action _onVaultLocked;
    private readonly System.Windows.Threading.DispatcherTimer _shieldTimer;
    private System.Windows.Threading.DispatcherTimer? _sleepTimer;

    // Test için VETRA_SLEEP_SECONDS ile kısaltılabilir; normalde ayarlardaki uyutma süresi kullanılır.
    private static readonly int? SleepSecondsOverride = int.TryParse(Environment.GetEnvironmentVariable("VETRA_SLEEP_SECONDS"), out var seconds) && seconds > 0
        ? seconds : null;

    /// <summary>Bir dakikada bir: seçilen süre boyunca arka planda duran, ses çalmayan ve istisna dışı sekmeleri uyutur.</summary>
    private async void SleepIdleTabs()
    {
        if (!_prefs.SleepingTabs) return;
        var sleepAfter = SleepSecondsOverride is { } secs
            ? TimeSpan.FromSeconds(secs)
            : TimeSpan.FromMinutes(_prefs.EffectiveSleepMinutes());
        foreach (var tab in _tabs.ToList())
        {
            if (tab == Current || tab.IsSleeping || tab.Page is not null) continue;
            if (DateTime.UtcNow - tab.LastActiveUtc < sleepAfter) continue;
            if (tab.View.CoreWebView2 is not { } core || tab.IsLoading) continue;
            if (_prefs.IsSleepExcludedFor(HostOf(core.Source))) continue;
            try
            {
                if (core.IsDocumentPlayingAudio) continue; // müzik/video çalan sekme uyutulmaz
                if (await core.TrySuspendAsync()) tab.IsSleeping = true;
            }
            catch { /* uyutulamazsa açık kalır */ }
        }
    }
    private System.Windows.Threading.DispatcherTimer? _cookieSaveTimer;
    private string? _lastShieldText;

    // Kozmetik betiği: aynı CSS nesnesi için (siteye özel kuralı olmayan sitelerde hep aynı nesne döner) yeniden üretilmez.
    private static string? _cachedCss;
    private static string? _cachedScript;

    private BrowserTab? Current => TabList.SelectedItem as BrowserTab;
    private CoreWebView2? CurrentCore => Current?.View.CoreWebView2;

    // ---------------------------------------------------------------- Başlangıç / kapanış

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            // Tüm veriler (çerez, önbellek) yalnızca bu yerel klasörde tutulur.
            InstallTabStripHook();
            Activated += (_, _) => DownloadsPanel.ResumeHandler = ResumeSavedDownload;
            if (!_isPrivate) { DownloadsPanel.LoadRecords(); await PrepareCookieVaultAsync(); }
            var dataFolder = _privateFolder ?? Path.Combine(AppData.Folder, "WebView2");
            // Uzantılar yalnızca normal pencerelerde (gizli pencerede, Chrome'daki gibi kapalı).
            var envOptions = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = !_isPrivate };
            if (Prefs.NormalizeProxy(_prefs.ProxyServer) is { } proxy) envOptions.AdditionalBrowserArguments = "--proxy-server=" + proxy;
            // "Google ile oturum aç" istemi (FedCM) WebView2'de gösterilemediği için sayfayı kilitliyordu: eski, sayfa içi yönteme düşsün.
            envOptions.AdditionalBrowserArguments = ((envOptions.AdditionalBrowserArguments ?? "") + " --disable-features=FedCm,FedCmAutoReauthn,FedCmButtonMode --enable-features=ParallelDownloading"
                + (_prefs.BlockWebRtcLeak ? " --force-webrtc-ip-handling-policy=default_public_interface_only" : "")).Trim();
            _env = await CoreWebView2Environment.CreateAsync(null, dataFolder, envOptions);
            AppState.EnsureFilters(); // kurallar arka planda yüklenir
            if (!_isPrivate) { CleanStalePrivateFolders(); AppState.CleanStaleCookieSessions(); }
            InitWorkspaces();
            InitSideRail();
            ApplyToolbarPrefs();
            _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => MemoryTrim.Run()); // açılış bittikten sonra bir kez

            // Çerez kasası: şifreli çerezler, hiçbir sayfa yüklenmeden önce profile geri konur.
            BrowserTab? seedTab = null;
            if (!_isPrivate && AppState.CookieVaultActive && AppState.CookieKey is not null && !AppState.CookiesRestored)
            {
                await AddTabAsync(null);
                seedTab = Current;
                if (CurrentCore is not null) await EnsureCookiesRestoredAsync(CurrentCore, AppState.CookieKey);
            }
            else if (!_isPrivate && !_prefs.EncryptCookies && File.Exists(AppState.CookieFile))
            {
                // Çerez şifreleme sonradan kapatıldıysa önceki şifreli çerezler normal profile taşınır.
                await AddTabAsync(null);
                seedTab = Current;
                if (CurrentCore is not null) await RestoreEncryptedCookiesToPlainProfileAsync(CurrentCore);
            }
            // Kasa kilitli açıldıysa çerezler şimdi geri yüklenemez; kasa sonradan açılınca geri yüklenir (kilit açılınca olay gelir).
            if (!_isPrivate && AppState.CookieVaultActive) HookCookieLifecycle();

            // "Kaldığım yerden devam et": yalnızca uygulamanın ilk normal penceresinde önceki sekmeler geri açılır.
            var restored = false;
            if (!_isPrivate && !_appMode && !_sessionRestored && _prefs.StartupMode == "restore")
            {
                _sessionRestored = true;
                var session = SessionStore.Load();
                var savedTabs = (session.Tabs is { Count: > 0 } ? session.Tabs : session.Urls.Select(u => new SessionTab { Url = u }))
                    .Where(t => IsWebAddress(t.Url)).Take(40).ToList();
                if (savedTabs.Count > 0)
                {
                    var selectedIndex = Math.Clamp(session.Selected, 0, savedTabs.Count - 1);
                    var ix = 0;
                    foreach (var st in savedTabs)
                    {
                        // Yalnızca seçili sekme hemen yüklenir; diğerleri tıklanınca (onlarca sayfayı birden yüklemek açılışı çok yavaşlatıyordu).
                        await AddTabAsync(st.Url, lazy: ix++ != selectedIndex, lazyTitle: st.Title);
                        if (_tabs.LastOrDefault() is { } addedTab)
                        {
                            addedTab.IsPinned = st.Pinned;
                            addedTab.Workspace = !string.IsNullOrWhiteSpace(st.Workspace) && _prefs.Workspaces.Any(w => w.Id == st.Workspace)
                                ? st.Workspace!
                                : "default";
                            if (!string.IsNullOrEmpty(st.GroupName))
                            {
                                addedTab.GroupName = st.GroupName;
                                addedTab.GroupColor = st.GroupColor;
                            }
                        }
                    }
                    ApplyWorkspaceVisibility();
                    RefreshGroupVisibility();
                    if (seedTab is not null) { CloseTab(seedTab); seedTab = null; }
                    var sel = Math.Clamp(session.Selected, 0, _tabs.Count - 1);
                    if (_tabs[sel].IsHiddenByWorkspace)
                        TabList.SelectedItem = _tabs.FirstOrDefault(t => !t.IsHiddenByWorkspace) ?? _tabs[sel];
                    else
                        TabList.SelectedIndex = sel;
                    restored = true;
                }
            }
            if (!_appMode) _sessionRestored = true;
            var pendingUrl = _startUrl ?? (_isPrivate ? null : App.PendingUrl);
            App.PendingUrl = null;
            if (pendingUrl is not null) await AddTabAsync(pendingUrl, container: _startContainer); // başka uygulamadan tıklanan ya da sürüklenen bağlantı
            else if (!restored && seedTab is null) await AddTabAsync(null);
            if (!_isPrivate && !_appMode) { if (!MaybeShowWelcome()) OfferDefaultBrowser(); }

            // Yüklü uzantılar (uygulama açılışında bir kez) profile eklenir.
            if (!_isPrivate && !_extensionsSynced && _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null) is { } firstCore)
            {
                _extensionsSynced = true;
                _ = Extensions.SyncAsync(firstCore.Profile, _prefs);
            }

            // Çökmeye karşı: çerezler yarım dakikada bir kontrol edilir, değiştiyse şifreli olarak yeniden kaydedilir.
            if (!_isPrivate && AppState.CookieVaultActive && _cookieSaveTimer is null)
            {
                _cookieSaveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
                _cookieSaveTimer.Tick += async (_, _) => { try { await SaveCookiesAsync(final: false); } catch { } };
                _cookieSaveTimer.Start();
            }
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Msg.Show(
                Loc.T("Microsoft Edge WebView2 Runtime bulunamadı. Bu tarayıcı onu web motoru olarak kullanır.\n\n") +
                Loc.T("Windows 11'de normalde kuruludur. Kurulu değilse Microsoft'un sitesinden \"WebView2 Runtime\" ") +
                Loc.T("(Evergreen) indirip kurun, sonra tarayıcıyı yeniden açın."),
                Loc.T("Vetra"), MessageBoxButton.OK, MessageBoxImage.Error);
            _exitCleanupDone = true;
            Close();
        }
        catch (Exception ex)
        {
            Msg.Show(
                Loc.T("Web motoru (WebView2) başlatılamadı:\n\n") + ex.Message,
                Loc.T("Vetra"), MessageBoxButton.OK, MessageBoxImage.Error);
            _exitCleanupDone = true;
            Close();
        }
    }

    /// <summary>Son kapanıştaki boyut/konum ve "ekranı kapla" durumu geri yüklenir; ekrandan taşan konum kullanılmaz.</summary>
    private void RestorePlacement()
    {
        if (_prefs.WindowWidth >= MinWidth && _prefs.WindowHeight >= MinHeight)
        {
            Width = Math.Min(_prefs.WindowWidth, SystemParameters.VirtualScreenWidth);
            Height = Math.Min(_prefs.WindowHeight, SystemParameters.VirtualScreenHeight);
        }
        if (_startAt is { } at)
        {
            // Sekme sürüklenerek ayrıldı: pencere imlecin olduğu yerde, ekran sınırları içinde normal boyutta açılır.
            WindowStartupLocation = WindowStartupLocation.Manual;
            var maxLeft = Math.Max(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 200);
            var maxTop = Math.Max(SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 120);
            Left = Math.Clamp(at.X - 140, SystemParameters.VirtualScreenLeft, maxLeft);
            Top = Math.Clamp(at.Y - 20, SystemParameters.VirtualScreenTop, maxTop);
            return;
        }
        var left = _prefs.WindowLeft ?? double.NaN;
        var top = _prefs.WindowTop ?? double.NaN;
        var visible = !double.IsNaN(left) && !double.IsNaN(top) &&
                      left + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth && left + Width - 100 > SystemParameters.VirtualScreenLeft &&
                      top >= SystemParameters.VirtualScreenTop - 10 && top + 40 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        if (visible && Application.Current.Windows.OfType<MainWindow>().Count() <= 1)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        // Kendi başlık çubuğumuz (WindowChrome) varken pencere gösterilmeden önce büyütülürse içerik ekrandan taşar:
        // büyütme, pencere tanıtıldıktan sonra yapılır.
        if (_prefs.WindowMaximized)
            SourceInitialized += (_, _) => Dispatcher.BeginInvoke(() => WindowState = WindowState.Maximized, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void SavePlacement()
    {
        if (_isPrivate || _fullscreen || _appMode) return;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        _prefs.WindowMaximized = WindowState == WindowState.Maximized;
        if (!bounds.IsEmpty && bounds.Width > 0)
        {
            _prefs.WindowLeft = bounds.Left;
            _prefs.WindowTop = bounds.Top;
            _prefs.WindowWidth = bounds.Width;
            _prefs.WindowHeight = bounds.Height;
        }
        try { _prefs.Save(); } catch { }
    }

    private async void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_exitCleanupDone) SavePlacement();
        // Son normal pencere kapanırken, istenmişse çerez/önbellek/geçmişi sil.
        if (_exitCleanupDone || _isPrivate) return;
        var lastNormal = !_appMode && Application.Current.Windows.OfType<MainWindow>().Count(w => !w._isPrivate && !w._appMode) <= 1;
        if (lastNormal) SaveSession();
        var wantsCleanup = _prefs.ClearCookiesOnExit || _prefs.ClearCacheOnExit || _prefs.ClearHistoryOnExit;
        var saveCookies = lastNormal && AppState.CookieVaultActive;
        if (!lastNormal || (!wantsCleanup && !saveCookies)) return;

        e.Cancel = true; // çerezler şifrelenip temizlik bitene kadar pencere açık kalır
        _exitCleanupDone = true;
        if (saveCookies) { try { await SaveCookiesAsync(); } catch { /* kaydedilemese de kapanışı engelleme */ } }
        if (wantsCleanup)
        {
            try { await ClearDataAsync(_prefs.ClearCookiesOnExit, _prefs.ClearCacheOnExit, _prefs.ClearHistoryOnExit); }
            catch { /* temizlik başarısız olsa da kapanışı engelleme */ }
        }
        _ = Dispatcher.BeginInvoke(Close);
    }

    // Uygulama açıldığında oturum bir kez geri yüklenir (Ctrl+N ile açılan ek pencereler geri yüklemez).
    private static bool _sessionRestored;
    private static bool _extensionsSynced;

    /// <summary>
    /// Kapanırken açık sekmeleri kaydeder. Yalnızca "kaldığım yerden devam et" seçiliyse ve çıkışta geçmiş
    /// silinmeyecekse yapılır; aksi halde eski kayıt da temizlenir, böylece silinmesi istenen adresler kalmaz.
    /// </summary>
    private void SaveSession()
    {
        try
        {
            if (_prefs.StartupMode != "restore" || _prefs.ClearHistoryOnExit)
            {
                SessionStore.Clear();
                return;
            }
            var tabs = new List<SessionTab>();
            var selected = 0;
            foreach (var tab in _tabs)
            {
                if (tab.NoTrace) continue;
                string? source = null;
                try { source = tab.View.CoreWebView2?.Source; } catch { }
                if (tab.LazyUrl is not null) source = tab.LazyUrl; // henüz yüklenmemiş (tembel) sekme de kaydedilir
                if (!IsWebAddress(source)) continue;
                if (tab == Current) selected = tabs.Count;
                tabs.Add(new SessionTab
                {
                    Url = source!,
                    GroupName = tab.GroupName,
                    GroupColor = tab.GroupColor,
                    Pinned = tab.IsPinned,
                    Title = tab.Title,
                    Workspace = tab.Workspace,
                });
            }
            SessionStore.Save(tabs, selected);
        }
        catch
        {
            // Oturum kaydedilemese de kapanış engellenmemeli.
        }
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        AppState.Vault.Locked -= _onVaultLocked;
        _shieldTimer.Stop();
        _sleepTimer?.Stop();
        _cookieSaveTimer?.Stop();
        if (_cookieHooked) AppState.Vault.Unlocked -= OnVaultUnlockedForCookies;
        _pendingTimer?.Stop();
        _pending = null;
        _history.Flush();
        DisposeSidePanels();
        foreach (var tab in _tabs) tab.View.Dispose();
        if (_privateFolder is not null) _ = DeleteFolderWithRetryAsync(_privateFolder);
        if (!_isPrivate && Application.Current.Windows.OfType<MainWindow>().All(w => w == this || w._isPrivate))
            AppState.EndCookieSession(); // geçici (düz metin) profil silinir
    }

    // ---------------------------------------------------------------- Arayüz durumu

    private void RefreshChrome(bool forceAddress)
    {
        UpdateAddress(forceAddress);
        UpdateTranslateIcon();
        UpdatePageActionButtons();
        UpdateZoomIndicator();
        UpdateNavButtons();
        UpdateWindowTitle();
        UpdateStar();
        UpdateShield();
        UpdateLoadingUi();
    }

    private void UpdateAddress(bool force)
    {
        var src = CurrentCore?.Source;
        UpdateSecurityIcon(src);
        if (Current is { InternalKey: { } internalKey })
        {
            if (force || !AddressBox.IsKeyboardFocusWithin) AddressBox.Text = "vetra://" + internalKey;
            UpdateAddressHighlight();
            return;
        }
        if (!force && AddressBox.IsKeyboardFocusWithin) return;
        AddressBox.Text = src is not null && (src.StartsWith("http://") || src.StartsWith("https://")) ? src : "";
        UpdateAddressHighlight();
    }

    private void UpdateAddressHighlight()
    {
        var text = AddressBox.Text;
        if (AddressBox.IsKeyboardFocusWithin || !IsWebAddress(text) || !Uri.TryCreate(text, UriKind.Absolute, out var u))
        {
            AddressDisplay.Visibility = Visibility.Collapsed;
            AddressDisplay.Inlines.Clear();
            AddressBox.ClearValue(Control.ForegroundProperty);
            return;
        }

        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        var host = u.Host;
        var reg = ThirdParties.Registrable(host);
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        var hostStart = schemeEnd >= 0 ? text.IndexOf(host, schemeEnd + 3, StringComparison.OrdinalIgnoreCase) : -1;
        if (hostStart < 0)
        {
            AddressDisplay.Visibility = Visibility.Collapsed;
            AddressBox.ClearValue(Control.ForegroundProperty);
            return;
        }

        var prefix = text[..hostStart];
        var rawHost = text.Substring(hostStart, host.Length);
        var suffix = text[(hostStart + host.Length)..];

        AddressDisplay.Inlines.Clear();
        if (prefix.Length > 0)
            AddressDisplay.Inlines.Add(new System.Windows.Documents.Run(prefix) { Foreground = Res("FgDim") });

        var regOffset = reg.Length > 0 && rawHost.EndsWith(reg, StringComparison.OrdinalIgnoreCase)
            ? rawHost.Length - reg.Length
            : 0;
        if (regOffset > 0)
            AddressDisplay.Inlines.Add(new System.Windows.Documents.Run(rawHost[..regOffset]) { Foreground = Res("FgMuted") });
        AddressDisplay.Inlines.Add(new System.Windows.Documents.Run(rawHost[regOffset..]) { Foreground = Res("Fg"), FontWeight = FontWeights.SemiBold });

        if (suffix.Length > 0)
            AddressDisplay.Inlines.Add(new System.Windows.Documents.Run(suffix) { Foreground = Res("FgDim") });

        AddressBox.Foreground = System.Windows.Media.Brushes.Transparent;
        AddressDisplay.Visibility = Visibility.Visible;
    }

    /// <summary>Adres çubuğunun solundaki simge: https kilit, http uyarı, diğerleri arama simgesi.</summary>
    private void UpdateSecurityIcon(string? src)
    {
        string geometry, brush, tip;
        if (src is not null && src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            geometry = "IconLock"; brush = "FgMuted"; tip = Loc.T("Bağlantı şifreli (HTTPS)");
        }
        else if (src is not null && src.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            geometry = "IconWarning"; brush = "Warn"; tip = Loc.T("Bağlantı şifreli değil (HTTP): bu sayfaya girdiğiniz bilgiler okunabilir");
        }
        else
        {
            geometry = "IconSearch"; brush = "FgMuted"; tip = Loc.T("Ara ya da adres yaz");
        }
        SecurityIcon.Data = (System.Windows.Media.Geometry)FindResource(geometry);
        SecurityIcon.Fill = (System.Windows.Media.Brush)FindResource(brush);
        SecurityIcon.ToolTip = tip;
    }

    // ---------------------------------------------------------------- Yüklenme göstergesi, simge

    private bool _loadingBarOn;

    /// <summary>Yüklenme çubuğunu ve yenile/durdur düğmesini geçerli sekmenin durumuna göre günceller.</summary>
    private void UpdateLoadingUi()
    {
        var loading = Current?.IsLoading ?? false;
        ReloadIcon.Data = (System.Windows.Media.Geometry)FindResource(loading ? "IconClose" : "IconRefresh");
        ReloadBtn.ToolTip = Loc.T(loading ? "Yüklemeyi durdur" : "Yenile (F5)");

        if (loading == _loadingBarOn) return;
        _loadingBarOn = loading;
        LoadingBar.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        if (loading)
        {
            var slide = new System.Windows.Media.Animation.DoubleAnimation(-240, Math.Max(ActualWidth, 480), TimeSpan.FromMilliseconds(1300))
            {
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever,
                EasingFunction = new System.Windows.Media.Animation.SineEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut },
            };
            LoadingSlider.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, slide);
        }
        else
        {
            LoadingSlider.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
        }
    }

    private static System.Windows.Media.ImageSource? LoadImage(Stream? stream)
    {
        if (stream is null) return null;
        var memory = new MemoryStream();
        stream.CopyTo(memory);
        memory.Position = 0;
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.StreamSource = memory;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private void UpdateNavButtons()
    {
        BackBtn.IsEnabled = CurrentCore?.CanGoBack ?? false;
        ForwardBtn.IsEnabled = CurrentCore?.CanGoForward ?? false;
        ReloadBtn.IsEnabled = CurrentCore is not null;
    }

    private void UpdateWindowTitle()
    {
        var app = _isPrivate
            ? Loc.T("Vetra (Gizli)")
            : AppData.CurrentProfileId != ProfileStore.DefaultId
                ? $"Vetra ({ProfileDisplayName(ProfileStore.GetActive())})"
                : "Vetra";
        Title = Current is { } t && !string.IsNullOrWhiteSpace(t.Title)
            ? $"{t.Title} — {app}"
            : app;
        if (_appMode) AppBarTitle.Text = Current?.Title ?? _startUrl ?? "Vetra";
    }

    private void OpenAppInVetra_Click(object sender, RoutedEventArgs e)
    {
        var url = CurrentCore?.Source ?? _startUrl;
        if (IsWebAddress(url)) new MainWindow(isPrivate: false, startUrl: url).Show();
        Close();
    }

}
