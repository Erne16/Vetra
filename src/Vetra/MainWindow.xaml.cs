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
              else if (k === 'f') m = 'find';
              else if (k === 'j') m = 'downloads';
              else if (k === 'f5') m = 'hardreload';
              else if (k.length === 1 && k >= '1' && k <= '9') m = 'tab' + k;
            } else if (c && s && !a) {
              if (k === 'tab') m = 'prevtab';
              else if (k === 'o') m = 'bookmarks';
              else if (k === 'n') m = 'privatewindow';
              else if (k === 't') m = 'reopentab';
              else if (k === 'r') m = 'hardreload';
              else if (k === 'w') m = 'closewindow';
              else if (k === 'i' || k === 'j') m = 'devtools';
              else if (k === 'delete') m = 'cleardata';
            } else if (a && !c && !s) {
              if (k === 'arrowleft') m = 'back';
              else if (k === 'arrowright') m = 'forward';
              else if (k === 'd') m = 'address';
              else if (k === 'home') m = 'home';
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

    public MainWindow(bool isPrivate)
    {
        _isPrivate = isPrivate;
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
        Omnibox.SearchTemplate = SearchEngines.TemplateFor(_prefs);
        UpdateWindowTitle();

        // Sayfa yüklendikten sonra gelen istekler de kalkandaki sayılara yansısın (saniyede bir, ucuz).
        // Zamanlayıcı pencere kapanınca durdurulur (Window_Closed); yoksa kapanan pencere bellekte kalırdı.
        _shieldTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _shieldTimer.Tick += (_, _) => UpdateShield();
        _shieldTimer.Start();
        _sleepTimer = new System.Windows.Threading.DispatcherTimer { Interval = SleepAfter < TimeSpan.FromMinutes(1) ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(1) };
        _sleepTimer.Tick += (_, _) => SleepIdleTabs();
        _sleepTimer.Start();
    }

    public bool IsPrivate => _isPrivate;

    /// <summary>Başka bir açılıştan gelen adresler yeni sekmelerde açılır ve pencere öne gelir.</summary>
    public async void OpenFromOutside(IReadOnlyList<string?> urls)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (urls.Count == 0) { await AddTabAsync(null); return; }
        foreach (var url in urls) if (url is not null) await AddTabAsync(url);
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
        MaxBtn.ToolTip = maximized ? "Önceki boyut" : "Ekranı kapla";
        System.Windows.Automation.AutomationProperties.SetName(MaxBtn, maximized ? "Önceki boyut" : "Büyüt");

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

    // Test için VETRA_SLEEP_SECONDS ile kısaltılabilir; normalde beş dakika.
    private static readonly TimeSpan SleepAfter = int.TryParse(Environment.GetEnvironmentVariable("VETRA_SLEEP_SECONDS"), out var seconds) && seconds > 0
        ? TimeSpan.FromSeconds(seconds) : TimeSpan.FromMinutes(5);

    /// <summary>Bir dakikada bir: beş dakikadır arka planda duran, ses çalmayan sekmeleri uyutur.</summary>
    private async void SleepIdleTabs()
    {
        if (!_prefs.SleepingTabs) return;
        foreach (var tab in _tabs.ToList())
        {
            if (tab == Current || tab.IsSleeping || tab.Page is not null) continue;
            if (DateTime.UtcNow - tab.LastActiveUtc < SleepAfter) continue;
            if (tab.View.CoreWebView2 is not { } core || tab.IsLoading) continue;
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
            var dataFolder = _privateFolder ?? await PrepareCookieVaultAsync() ?? Path.Combine(AppData.Folder, "WebView2");
            // Uzantılar yalnızca normal pencerelerde (gizli pencerede, Chrome'daki gibi kapalı).
            var envOptions = new CoreWebView2EnvironmentOptions { AreBrowserExtensionsEnabled = !_isPrivate };
            _env = await CoreWebView2Environment.CreateAsync(null, dataFolder, envOptions);
            AppState.EnsureFilters(); // kurallar arka planda yüklenir
            if (!_isPrivate) { CleanStalePrivateFolders(); AppState.CleanStaleCookieSessions(); }
            ApplyToolbarPrefs();
            _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => MemoryTrim.Run()); // açılış bittikten sonra bir kez

            // Çerez kasası: şifreli çerezler, hiçbir sayfa yüklenmeden önce geçici profile geri konur.
            BrowserTab? seedTab = null;
            if (!_isPrivate && AppState.CookieSessionFolder is not null && AppState.CookieKey is not null && !AppState.CookiesRestored)
            {
                AppState.CookiesRestored = true;
                await MigrateLegacyCookiesAsync(); // önceki şifresiz profildeki çerezler kasaya taşınır
                await AddTabAsync(null);
                seedTab = Current;
                if (CurrentCore is not null) RestoreCookies(CurrentCore);
            }

            // "Kaldığım yerden devam et": yalnızca uygulamanın ilk normal penceresinde önceki sekmeler geri açılır.
            var restored = false;
            if (!_isPrivate && !_sessionRestored && _prefs.StartupMode == "restore")
            {
                _sessionRestored = true;
                var session = SessionStore.Load();
                var urls = session.Urls.Where(IsWebAddress).Take(40).ToList();
                if (urls.Count > 0)
                {
                    foreach (var url in urls) await AddTabAsync(url);
                    if (seedTab is not null) { CloseTab(seedTab); seedTab = null; }
                    TabList.SelectedIndex = Math.Clamp(session.Selected, 0, _tabs.Count - 1);
                    restored = true;
                }
            }
            _sessionRestored = true;
            var pendingUrl = _isPrivate ? null : App.PendingUrl;
            App.PendingUrl = null;
            if (pendingUrl is not null) await AddTabAsync(pendingUrl); // başka uygulamadan tıklanan bağlantı
            else if (!restored && seedTab is null) await AddTabAsync(null);
            if (!_isPrivate) OfferDefaultBrowser();

            // Yüklü uzantılar (uygulama açılışında bir kez) profile eklenir.
            if (!_isPrivate && !_extensionsSynced && _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null) is { } firstCore)
            {
                _extensionsSynced = true;
                _ = Extensions.SyncAsync(firstCore.Profile, _prefs);
            }

            // Çökmeye karşı: çerezler birkaç dakikada bir şifreli olarak yeniden kaydedilir.
            if (!_isPrivate && AppState.CookieSessionFolder is not null && _cookieSaveTimer is null)
            {
                _cookieSaveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
                _cookieSaveTimer.Tick += async (_, _) => { try { await SaveCookiesAsync(final: false); } catch { } };
                _cookieSaveTimer.Start();
            }
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(
                "Microsoft Edge WebView2 Runtime bulunamadı. Bu tarayıcı onu web motoru olarak kullanır.\n\n" +
                "Windows 11'de normalde kuruludur. Kurulu değilse Microsoft'un sitesinden \"WebView2 Runtime\" " +
                "(Evergreen) indirip kurun, sonra tarayıcıyı yeniden açın.",
                "Vetra", MessageBoxButton.OK, MessageBoxImage.Error);
            _exitCleanupDone = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                "Web motoru (WebView2) başlatılamadı:\n\n" + ex.Message,
                "Vetra", MessageBoxButton.OK, MessageBoxImage.Error);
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
        if (_isPrivate || _fullscreen) return;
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
        var lastNormal = Application.Current.Windows.OfType<MainWindow>().Count(w => !w._isPrivate) <= 1;
        if (lastNormal) SaveSession();
        var wantsCleanup = _prefs.ClearCookiesOnExit || _prefs.ClearCacheOnExit || _prefs.ClearHistoryOnExit;
        var saveCookies = lastNormal && AppState.CookieSessionFolder is not null;
        if (!lastNormal || (!wantsCleanup && !saveCookies)) return;

        e.Cancel = true; // çerezler şifrelenip temizlik bitene kadar pencere açık kalır
        _exitCleanupDone = true;
        if (saveCookies) { try { await SaveCookiesAsync(); } catch { /* kaydedilemese de kapanışı engelleme */ } }
        if (wantsCleanup)
        {
            try { await ClearDataAsync(_prefs.ClearCookiesOnExit, _prefs.ClearCacheOnExit, _prefs.ClearHistoryOnExit); }
            catch { /* temizlik başarısız olsa da kapanışı engelleme */ }
        }
        Close();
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
            var urls = new List<string>();
            var selected = 0;
            foreach (var tab in _tabs)
            {
                string? source = null;
                try { source = tab.View.CoreWebView2?.Source; } catch { }
                if (!IsWebAddress(source)) continue;
                if (tab == Current) selected = urls.Count;
                urls.Add(source!);
            }
            SessionStore.Save(urls, selected);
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
        _pendingTimer?.Stop();
        _pending = null;
        _history.Flush();
        foreach (var tab in _tabs) tab.View.Dispose();
        if (_privateFolder is not null) _ = DeleteFolderWithRetryAsync(_privateFolder);
        if (!_isPrivate && Application.Current.Windows.OfType<MainWindow>().All(w => w == this || w._isPrivate))
            AppState.EndCookieSession(); // geçici (düz metin) profil silinir
    }

    // ---------------------------------------------------------------- Çerez kasası

    /// <summary>
    /// Çerez kasası açıksa geçici profil klasörünü hazırlar ve anahtarı kasadan alır; kapalıysa ya da kasa yoksa null döner.
    /// Kasa kilitliyse önce kilidin açılması istenir; açılmazsa bu oturum çerezleri kaydetmez.
    /// </summary>
    private async Task<string?> PrepareCookieVaultAsync()
    {
        if (_isPrivate || !_prefs.EncryptCookies || !AppState.Vault.Exists) return null;
        if (AppState.CookieSessionFolder is not null) return AppState.CookieSessionFolder;

        if (!AppState.Vault.IsUnlocked)
        {
            // Kasa kilitli: çerezleri geri yüklemek için açılır panelden kilit açılır; açılmazsa bu oturumda çerezler kaydedilmez.
            await ShowVaultAsync();
        }
        if (AppState.Vault.IsUnlocked) AppState.CookieKey = AppState.Vault.DeriveSubKey(CookieVault.KeyPurpose);

        return AppState.StartCookieSession();
    }

    /// <summary>
    /// Kasaya ilk geçişte, eski (şifresiz) profildeki çerezler okunup şifreli dosyaya yazılır ve eski profil silinir;
    /// böylece kimse yeniden giriş yapmak zorunda kalmaz ve diskte düz metin çerez kalmaz.
    /// </summary>
    private async Task MigrateLegacyCookiesAsync()
    {
        var legacy = Path.Combine(AppData.Folder, "WebView2");
        if (!Directory.Exists(legacy) || AppState.CookieKey is null) return;

        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, legacy);
            var view = new WebView2 { Width = 1, Height = 1, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            ContentHost.Children.Add(view);
            try
            {
                await view.EnsureCoreWebView2Async(env);
                var cookies = await view.CoreWebView2.CookieManager.GetCookiesAsync(null);
                var list = CookieVault.DropExpired(ToStored(cookies), DateTimeOffset.UtcNow);
                // Şifreli dosya zaten varsa onunla birleştirilir (eski çerezler yenilerin üstüne yazmaz).
                var existing = CookieVault.Load(AppState.CookieFile, AppState.CookieKey) ?? new List<StoredCookie>();
                foreach (var c in list)
                    if (!existing.Any(e => e.Name == c.Name && e.Domain == c.Domain && e.Path == c.Path)) existing.Add(c);
                CookieVault.Save(AppState.CookieFile, AppState.CookieKey, existing);
            }
            finally
            {
                ContentHost.Children.Remove(view);
                view.Dispose();
            }
        }
        catch
        {
            return; // taşınamadıysa eski profil silinmez; kullanıcı çerezlerini kaybetmesin
        }

        // WebView2 süreci klasörü kısa süre daha tutabilir: birkaç denemeyle silinir.
        for (var i = 0; i < 12; i++)
        {
            try { Directory.Delete(legacy, recursive: true); return; }
            catch { await Task.Delay(500); }
        }
    }

    private static List<StoredCookie> ToStored(IEnumerable<CoreWebView2Cookie> cookies) => cookies.Select(c => new StoredCookie
    {
        Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path,
        Expires = c.IsSession ? null : new DateTimeOffset(c.Expires.ToUniversalTime()).ToUnixTimeSeconds(),
        HttpOnly = c.IsHttpOnly, Secure = c.IsSecure, SameSite = c.SameSite.ToString(),
    }).ToList();

    private static void RestoreCookies(CoreWebView2 core)
    {
        var list = CookieVault.Load(AppState.CookieFile, AppState.CookieKey!);
        if (list is null) return;
        foreach (var c in CookieVault.DropExpired(list, DateTimeOffset.UtcNow))
        {
            try
            {
                var cookie = core.CookieManager.CreateCookie(c.Name, c.Value, c.Domain, c.Path);
                if (c.Expires is { } e) cookie.Expires = DateTimeOffset.FromUnixTimeSeconds((long)e).UtcDateTime;
                cookie.IsHttpOnly = c.HttpOnly;
                cookie.IsSecure = c.Secure;
                cookie.SameSite = c.SameSite switch
                {
                    "None" => CoreWebView2CookieSameSiteKind.None,
                    "Strict" => CoreWebView2CookieSameSiteKind.Strict,
                    _ => CoreWebView2CookieSameSiteKind.Lax,
                };
                core.CookieManager.AddOrUpdateCookie(cookie);
            }
            catch { /* tek bir bozuk çerez diğerlerini engellemesin */ }
        }
    }

    private async Task SaveCookiesAsync(bool final = true)
    {
        if (final && _prefs.ClearCookiesOnExit) { try { File.Delete(AppState.CookieFile); } catch { } return; }
        var core = _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null);
        if (core is null) return;

        // Kasa açıksa güncel anahtar (ana parola değişmiş olabilir); kilitliyse oturum başında alınan anahtar.
        var derived = AppState.Vault.IsUnlocked ? AppState.Vault.DeriveSubKey(CookieVault.KeyPurpose) : null;
        var key = derived ?? AppState.CookieKey;
        if (key is null || (!final && _prefs.ClearCookiesOnExit))
        {
            if (derived is not null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(derived);
            return; // kasa hiç açılmadı: eski şifreli dosya olduğu gibi kalır
        }

        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync(null);
            CookieVault.Save(AppState.CookieFile, key, CookieVault.DropExpired(ToStored(cookies), DateTimeOffset.UtcNow));
        }
        finally
        {
            if (derived is not null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(derived);
        }
    }

    private static async Task DeleteFolderWithRetryAsync(string folder)
    {
        // WebView2 süreçleri klasörü kısa süre daha tutabilir.
        for (var i = 0; i < 8; i++)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); return; }
            catch { await Task.Delay(800); }
        }
    }

    /// <summary>Çökme vb. yüzünden kalmış eski gizli pencere klasörlerini temizler.</summary>
    private static void CleanStalePrivateFolders()
    {
        _ = Task.Run(() =>
        {
            try
            {
                // "Tarayici-private-" eski ad (uygulama yeniden adlandırılmadan önceki sürümlerden kalanlar için).
                foreach (var pattern in new[] { "Vetra-private-*", "Tarayici-private-*" })
                    foreach (var dir in Directory.EnumerateDirectories(Path.GetTempPath(), pattern))
                    {
                        if (DateTime.UtcNow - Directory.GetLastWriteTimeUtc(dir) > TimeSpan.FromHours(1))
                        {
                            try { Directory.Delete(dir, recursive: true); } catch { }
                        }
                    }
            }
            catch { }
        });
    }

    private async Task ClearDataAsync(bool cookies, bool cache, bool history)
    {
        var core = _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null);
        if (core is not null)
        {
            var kinds = (CoreWebView2BrowsingDataKinds)0;
            if (cookies) kinds |= CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.AllDomStorage;
            if (cache) kinds |= CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage;
            if (history) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
            if (kinds != 0) await core.Profile.ClearBrowsingDataAsync(kinds);
        }
        if (history) _history.Clear();
    }

    // ---------------------------------------------------------------- Sekme yönetimi

    private async Task AddTabAsync(string? url)
    {
        // Sayfa çizilene kadar WebView2 beyaz görünür: arka planı temanın rengine boyanır, yeni sekmede flaş olmaz.
        var view = new WebView2 { Visibility = Visibility.Collapsed, DefaultBackgroundColor = ThemeBackground() };
        var tab = new BrowserTab(view);
        ContentHost.Children.Add(view);
        _tabs.Add(tab);
        TabList.SelectedItem = tab;
        AnimateNewTab(tab);

        // Gizli pencerede ve çerez kasasında profil yalnızca bellekte tutulur (diske çerez yazılmaz).
        if (_isPrivate || AppState.CookieSessionFolder is not null)
        {
            var options = _env!.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await view.EnsureCoreWebView2Async(_env, options);
        }
        else
        {
            await view.EnsureCoreWebView2Async(_env);
        }
        await ConfigureTabAsync(tab);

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
        var results = await Task.WhenAll(urls.Select(SiteIcons.FetchAsync));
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
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;

        // Her sekmenin kendine özel gizli bir anahtarı var: sayfa betikleri bunu bilmediği için
        // tarayıcıya sahte komut (yeni sekme, sekme kapatma vb.) gönderemez.
        await core.AddScriptToExecuteOnDocumentCreatedAsync(KeyScript.Replace("__T__", tab.Token));
        await core.AddScriptToExecuteOnDocumentCreatedAsync(VaultScript.Replace("__T__", tab.Token));
        if (_prefs.PipButton) await core.AddScriptToExecuteOnDocumentCreatedAsync(PipScript);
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
            if (!_isPrivate && IsWebAddress(core.Source)) _history.UpdateTitle(core.Source, core.DocumentTitle);
            if (tab == Current) UpdateWindowTitle();
        };
        core.SourceChanged += (_, _) =>
        {
            if (tab != Current) return;
            UpdateAddress(force: false);
            UpdateStar();
        };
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
                if (!_isPrivate && IsWebAddress(core.Source)) _history.Add(core.Source, core.DocumentTitle);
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
        core.ContextMenuRequested += (_, e) => AddTranslateMenuItems(core, e);
        // Mağazadaki "Chrome'a ekle" düğmesi WebView2'de çalışmaz: uzantı sayfasında Vetra kendi "ekle" çubuğunu gösterir.
        core.SourceChanged += (_, _) => { if (tab == Current) OfferStoreInstall(core); };
        core.IsDocumentPlayingAudioChanged += (_, _) => tab.IsAudible = core.IsDocumentPlayingAudio;
        core.IsMutedChanged += (_, _) => tab.IsMuted = core.IsMuted;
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
            switch (_prefs.GetPermission(key))
            {
                case "block": e.State = CoreWebView2PermissionState.Deny; break;
                case "allow": e.State = CoreWebView2PermissionState.Allow; break;
            }
        };

        // target=_blank ve window.open: yeni sekmede aç.
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            _ = AddTabAsync(e.Uri);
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
        RememberClosedTab(tab);
        _tabs.Remove(tab);
        ContentHost.Children.Remove(tab.View);
        if (tab.Page is not null) { ContentHost.Children.Remove(tab.Page); ApplySettingsEffects(); }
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

    private void TabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var tab in _tabs)
        {
            var shown = tab == Current;
            if (tab.Page is not null)
            {
                var wasHidden = tab.Page.Visibility != Visibility.Visible;
                tab.Page.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                if (shown && wasHidden) Anim.FadeIn(tab.Page, 10, 200);
            }
            else tab.View.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }
        if (e.RemovedItems.OfType<BrowserTab>().Any(t => t.InternalKey == "ayarlar")) ApplySettingsEffects();
        foreach (var gone in e.RemovedItems.OfType<BrowserTab>())
        {
            gone.LastActiveUtc = DateTime.UtcNow;
            // Arka plandaki sekme daha az bellek kullanmaya çalışır.
            if (gone.View.CoreWebView2 is { } bg) { try { bg.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; } catch { } }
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
        ApplyToolbarPrefs();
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
                Title = "Kutucuk için resim seçin",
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
        _ = SiteIcons.FetchAsync(site.Url).ContinueWith(t => { if (t.Result) Dispatcher.BeginInvoke(() => ApplySettingsEffects()); });
        foreach (var tab in _tabs.Where(t => t.IsStartPage && t.View.CoreWebView2 is { } sc && !IsWebAddress(sc.Source))) ShowStartPage(tab);
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) => _ = AddTabAsync(null);

    /// <summary>Sekmeye orta tıklamak onu kapatır.</summary>
    private void TabList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(TabList, source) is ListBoxItem { DataContext: BrowserTab tab })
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

    // ---------------------------------------------------------------- Gezinme

    private void Back_Click(object sender, RoutedEventArgs e) { if (CurrentCore?.CanGoBack == true) CurrentCore.GoBack(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { if (CurrentCore?.CanGoForward == true) CurrentCore.GoForward(); }
    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { IsLoading: true } loading)
        {
            // Yüklenirken düğme "durdur" olur.
            CurrentCore?.Stop();
            loading.IsLoading = false;
            UpdateLoadingUi();
        }
        else
        {
            CurrentCore?.Reload();
        }
    }

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key; // Alt basılıyken Enter "System" olarak gelir
        if (key == Key.Enter)
        {
            var text = AddressBox.Text.Trim();
            // Ctrl+Enter: "vetra" -> www.vetra.com
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && text.Length > 0 &&
                !text.Any(ch => ch is '.' or ' ' or ':' or '/'))
                text = "www." + text + ".com";

            var target = Omnibox.Resolve(text);
            if (target is not null)
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                {
                    _ = AddTabAsync(target); // Alt+Enter: yeni sekmede aç
                }
                else if (CurrentCore is not null)
                {
                    CurrentCore.Navigate(target);
                    Current!.View.Focus();
                }
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateAddress(force: true);
            Current?.View.Focus();
            e.Handled = true;
        }
    }

    private void AddressBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
        => Dispatcher.BeginInvoke(() => AddressBox.SelectAll());

    // ---------------------------------------------------------------- Kısayollar

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

        var command = MapKey(key, ctrl, shift, alt);
        if (command == "stop" && AddressBox.IsKeyboardFocusWithin) command = null; // adres çubuğunda Esc kendi işini yapar

        if (command is not null)
        {
            HandleShortcut(command);
            e.Handled = true;
        }
    }

    /// <summary>Tuş birleşimini komut adına çevirir (sayfa içi betikteki tablonun aynısı).</summary>
    private static string? MapKey(Key key, bool ctrl, bool shift, bool alt)
    {
        if (ctrl && !alt && !shift)
        {
            switch (key)
            {
                case Key.T: return "newtab";
                case Key.W: case Key.F4: return "closetab";
                case Key.L: case Key.E: return "address";
                case Key.R: return "reload";
                case Key.F5: return "hardreload";
                case Key.D: return "bookmark";
                case Key.H: return "history";
                case Key.OemComma: return "settings";
                case Key.Tab: case Key.PageDown: return "nexttab";
                case Key.PageUp: return "prevtab";
                case Key.N: return "newwindow";
                case Key.P: return "print";
                case Key.F: return "find";
                case Key.J: return "downloads";
                case Key.OemPlus: case Key.Add: return "zoomin";
                case Key.OemMinus: case Key.Subtract: return "zoomout";
                case Key.D0: case Key.NumPad0: return "zoomreset";
            }
            var digit = DigitOf(key);
            if (digit > 0) return "tab" + digit;
        }
        else if (ctrl && shift && !alt)
        {
            switch (key)
            {
                case Key.Tab: return "prevtab";
                case Key.O: return "bookmarks";
                case Key.N: return "privatewindow";
                case Key.T: return "reopentab";
                case Key.R: return "hardreload";
                case Key.W: return "closewindow";
                case Key.I: case Key.J: return "devtools";
                case Key.Delete: return "cleardata";
            }
        }
        else if (alt && !ctrl && !shift)
        {
            switch (key)
            {
                case Key.Left: return "back";
                case Key.Right: return "forward";
                case Key.D: return "address";
                case Key.Home: return "home";
            }
        }
        else if (!ctrl && !alt && !shift)
        {
            switch (key)
            {
                case Key.F5: return "reload";
                case Key.F6: return "address";
                case Key.F11: return "fullscreen";
                case Key.F12: return "devtools";
                case Key.Escape: return "stop";
            }
        }
        return null;
    }

    private static int DigitOf(Key key) => key switch
    {
        >= Key.D1 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad0,
        _ => 0,
    };

    /// <summary>Hem araç çubuğundan hem sayfa içinden gelen kısayolların ortak girişi.</summary>
    private void HandleShortcut(string command)
    {
        switch (command)
        {
            case "newtab": _ = AddTabAsync(null); break;
            case "closetab": if (Current is { } t) CloseTab(t); break;
            case "address": AddressBox.Focus(); break;
            case "reload": CurrentCore?.Reload(); break;
            case "hardreload": HardReload(); break;
            case "newwindow": new MainWindow(isPrivate: false).Show(); break;
            case "closewindow": Close(); break;
            case "reopentab": ReopenClosedTab(); break;
            case "print": CurrentCore?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); break;
            case "devtools": CurrentCore?.OpenDevToolsWindow(); break;
            case "fullscreen": SetFullscreen(!_fullscreen); break;
            case "home": GoHome(); break;
            case "stop":
                // Esc: önce açık olan küçük şeyleri kapatır (öneriler, bulma çubuğu), sonra yüklemeyi durdurur / tam ekrandan çıkar.
                if (SuggestPopup.IsOpen) SuggestPopup.IsOpen = false;
                else if (FindBar.Visibility == Visibility.Visible) { HideFindBar(); Current?.View.Focus(); }
                else StopOrExitFullscreen();
                break;
            case "cleardata": ShowSettings(); break;
            case "back": if (CurrentCore?.CanGoBack == true) CurrentCore.GoBack(); break;
            case "forward": if (CurrentCore?.CanGoForward == true) CurrentCore.GoForward(); break;
            case "bookmark": ToggleBookmark(); break;
            case "bookmarks": ShowBookmarks(); break;
            case "history": ShowHistory(); break;
            case "allowhttp": AllowHttpOnce(); break;
            case "settings": ShowSettings(); break;
            case "privatewindow": OpenPrivateWindow(); break;
            case "nexttab": CycleTab(+1); break;
            case "prevtab": CycleTab(-1); break;
            case "find": ShowFindBar(); break;
            case "downloads": _ = ShowDownloadsAsync(); break;
            case "zoomin": ChangeZoom(+0.1); break;
            case "zoomout": ChangeZoom(-0.1); break;
            case "zoomreset": ChangeZoom(0); break;
            case "screenshot": _ = SaveScreenshotAsync(); break;
            default:
                // "tab1".."tab9": Ctrl+1..9. Diğer bilinmeyen komutlar yok sayılır.
                if (command.Length == 4 && command.StartsWith("tab", StringComparison.Ordinal) && char.IsAsciiDigit(command[3]))
                    SelectTabByNumber(command[3] - '0');
                break;
        }
    }

    /// <summary>Ctrl+1..8: o sıradaki sekme, Ctrl+9: son sekme.</summary>
    private void SelectTabByNumber(int number)
    {
        if (_tabs.Count == 0 || number < 1) return;
        var index = number >= 9 ? _tabs.Count - 1 : number - 1;
        if (index < _tabs.Count) TabList.SelectedIndex = index;
    }

    // ---------------------------------------------------------------- Kapatılan sekmeler, yenileme, ana sayfa

    // Yalnızca bellekte tutulur (diske yazılmaz); gizli pencerede de pencere kapanınca silinir.
    private readonly List<string> _closedTabs = new();

    private void RememberClosedTab(BrowserTab tab)
    {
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

    // ---------------------------------------------------------------- Tam ekran (F11 ve sayfadaki video/oyun tam ekranı)

    private bool _fullscreen;
    private bool _htmlFullscreen;
    private WindowState _stateBeforeFullscreen;
    private Rect _boundsBeforeFullscreen;

    /// <summary>Tam ekranda sekme şeridi ve araç çubuğu gizlenir, pencere görev çubuğunu da kaplar.</summary>
    private void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        _fullscreen = on;

        var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
        if (on)
        {
            _stateBeforeFullscreen = WindowState;
            _boundsBeforeFullscreen = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;

            TabStrip.Visibility = Visibility.Collapsed;
            ToolbarBar.Visibility = Visibility.Collapsed;
            LoadingBar.Visibility = Visibility.Collapsed;
            InfoBar.Visibility = Visibility.Collapsed;
            if (chrome is not null) chrome.ResizeBorderThickness = new Thickness(0);

            WindowState = WindowState.Normal;
            RootGrid.Margin = new Thickness(0);
            var monitor = WindowStyling.GetMonitorBounds(this);
            Left = monitor.Left; Top = monitor.Top; Width = monitor.Width; Height = monitor.Height;
            Topmost = true; // görev çubuğunun üstünde kalsın
        }
        else
        {
            Topmost = false;
            TabStrip.Visibility = Visibility.Visible;
            ToolbarBar.Visibility = Visibility.Visible;
            if (_infoPrimary is not null || _infoSecondary is not null) InfoBar.Visibility = Visibility.Visible;
            if (chrome is not null) chrome.ResizeBorderThickness = new Thickness(6);

            Left = _boundsBeforeFullscreen.Left; Top = _boundsBeforeFullscreen.Top;
            Width = _boundsBeforeFullscreen.Width; Height = _boundsBeforeFullscreen.Height;
            WindowState = _stateBeforeFullscreen;
            OnWindowStateChanged();
            UpdateLoadingUi();
        }
    }

    /// <summary>Sayfadan gelen (anahtarı doğrulanmış) mesajlar: "komut" ya da "komut|veri".</summary>
    private void HandleMessage(string body, bool isStartPageMessage)
    {
        var sep = body.IndexOf('|');
        var command = sep < 0 ? body : body[..sep];
        if (command == "addsite") { if (isStartPageMessage) AddShortcutFromStartPage(); return; }
        if (command == "suggest") { if (isStartPageMessage) _ = SendStartPageSuggestionsAsync(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "tilemenu") { if (isStartPageMessage) ShowTileMenu(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "vault-form") { OnLoginFormDetected(); return; }
        if (command == "vault-focus") { ShowFillPopup(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "vault-blur") { HideFillPopupSoon(); return; }
        if (command == "vault-save") { OnCredentialsSubmitted(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "search")
        {
            if (!isStartPageMessage) return;
            var text = sep < 0 ? "" : body[(sep + 1)..];
            if (text.Length > 2000) text = text[..2000];
            var target = Omnibox.Resolve(text);
            if (target is not null) CurrentCore?.Navigate(target);
            return;
        }
        HandleShortcut(command);
    }

    private void CycleTab(int step)
    {
        if (_tabs.Count < 2) return;
        TabList.SelectedIndex = (TabList.SelectedIndex + step + _tabs.Count) % _tabs.Count;
    }

    // ---------------------------------------------------------------- Koruma: engelleme, HTTPS, adres temizleme

    private static string? HostOf(string? url)
        => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && !string.IsNullOrEmpty(u.Host)
            ? u.Host.ToLowerInvariant()
            : null;

    private void ApplyTrackingPrevention(CoreWebView2 core)
    {
        try
        {
            core.Profile.PreferredTrackingPreventionLevel = _prefs.StrictTrackingPrevention
                ? CoreWebView2TrackingPreventionLevel.Strict
                : CoreWebView2TrackingPreventionLevel.Balanced;
        }
        catch { /* eski çalışma zamanı: yok say */ }
    }

    private static ResType MapType(CoreWebView2WebResourceContext ctx) => ctx switch
    {
        CoreWebView2WebResourceContext.Document => ResType.Subdocument, // üst düzey belge ayrıca elenir
        CoreWebView2WebResourceContext.Stylesheet => ResType.Stylesheet,
        CoreWebView2WebResourceContext.Image => ResType.Image,
        CoreWebView2WebResourceContext.Media => ResType.Media,
        CoreWebView2WebResourceContext.Font => ResType.Font,
        CoreWebView2WebResourceContext.Script => ResType.Script,
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch => ResType.XmlHttpRequest,
        CoreWebView2WebResourceContext.Ping => ResType.Ping,
        CoreWebView2WebResourceContext.Websocket => ResType.WebSocket,
        _ => ResType.Other,
    };

    private static readonly CoreWebView2WebResourceContext[] FilteredContexts =
    {
        CoreWebView2WebResourceContext.Document, CoreWebView2WebResourceContext.Stylesheet, CoreWebView2WebResourceContext.Image,
        CoreWebView2WebResourceContext.Script, CoreWebView2WebResourceContext.XmlHttpRequest, CoreWebView2WebResourceContext.Fetch,
        CoreWebView2WebResourceContext.Ping, CoreWebView2WebResourceContext.Other,
    };

    private void OnResourceRequested(BrowserTab tab, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var top = tab.TopLevelUrl;
        var pageHost = HostOf(top);
        if (pageHost is null || _env is null) return;
        tab.TotalRequests++; // engellenenler de dahil: sayfanın yapmaya çalıştığı tüm istekler
        if (!_prefs.BlockAds || _prefs.IsDisabledFor(pageHost)) return;

        var url = e.Request.Uri;
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document &&
            string.Equals(url, top, StringComparison.OrdinalIgnoreCase))
            return; // sayfanın kendisi engellenmez

        if (!_filters.ShouldBlock(url, pageHost, MapType(e.ResourceContext))) return;

        e.Response = _env.CreateWebResourceResponse(null, 403, "Blocked", "Content-Type: text/plain");
        tab.BlockedCount++;
        AppState.RecordBlocked(HostOf(url) ?? "?");
        if (tab == Current) UpdateShield();
    }

    private void OnNavigationStarting(BrowserTab tab, CoreWebView2 core, CoreWebView2NavigationStartingEventArgs e)
    {
        var uri = e.Uri;
        tab.IsLoading = true;
        if (tab == Current)
        {
            UpdateLoadingUi();
            HideInfoBar();                          // önceki sayfanın önerisi yeni sayfada anlamsız
            HideFillPopup();
            if (_pending is not null) _pendingNavigated = true; // giriş sonrası sayfa değişti: yenisi yüklenince teklif et
        }

        if (IsWebAddress(uri)) tab.IsStartPage = false; // başlangıç sayfasından bir siteye geçildi
        tab.PageLanguage = null;
        if (tab == Current) UpdateTranslateIcon();
        if (!IsWebAddress(uri))
        {
            tab.TopLevelUrl = null; // data:, about: vb.
            tab.Favicon = null;
            return;
        }

        var host = HostOf(uri);
        var target = uri;
        if (!_prefs.IsDisabledFor(host))
        {
            if (_prefs.StripTrackingParams) target = UrlCleaner.Clean(target);
            if (_prefs.UpgradeToHttps && ShouldUpgrade(target))
                target = "https://" + target["http://".Length..];
        }

        if (target != uri)
        {
            // Adresi temizlenmiş/yükseltilmiş haliyle yeniden başlat.
            e.Cancel = true;
            tab.PendingRedirect = true;
            var upgraded = uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                           target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            Dispatcher.BeginInvoke(() =>
            {
                tab.UpgradeTarget = upgraded ? target : null;
                tab.UpgradeOriginal = upgraded ? "http://" + target["https://".Length..] : null;
                core.Navigate(target);
            });
            return;
        }

        if (!string.Equals(uri, tab.UpgradeTarget, StringComparison.OrdinalIgnoreCase))
        {
            tab.UpgradeTarget = null;
            tab.UpgradeOriginal = null;
        }
        tab.FallbackHttpUrl = null;
        if (HostOf(tab.TopLevelUrl) != host) tab.Favicon = null; // başka siteye geçildi: eski site simgesi kalmasın
        tab.TopLevelUrl = uri;
        tab.BlockedCount = 0;
        tab.TotalRequests = 0;
        tab.NavStartTicks = System.Diagnostics.Stopwatch.GetTimestamp();
        if (tab == Current) UpdateShield();
    }

    // Kozmetik filtre CSS'ini sayfaya enjekte eder. CSP'den etkilenmesin diye (style-src engellemesi) önce
    // oluşturulabilir stil sayfası (adoptedStyleSheets) denenir; olmazsa <style> öğesine düşülür.
    private const string CosmeticScript = """
        (function (css) {
          if (window !== window.top) return;
          var t0 = performance.now(), took = -1;
          function apply() {
            try {
              if ('adoptedStyleSheets' in document && typeof CSSStyleSheet === 'function') {
                var sheet = new CSSStyleSheet();
                sheet.replaceSync(css);
                document.adoptedStyleSheets = Array.prototype.concat.call([], document.adoptedStyleSheets, [sheet]);
                took = performance.now() - t0;
                return true;
              }
            } catch (e) { }
            var p = document.head || document.documentElement;
            if (!p) return false;
            var s = document.createElement('style');
            s.textContent = css;
            p.appendChild(s);
            took = performance.now() - t0;
            return true;
          }
          if (!apply()) {
            var n = 0, t = setInterval(function () { if (apply() || ++n > 100) clearInterval(t); }, 30);
          }
          return took; // yalnızca ölçüm izi için (ms); -1: sonradan uygulanacak
        })(__CSS__);
        """;

    private async void ApplyCosmeticFilter(BrowserTab tab, CoreWebView2 core, CoreWebView2ContentLoadingEventArgs e)
    {
        try
        {
            if (e.IsErrorPage || !_prefs.BlockAds || !_prefs.HideAdPlaceholders) return;
            var host = HostOf(tab.TopLevelUrl);
            if (host is null || _prefs.IsDisabledFor(host)) return;

            var css = AppState.Cosmetic.BuildCss(host);
            if (css.Length == 0) return;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            string script;
            if (ReferenceEquals(css, _cachedCss) && _cachedScript is not null)
            {
                script = _cachedScript;
            }
            else
            {
                script = CosmeticScript.Replace("__CSS__", System.Text.Json.JsonSerializer.Serialize(css));
                _cachedCss = css;
                _cachedScript = script;
            }
            var result = await core.ExecuteScriptAsync(script);
            if (DebugTrace.Enabled)
                DebugTrace.Write($"cosmetic host={host} css={css.Length / 1024}KB roundtrip={sw.ElapsedMilliseconds}ms inpage={result}ms");
        }
        catch
        {
            // Sekme kapanmış ya da sayfa değişmiş olabilir; kozmetik filtre başarısızlığı gezintiyi bozmamalı.
        }
    }

    private bool ShouldUpgrade(string url)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return false;
        var host = HostOf(url);
        if (host is null || _httpAllowed.Contains(host)) return false;
        if (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)) return false;
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _)) return false;
        if (!host.Contains('.')) return false; // tek etiketli iç ağ adları (ör. "router")
        return true;
    }

    private void ShowHttpsFallback(BrowserTab tab, string httpUrl)
    {
        var host = System.Net.WebUtility.HtmlEncode(HostOf(httpUrl) ?? httpUrl);
        tab.FallbackHttpUrl = httpUrl;
        tab.View.CoreWebView2.NavigateToString($$"""
            <!DOCTYPE html><html lang="tr"><head><meta charset="utf-8"><title>Güvenli bağlantı kurulamadı</title>
            <style>
              html,body{height:100%;margin:0;background:#1e1f24;color:#e6e6e6;font-family:Segoe UI,system-ui,sans-serif}
              main{max-width:560px;margin:0 auto;padding:12vh 24px}
              h1{font-weight:400;font-size:26px} p{color:#b6bcc6;line-height:1.55}
              button{margin-top:14px;padding:10px 18px;font-size:14px;border-radius:8px;border:1px solid #4c6ef5;
                background:transparent;color:#e6e6e6;cursor:pointer} button:hover{background:#2d2f36}
            </style></head><body><main>
              <h1>Güvenli bağlantı kurulamadı</h1>
              <p><b>{{host}}</b> HTTPS ile açılamadı. Site güvenli bağlantıyı desteklemiyor ya da erişilemiyor olabilir.</p>
              <p>Şifrelenmemiş HTTP ile devam ederseniz bu sayfayla ağınız arasındaki her şey (yazdıklarınız dahil) başkaları tarafından okunabilir ya da değiştirilebilir.</p>
              <button onclick="window.chrome.webview.postMessage('{{tab.Token}}|allowhttp')">Yine de HTTP ile devam et</button>
            </main></body></html>
            """);
    }

    private void AllowHttpOnce()
    {
        // Yalnızca tarayıcının kendi uyarı sayfası gösterilirken geçerlidir.
        var core = CurrentCore;
        if (core is null || Current?.FallbackHttpUrl is not { } url) return;
        if (IsWebAddress(core.Source)) return; // NavigateToString sayfasının Source'u data:/about:blank olabilir
        var host = HostOf(url);
        if (host is not null) _httpAllowed.Add(host);
        Current.FallbackHttpUrl = null;
        core.Navigate(url);
    }

    private void UpdateShield()
    {
        var blocked = Current?.BlockedCount ?? 0;
        var total = Current?.TotalRequests ?? 0;
        var key = $"{blocked}/{total}";
        if (key == _lastShieldText) return; // sayılar değişmediyse arayüze dokunma
        _lastShieldText = key;
        ShieldCount.Text = blocked.ToString();
        if (blocked > 0) ShieldIcon.Fill = (System.Windows.Media.Brush)FindResource("Accent");
        else ShieldIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
        var text = $"Bu sayfa {total} istek yaptı, {blocked} tanesi engellendi. Gizlilik ve koruma ayarları için tıklayın.";
        ShieldBtn.ToolTip = text;
        System.Windows.Automation.AutomationProperties.SetHelpText(ShieldBtn, $"toplam={total};engellenen={blocked}");
    }

    // ---------------------------------------------------------------- Ayarlar, gizli pencere, indirmeler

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
                Text = "Dikkat: bağlantı şifreli değil (HTTP)",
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
            ShowInfoBar($"Bu site için kayıtlı hesabınız var: {label}{insecure}", "Doldur", () => FillAsync(first));
            return;
        }

        ShowInfoBar($"Bu site için {matches.Count} kayıtlı hesabınız var: {label} ve diğerleri{insecure}", "Doldur", () => FillAsync(first), "Başka hesap ▾", () =>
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
            ShowInfoBar($"{host} şifresini kaydetmek için önce bir şifre kasası oluşturun.", "Kasa oluştur",
                async () => { await ShowVaultAsync(); SavePending(); }, "Şimdi değil", () => _pending = null);
            return;
        }
        if (!vault.IsUnlocked)
        {
            ShowInfoBar($"{host} için şifre ({who}) kaydedilsin mi? Kasa kilitli.", "Kilidi aç ve kaydet",
                async () => { await ShowVaultAsync(); SavePending(); }, "Bu site için hiçbir zaman", NeverSaveForPending);
            return;
        }

        var existing = vault.FindForOrigin(pending.Origin).FirstOrDefault(x => x.Username == pending.Username);
        var insecure = pending.Origin.StartsWith("http://", StringComparison.Ordinal) ? " (dikkat: bağlantı şifreli değil)" : "";
        ShowInfoBar((existing is null ? $"{host} için şifre ({who}) kasaya kaydedilsin mi?" : $"{host} için kayıtlı şifre ({who}) güncellensin mi?") + insecure,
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

    // ---------------------------------------------------------------- Menü (hamburger)

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MenuBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Custom };
        // Menü, düğmenin sağ kenarına hizalanır (pencerenin dışına taşmaz).
        menu.CustomPopupPlacementCallback = (popup, target, _) => new[]
        {
            new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 2), System.Windows.Controls.Primitives.PopupPrimaryAxis.None),
        };
        menu.Resources[System.Windows.Controls.Grid.IsSharedSizeScopeProperty] = true;
        menu.SetValue(System.Windows.Controls.Grid.IsSharedSizeScopeProperty, true);

        void Item(string icon, string header, string gesture, Action action, bool enabled = true)
        {
            var glyph = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource(icon), Width = 16, Height = 16, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            };
            var item = new MenuItem { Header = header, Icon = glyph, InputGestureText = gesture, IsEnabled = enabled, MinWidth = 300 };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        void Sep() => menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });

        Item("IconPlus", "Yeni sekme", "Ctrl+T", () => HandleShortcut("newtab"));
        Item("IconWindow", "Yeni pencere", "Ctrl+N", () => HandleShortcut("newwindow"));
        Item("IconPrivate", "Yeni gizli pencere", "Ctrl+Shift+N", OpenPrivateWindow);
        Sep();
        Item("IconHistory", "Geçmiş", "Ctrl+H", ShowHistory);
        Item("IconBookmarks", "Yer imleri", "Ctrl+Shift+O", ShowBookmarks);
        Item("IconKey", "Şifreler", "", OpenVaultTab);
        Item("IconShield", "Gizlilik ve koruma", "", () => Shield_Click(this, new RoutedEventArgs()));
        Sep();
        Item("IconZoomIn", "Yakınlaştır", "Ctrl +", () => ChangeZoom(+0.1), CurrentCore is not null);
        Item("IconZoomOut", "Uzaklaştır", "Ctrl -", () => ChangeZoom(-0.1), CurrentCore is not null);
        Item("IconZoomReset", "Yakınlaştırmayı sıfırla", "Ctrl 0", () => ChangeZoom(0), CurrentCore is not null);
        Sep();
        Item("IconSearch", "Sayfada bul", "Ctrl+F", ShowFindBar, CurrentCore is not null);
        Item("IconPip", "Resim içinde resim", "Alt+P", () => _ = PictureInPictureAsync(), CurrentCore is not null);
        Item("IconTranslate", $"Sayfayı {Languages.NameOf(TranslateTarget)} diline çevir (Google Çeviri)", "", TranslatePage, IsWebAddress(CurrentCore?.Source));
        Item("IconDownload", "İndirmeler", "Ctrl+J", () => _ = ShowDownloadsAsync());
        Item("IconCamera", "Ekran görüntüsü al", "", () => _ = SaveScreenshotAsync(), CurrentCore is not null);
        Item("IconPrint", "Yazdır…", "Ctrl+P", () => HandleShortcut("print"), CurrentCore is not null);
        Item("IconCode", "Geliştirici araçları", "F12", () => HandleShortcut("devtools"), CurrentCore is not null);
        Item("IconFullscreen", "Tam ekran", "F11", () => HandleShortcut("fullscreen"));
        Sep();
        Item("IconSettings", "Ayarlar", "Ctrl+,", ShowSettings);
        menu.Opened += (_, _) => Anim.FadeIn(menu, -6, 150);
        menu.IsOpen = true;
    }

    private void ChangeZoom(double delta)
    {
        if (Current is not { } tab || tab.View.CoreWebView2 is null) return;
        tab.View.ZoomFactor = delta == 0 ? 1.0 : Math.Clamp(Math.Round(tab.View.ZoomFactor + delta, 2), 0.25, 5.0);
    }

    private void ShowSettings()
    {
        // Ayarlar anında kaydedilir; sekmeden ayrılınca ya da sekme kapanınca sonuçları açık sayfalara uygulanır.
        OpenInternalTab("ayarlar", "Ayarlar", () =>
        {
            var page = new SettingsPage(_prefs, ClearDataAsync, _env?.BrowserVersionString ?? "", OpenVaultTab);
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == "ayarlar") is { } t) CloseTab(t); };
            page.Changed += ApplySettingsEffects; // tema, ana sayfa vb. değişiklikler hemen görünsün
            page.ProfileProvider = () => _isPrivate ? null : _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null)?.Profile;
            page.OpenUrl = url => _ = AddTabAsync(url);
            page.EmbeddedListFactory = key => key == "gecmis"
                ? new ListPage("Geçmiş", () => _history.Items, url => _ = AddTabAsync(url), _history.Remove, _history.Clear, "Tüm geçmiş silinsin mi? Bu işlem geri alınamaz.")
                : new ListPage("Yer imleri", () => _bookmarks.Items, url => _ = AddTabAsync(url), b => { _bookmarks.Remove(b); UpdateStar(); }, () => { _bookmarks.Clear(); UpdateStar(); }, "Tüm yer imleri silinsin mi? Bu işlem geri alınamaz.");
            return page;
        });
    }

    private void OpenPrivateWindow() => new MainWindow(isPrivate: true).Show();

    /// <summary>Web motoru süreçleri çökerse sayfayı toparlamaya çalışır.</summary>
    private void OnProcessFailed(CoreWebView2 core, CoreWebView2ProcessFailedEventArgs e)
    {
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                try { core.Reload(); } catch { /* sekme kapanmış olabilir */ }
                break;
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                MessageBox.Show(this,
                    "Web motoru beklenmedik şekilde kapandı. Bu pencere kapatılacak; tarayıcıyı yeniden açabilirsiniz.",
                    "Vetra", MessageBoxButton.OK, MessageBoxImage.Warning);
                _exitCleanupDone = true;
                Close();
                break;
        }
    }


    /// <summary>Çalıştırılabilir ya da şifresiz (http) indirmelerde, başlamadan önce kullanıcıya sorar.</summary>
    private void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        CheckRiskyDownload(e);
        if (e.Cancel) return;
        // Edge'in kendi indirme balonu yerine Vetra'nın indirme paneli gösterilir.
        e.Handled = true;
        var item = new DownloadItem(e.DownloadOperation);
        DownloadsPanel.Items.Add(item);
        e.DownloadOperation.StateChanged += (_, _) => Dispatcher.BeginInvoke(UpdateDownloadsButton);
        UpdateDownloadsButton();
        DownloadsDot.Visibility = Visibility.Visible;
        _ = ShowDownloadsAsync();
    }

    private void CheckRiskyDownload(CoreWebView2DownloadStartingEventArgs e)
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
            var answer = MessageBox.Show(this,
                $"Dosya: {name}\nKaynak: {host}\n\n{string.Join("\n", reasons)}\n\nİndirilsin mi?",
                "İndirme uyarısı", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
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
        await new PopupWindow(this, ShieldBtn, panel, 540).ShowAsync();
        panel.Commit();

        foreach (var tab in _tabs)
            if (tab.View.CoreWebView2 is { } core) ApplyTrackingPrevention(core);
        if (panel.SiteSettingChanged) CurrentCore?.Reload();
    }

    // ---------------------------------------------------------------- Yer imleri ve geçmiş

    private static bool IsWebAddress(string? url)
        => url is not null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                               url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private void Star_Click(object sender, RoutedEventArgs e) => ToggleBookmark();
    private void Bookmarks_Click(object sender, RoutedEventArgs e) => ShowBookmarks();
    private void History_Click(object sender, RoutedEventArgs e) => ShowHistory();

    private void ToggleBookmark()
    {
        var url = CurrentCore?.Source;
        if (!IsWebAddress(url)) return;
        _bookmarks.Toggle(url!, Current?.Title ?? url!);
        UpdateStar();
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
            "Tüm yer imleri silinsin mi? Bu işlem geri alınamaz.");
    }

    private void ShowHistory()
    {
        OpenListTab("gecmis", "Geçmiş", () => _history.Items, _history.Remove, _history.Clear,
            "Tüm geçmiş silinsin mi? Bu işlem geri alınamaz.");
    }

    private void OpenListTab(string key, string title, Func<IReadOnlyList<PageEntry>> source, Action<PageEntry> remove, Action clear, string question)
    {
        // Bir kayda tıklayınca adres yeni sekmede açılır; liste sekmesi yerinde kalır.
        OpenInternalTab(key, title, () =>
        {
            var page = new ListPage(title, source, url => _ = AddTabAsync(url), remove, clear, question);
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == key) is { } t) CloseTab(t); };
            return page;
        });
    }

    // ---------------------------------------------------------------- Arayüz durumu

    private void RefreshChrome(bool forceAddress)
    {
        UpdateAddress(forceAddress);
        UpdateTranslateIcon();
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
            return;
        }
        if (!force && AddressBox.IsKeyboardFocusWithin) return;
        AddressBox.Text = src is not null && (src.StartsWith("http://") || src.StartsWith("https://")) ? src : "";
    }

    /// <summary>Adres çubuğunun solundaki simge: https kilit, http uyarı, diğerleri arama simgesi.</summary>
    private void UpdateSecurityIcon(string? src)
    {
        string geometry, brush, tip;
        if (src is not null && src.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            geometry = "IconLock"; brush = "FgMuted"; tip = "Bağlantı şifreli (HTTPS)";
        }
        else if (src is not null && src.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            geometry = "IconWarning"; brush = "Warn"; tip = "Bağlantı şifreli değil (HTTP): bu sayfaya girdiğiniz bilgiler okunabilir";
        }
        else
        {
            geometry = "IconSearch"; brush = "FgMuted"; tip = "Ara ya da adres yaz";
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
        ReloadBtn.ToolTip = loading ? "Yüklemeyi durdur" : "Yenile (F5)";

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
        var app = _isPrivate ? "Vetra (Gizli)" : "Vetra";
        Title = Current is { } t && !string.IsNullOrWhiteSpace(t.Title)
            ? $"{t.Title} — {app}"
            : app;
    }

    // ---------------------------------------------------------------- İndirmeler

    private void UpdateDownloadsButton()
    {
        DownloadsBtn.Visibility = _prefs.ShowDownloadsButton || DownloadsPanel.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var active = DownloadsPanel.Items.Any(d => d.InProgress);
        DownloadsIcon.Fill = (System.Windows.Media.Brush)FindResource(active ? "Accent" : "FgMuted");
    }

    private void Downloads_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(DownloadsBtn)) return;
        _ = ShowDownloadsAsync();
    }

    private Task ShowDownloadsAsync()
    {
        DownloadsBtn.Visibility = Visibility.Visible;
        DownloadsDot.Visibility = Visibility.Collapsed;
        UpdateLayout();
        return DownloadsPanel.ShowAsync(this, DownloadsBtn);
    }

    // ---------------------------------------------------------------- Sayfada bul (Ctrl+F)

    private void ShowFindBar()
    {
        if (CurrentCore is null) return;
        var wasHidden = FindBar.Visibility != Visibility.Visible;
        FindBar.Visibility = Visibility.Visible;
        if (wasHidden) Anim.FadeIn(FindBar, -6, 160);
        FindBox.Focus();
        FindBox.SelectAll();
        if (FindBox.Text.Length > 0) _ = StartFindAsync();
    }

    private void HideFindBar()
    {
        if (FindBar.Visibility != Visibility.Visible) return;
        FindBar.Visibility = Visibility.Collapsed;
        foreach (var tab in _tabs)
        {
            try { tab.View.CoreWebView2?.Find.Stop(); } catch { }
        }
    }

    private async Task StartFindAsync()
    {
        if (CurrentCore is not { } core || _env is null) return;
        try
        {
            if (FindBox.Text.Length == 0) { core.Find.Stop(); FindCount.Text = ""; return; }
            var options = _env.CreateFindOptions();
            options.FindTerm = FindBox.Text;
            options.SuppressDefaultFindDialog = true;
            options.ShouldHighlightAllMatches = true;
            await core.Find.StartAsync(options);
            UpdateFindCount();
        }
        catch { FindCount.Text = ""; }
    }

    private void UpdateFindCount()
    {
        try
        {
            if (CurrentCore is not { } core || FindBox.Text.Length == 0) { FindCount.Text = ""; return; }
            var count = core.Find.MatchCount;
            FindCount.Text = count <= 0 ? "Yok" : $"{Math.Max(1, core.Find.ActiveMatchIndex + 1)}/{count}";
            FindCount.Foreground = (System.Windows.Media.Brush)FindResource(count <= 0 ? "Danger" : "FgMuted");
        }
        catch { }
    }

    private void FindBox_TextChanged(object sender, TextChangedEventArgs e) => _ = StartFindAsync();

    private void FindBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { HideFindBar(); Current?.View.Focus(); e.Handled = true; }
        else if (e.Key == Key.Enter)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) FindPrev_Click(sender, e); else FindNext_Click(sender, e);
            e.Handled = true;
        }
    }

    private void FindNext_Click(object sender, RoutedEventArgs e) { try { CurrentCore?.Find.FindNext(); } catch { } }
    private void FindPrev_Click(object sender, RoutedEventArgs e) { try { CurrentCore?.Find.FindPrevious(); } catch { } }
    private void FindClose_Click(object sender, RoutedEventArgs e) => HideFindBar();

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
            ItemsControl.ContainerFromElement(TabList, source) is not ListBoxItem { DataContext: BrowserTab tab } container) return;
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

    // ---------------------------------------------------------------- Adres çubuğu önerileri

    /// <summary>Öneri satırı: Title ve Url (alt satır) görünür, Target açılacak adres.</summary>
    private sealed record Suggestion(string Title, string Url, System.Windows.Media.Geometry Icon, string Target);

    private CancellationTokenSource? _suggestCts;

    private void AddressBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!AddressBox.IsKeyboardFocusWithin) { SuggestPopup.IsOpen = false; return; }
        var text = AddressBox.Text.Trim();
        _suggestCts?.Cancel();
        if (text.Length == 0 || text == CurrentCore?.Source) { SuggestPopup.IsOpen = false; return; }

        var list = LocalSuggestions(text);
        ShowSuggestions(list);

        var cts = _suggestCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            await Task.Delay(120, cts.Token);
            var merged = await WithRemoteSuggestionsAsync(text, cts.Token);
            if (merged is null) return;
            await Dispatcher.InvokeAsync(() =>
            {
                if (cts.IsCancellationRequested || AddressBox.Text.Trim() != text || !AddressBox.IsKeyboardFocusWithin) return;
                ShowSuggestions(merged);
            });
        }, cts.Token);
    }

    /// <summary>
    /// Yerel öneriler + arama motorunun önerileri (gizli pencerede ve ayar kapalıyken motora hiç sorulmaz).
    /// Motordan bir şey gelmezse null (yalnızca yerel liste yeterli).
    /// </summary>
    private async Task<List<Suggestion>?> WithRemoteSuggestionsAsync(string text, CancellationToken token)
    {
        if (_isPrivate || !_prefs.SearchSuggestions || Omnibox.IsAddressLike(text)) return null; // yazılan adresler motora gönderilmez
        var remote = await SearchSuggest.GetAsync(_prefs.SearchEngine, text, token);
        if (token.IsCancellationRequested || remote.Count == 0) return null;
        return await Dispatcher.InvokeAsync(() =>
        {
            var search = (System.Windows.Media.Geometry)FindResource("IconSearch");
            var engine = SearchEngines.NameFor(_prefs);
            var merged = LocalSuggestions(text);
            foreach (var r in remote)
            {
                if (merged.Count >= 10) break;
                if (merged.Any(m => m.Title.Equals(r, StringComparison.CurrentCultureIgnoreCase))) continue;
                merged.Add(new Suggestion(r, engine + " ile ara", search, Omnibox.Resolve(r) ?? r));
            }
            return merged;
        });
    }

    private CancellationTokenSource? _pageSuggestCts;

    /// <summary>Ana sayfadaki arama kutusu için öneriler: aynı liste, sayfaya JSON olarak gönderilir ve kutunun altında gösterilir.</summary>
    private async Task SendStartPageSuggestionsAsync(string text)
    {
        if (text.Length > 300) text = text[..300];
        var core = CurrentCore;
        if (core is null || Current is not { IsStartPage: true }) return;
        _pageSuggestCts?.Cancel();
        var cts = _pageSuggestCts = new CancellationTokenSource();
        var query = text.Trim();

        void Send(List<Suggestion> list)
        {
            if (cts.IsCancellationRequested) return;
            var star = FindResource("IconStar"); var clock = FindResource("IconHistory"); var globe = FindResource("IconGlobe");
            var items = list.Select(x => new
            {
                t = x.Title, s = x.Url, u = x.Target,
                k = ReferenceEquals(x.Icon, star) ? "bookmark" : ReferenceEquals(x.Icon, clock) ? "history" : ReferenceEquals(x.Icon, globe) ? "go" : "search",
            });
            try { core.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new { type = "suggest", q = query, items })); } catch { }
        }

        if (query.Length == 0) { Send(new List<Suggestion>()); return; }
        Send(LocalSuggestions(query));
        try
        {
            await Task.Delay(120, cts.Token);
            var merged = await Task.Run(() => WithRemoteSuggestionsAsync(query, cts.Token), cts.Token);
            if (merged is not null) Send(merged);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Yazılanın kendisi (git / ara), sonra yer imleri ve geçmişten eşleşenler.</summary>
    private List<Suggestion> LocalSuggestions(string text)
    {
        var star = (System.Windows.Media.Geometry)FindResource("IconStar");
        var clock = (System.Windows.Media.Geometry)FindResource("IconHistory");
        var search = (System.Windows.Media.Geometry)FindResource("IconSearch");
        var globe = (System.Windows.Media.Geometry)FindResource("IconGlobe");
        var list = new List<Suggestion>();

        var target = Omnibox.Resolve(text);
        if (target is not null)
        {
            var isSearch = target.StartsWith(SearchEngines.TemplateFor(_prefs).Split("{0}")[0], StringComparison.OrdinalIgnoreCase);
            list.Add(isSearch ? new Suggestion(text, SearchEngines.NameFor(_prefs) + " ile ara", search, target)
                              : new Suggestion(text, "Siteye git", globe, target));
        }

        bool Match(PageEntry p) => p.Url.Contains(text, StringComparison.OrdinalIgnoreCase) || p.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase);
        foreach (var b in _bookmarks.Items.Where(Match).Take(3)) list.Add(new Suggestion(b.Title.Length > 0 ? b.Title : b.Url, b.Url, star, b.Url));
        if (!_isPrivate)
        {
            var history = _history.Items.Where(Match)
                .GroupBy(h => h.Url, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(x => x.Time))
                .Select(g => g.First());
            foreach (var h in history)
            {
                if (list.Count >= 5) break;
                if (list.Any(x => x.Target.Equals(h.Url, StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(new Suggestion(h.Title.Length > 0 ? h.Title : h.Url, h.Url, clock, h.Url));
            }
        }
        return list;
    }

    /// <summary>
    /// Öneri listesi kendiliğinden kapanmaz (StaysOpen): böylece açıkken sekmeye, kapatma düğmesine ya da başka bir yere
    /// yapılan ilk tıklama "boşa" gitmez. Liste; odak adres çubuğundan çıkınca, sekme değişince ya da pencere arka plana geçince kapanır.
    /// </summary>
    private void CloseSuggestions()
    {
        _suggestCts?.Cancel();
        SuggestPopup.IsOpen = false;
    }

    private void AddressBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
        => Dispatcher.BeginInvoke(() => { if (!AddressBox.IsKeyboardFocusWithin && !SuggestList.IsMouseOver) CloseSuggestions(); },
                                  System.Windows.Threading.DispatcherPriority.Input);

    private void ShowSuggestions(List<Suggestion> list)
    {
        SuggestList.ItemsSource = list;
        SuggestList.SelectedIndex = -1;
        SuggestPopup.IsOpen = list.Count > 0 && AddressBox.IsKeyboardFocusWithin;
    }

    private void AddressBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!SuggestPopup.IsOpen) return;
        var count = SuggestList.Items.Count;
        switch (e.Key)
        {
            case Key.Down: SuggestList.SelectedIndex = (SuggestList.SelectedIndex + 1) % count; e.Handled = true; break;
            case Key.Up: SuggestList.SelectedIndex = SuggestList.SelectedIndex <= 0 ? count - 1 : SuggestList.SelectedIndex - 1; e.Handled = true; break;
            case Key.Escape: SuggestPopup.IsOpen = false; e.Handled = true; break;
            case Key.Enter when SuggestList.SelectedItem is Suggestion chosen:
                OpenSuggestion(chosen); e.Handled = true; break;
        }
    }

    private void SuggestList_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(SuggestList, source) is ListBoxItem { DataContext: Suggestion chosen })
            OpenSuggestion(chosen);
    }

    private void OpenSuggestion(Suggestion chosen)
    {
        CloseSuggestions();
        if (CurrentCore is { } core) { core.Navigate(chosen.Target); Current!.View.Focus(); }
        else _ = AddTabAsync(chosen.Target);
    }

    // ---------------------------------------------------------------- Ekran görüntüsü

    /// <summary>Görünen sayfanın görüntüsünü Resimler\Vetra klasörüne PNG olarak kaydeder.</summary>
    private async Task SaveScreenshotAsync()
    {
        if (CurrentCore is not { } core) return;
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Vetra");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"Vetra {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            await using (var stream = File.Create(file))
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            ShowInfoBar("Ekran görüntüsü kaydedildi: " + Path.GetFileName(file), "Klasörde göster",
                () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\""));
        }
        catch (Exception ex)
        {
            ShowToast("Ekran görüntüsü alınamadı: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- Çeviri (Google Çeviri ile, yalnızca istenince)

    private string TranslateTarget => string.IsNullOrWhiteSpace(_prefs.TranslateTarget) ? "tr" : _prefs.TranslateTarget;

    /// <summary>
    /// Görünen sayfayı Google Çeviri üzerinden Türkçe açar. Sayfa adresi yalnızca bu komut seçildiğinde Google'a gider;
    /// WebView2 Edge'in yerleşik çevirmenini içermediği için kendi çeviri motorumuz yoktur.
    /// </summary>
    private void TranslatePage()
    {
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        if (core.Source.Contains(".translate.goog", StringComparison.OrdinalIgnoreCase)) return; // zaten çevrilmiş
        core.Navigate($"https://translate.google.com/translate?sl=auto&tl={TranslateTarget}&u={Uri.EscapeDataString(core.Source)}");
    }

    private void TranslateText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (text.Length > 3000) text = text[..3000];
        _ = AddTabAsync($"https://translate.google.com/?sl=auto&tl={TranslateTarget}&op=translate&text={Uri.EscapeDataString(text)}");
    }

    /// <summary>Sağ tık menüsüne: seçili metin varsa "çevir", yoksa "sayfayı çevir".</summary>
    private void AddTranslateMenuItems(CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        if (_env is null) return;
        try
        {
            var target = e.ContextMenuTarget;
            CoreWebView2ContextMenuItem item;
            if (target.HasSelection && !string.IsNullOrWhiteSpace(target.SelectionText))
            {
                var text = target.SelectionText.Trim();
                var shown = text.Length > 24 ? text[..24] + "…" : text;
                item = _env.CreateContextMenuItem($"“{shown}” metnini {Languages.NameOf(TranslateTarget)} diline çevir", null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => TranslateText(text));
            }
            else if (target.Kind == CoreWebView2ContextMenuTargetKind.Page && IsWebAddress(core.Source))
            {
                item = _env.CreateContextMenuItem($"Sayfayı {Languages.NameOf(TranslateTarget)} diline çevir", null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(TranslatePage);
            }
            else return;
            e.MenuItems.Insert(0, _env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
            e.MenuItems.Insert(0, item);
        }
        catch { /* menü değiştirilemezse varsayılan menü kalır */ }
    }

    // ---------------------------------------------------------------- Resim içinde resim

    /// <summary>
    /// Menüden: sayfadaki en büyük (tercihen oynayan) videoyu küçük pencereye alır. Tarayıcı bunu reddederse
    /// (menü tıklaması sayfaya "kullanıcı hareketi" sayılmayabilir) videodaki düğme ya da Alt+P önerilir.
    /// </summary>
    private async Task PictureInPictureAsync()
    {
        if (CurrentCore is not { } core) return;
        try
        {
            var result = await core.ExecuteScriptAsync("window.__vetraPip ? window.__vetraPip() : 'off'");
            if (result.Contains("none")) { ShowToast("Bu sayfada küçültülecek bir video yok."); return; }
            if (result.Contains("off")) { ShowToast("Resim içinde resim bu sayfada kullanılamıyor (Ayarlar > Görünüm'den açılabilir)."); return; }
            await Task.Delay(700);
            var active = await core.ExecuteScriptAsync("!!document.pictureInPictureElement");
            if (result.Contains("requested") && active != "true")
                ShowToast("Videonun üzerine gelince çıkan \"Küçült\" düğmesine basın ya da Alt+P'ye basın.");
        }
        catch { }
    }

    // ---------------------------------------------------------------- Mağazadan uzantı ekleme

    private string? _storeOffered;

    private void OfferStoreInstall(CoreWebView2 core)
    {
        if (_isPrivate || Extensions.StorePageOf(core.Source) is not { } page) return;
        if (_storeOffered == page.Id) return;
        _storeOffered = page.Id;
        if (_prefs.Extensions.Any(x => x.Folder.EndsWith(page.Id, StringComparison.OrdinalIgnoreCase)))
        {
            ShowInfoBar("Bu uzantı Vetra'da zaten yüklü.", "Uzantıları yönet", OpenExtensionsSettings, icon: "IconPuzzle");
            return;
        }
        ShowInfoBar("Mağazanın “ekle” düğmesi Vetra'da çalışmaz. Bu uzantıyı Vetra'ya buradan ekleyebilirsiniz.", "Vetra'ya ekle", async () =>
        {
            ShowInfoBar("Uzantı indiriliyor ve yükleniyor…", null, null, icon: "IconPuzzle");
            try
            {
                var name = await Extensions.InstallFromStoreAsync(core.Profile, _prefs, page.Id, page.Edge, this);
                ShowInfoBar($"“{name}” eklendi. Sayfalarda tam çalışması için Vetra'yı yeniden başlatın.", "Uzantıları yönet", OpenExtensionsSettings, icon: "IconPuzzle");
            }
            catch (OperationCanceledException)
            {
                _storeOffered = null;
                ShowToast("Uzantı kurulumu iptal edildi.");
            }
            catch (Exception ex)
            {
                ShowInfoBar("Uzantı eklenemedi: " + ex.Message, "Tekrar dene", () => { _storeOffered = null; OfferStoreInstall(core); }, icon: "IconPuzzle");
            }
        }, icon: "IconPuzzle");
    }

    private void OpenExtensionsSettings()
    {
        ShowSettings();
        if (_tabs.FirstOrDefault(t => t.InternalKey == "ayarlar")?.Page is SettingsPage page) page.ShowPage(7);
    }

    // ---------------------------------------------------------------- Otomatik çeviri

    /// <summary>
    /// Sayfa yüklenince dili okunur (sayfanın kendi bildirdiği dil). Hedef dilden farklıysa adres çubuğunda çeviri simgesi
    /// belirir (üstte çubuk çıkmaz). Yalnızca "her zaman çevir" listesindeki diller kendiliğinden çevrilir; çeviri ayarı
    /// kapalıysa hiçbir şey olmaz.
    /// </summary>
    private async Task OfferTranslationAsync(BrowserTab tab, CoreWebView2 core)
    {
        try
        {
            tab.PageLanguage = null;
            var url = core.Source;
            if (!IsWebAddress(url)) { if (tab == Current) UpdateTranslateIcon(); return; }
            if (IsTranslatedUrl(url)) { if (tab == Current) UpdateTranslateIcon(); return; }

            var raw = await core.ExecuteScriptAsync("(document.documentElement.lang || '').toLowerCase()");
            var lang = raw.Trim('"');
            if (lang.Length >= 2) lang = lang[..2];
            if (core.Source != url) return;
            tab.PageLanguage = lang.Length == 2 && lang.All(char.IsAsciiLetterLower) && lang != TranslateTarget && !_prefs.NeverTranslateLanguages.Contains(lang) ? lang : null;
            if (tab == Current) UpdateTranslateIcon();

            if (tab.PageLanguage is { } l && _prefs.OfferTranslate && _prefs.AlwaysTranslateLanguages.Contains(l) && tab == Current)
                TranslatePage();
        }
        catch { /* çeviri isteğe bağlıdır */ }
    }

    private static bool IsTranslatedUrl(string? url)
        => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.EndsWith(".translate.goog", StringComparison.OrdinalIgnoreCase);

    /// <summary>"www-ornek-com.translate.goog/yol?_x_tr_sl=…" adresinden özgün adresi geri çıkarır.</summary>
    private static string? OriginalOfTranslated(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.Host.EndsWith(".translate.goog", StringComparison.OrdinalIgnoreCase)) return null;
        var label = u.Host[..^".translate.goog".Length];
        var host = string.Join("-", label.Split("--").Select(part => part.Replace('-', '.')));
        var query = string.Join("&", u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("_x_tr_")));
        return $"https://{host}{u.AbsolutePath}{(query.Length > 0 ? "?" + query : "")}{u.Fragment}";
    }

    /// <summary>Adres çubuğundaki çeviri simgesi: sayfa başka dildeyse görünür, çevrilmiş sayfada vurgu renginde.</summary>
    private void UpdateTranslateIcon()
    {
        var src = CurrentCore?.Source;
        var translated = IsTranslatedUrl(src);
        var show = _prefs.OfferTranslate && (translated || Current?.PageLanguage is not null);
        AddrTranslateBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (translated) AddrTranslateIcon.Fill = (System.Windows.Media.Brush)FindResource("Accent");
        else AddrTranslateIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
    }

    private void AddrTranslate_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(AddrTranslateBtn) || CurrentCore is not { } core) return;
        var src = core.Source;
        var to = Languages.NameOf(TranslateTarget);
        var root = new StackPanel { Margin = new Thickness(16) };
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        PopupWindow? popup = null;
        Button Btn(string text, Action action, bool primary = false)
        {
            var b = new Button { Content = text, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, IsDefault = primary };
            b.Click += (_, _) => { popup?.CloseOnce(); action(); };
            return b;
        }

        if (IsTranslatedUrl(src))
        {
            root.Children.Add(new TextBlock { Text = $"Sayfa {to} diline çevrildi (Google Çeviri).", TextWrapping = TextWrapping.Wrap, Foreground = Res("Fg") });
            if (OriginalOfTranslated(src) is { } original) root.Children.Add(Btn("Orijinalini göster", () => core.Navigate(original), true));
        }
        else if (Current?.PageLanguage is { } lang)
        {
            var from = Languages.NameOf(lang);
            var always = _prefs.AlwaysTranslateLanguages.Contains(lang);
            root.Children.Add(new TextBlock { Text = $"Bu sayfa {from}.", TextWrapping = TextWrapping.Wrap, Foreground = Res("Fg"), FontSize = 14 });
            root.Children.Add(Btn($"{to} diline çevir", TranslatePage, true));
            root.Children.Add(Btn(always ? $"{from} artık kendiliğinden çevrilmesin" : $"{from} her zaman kendiliğinden çevrilsin", () =>
            {
                if (always) _prefs.AlwaysTranslateLanguages.Remove(lang);
                else { _prefs.AlwaysTranslateLanguages.Add(lang); _prefs.NeverTranslateLanguages.Remove(lang); TranslatePage(); }
                _prefs.Save();
            }));
            root.Children.Add(Btn($"{from} sayfalarda simgeyi gösterme", () =>
            {
                if (!_prefs.NeverTranslateLanguages.Contains(lang)) _prefs.NeverTranslateLanguages.Add(lang);
                _prefs.AlwaysTranslateLanguages.Remove(lang);
                _prefs.Save();
                Current!.PageLanguage = null;
                UpdateTranslateIcon();
            }));
        }
        else return;
        root.Children.Add(new TextBlock { Text = "Çeviri ayarları: Ayarlar > Çeviri", Foreground = Res("FgDim"), FontSize = 12, Margin = new Thickness(0, 12, 0, 0) });
        popup = new PopupWindow(this, AddrTranslateBtn, root, 320);
        _ = popup.ShowAsync();
    }
}
