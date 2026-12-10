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
          addEventListener('keydown', function (e) {
            var k = (e.key || '').toLowerCase(), c = e.ctrlKey || e.metaKey, m = null;
            if (c && !e.shiftKey && !e.altKey) {
              if (k === 't') m = 'newtab';
              else if (k === 'w') m = 'closetab';
              else if (k === 'l') m = 'address';
              else if (k === 'd') m = 'bookmark';
              else if (k === 'h') m = 'history';
              else if (k === ',') m = 'settings';
              else if (k === 'tab') m = 'nexttab';
            } else if (c && e.shiftKey && !e.altKey) {
              if (k === 'tab') m = 'prevtab';
              else if (k === 'o') m = 'bookmarks';
              else if (k === 'n') m = 'privatewindow';
            } else if (e.altKey && !c && !e.shiftKey) {
              if (k === 'arrowleft') m = 'back';
              else if (k === 'arrowright') m = 'forward';
            } else if (k === 'f6') m = 'address';
            if (m) { e.preventDefault(); window.chrome.webview.postMessage('__T__|' + m); }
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
    }

    private readonly System.Windows.Threading.DispatcherTimer _shieldTimer;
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
            var dataFolder = _privateFolder ?? Path.Combine(AppData.Folder, "WebView2");
            _env = await CoreWebView2Environment.CreateAsync(null, dataFolder);
            AppState.EnsureFilters(); // kurallar arka planda yüklenir
            if (!_isPrivate) CleanStalePrivateFolders();
            await AddTabAsync(null);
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

    private async void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        // Son normal pencere kapanırken, istenmişse çerez/önbellek/geçmişi sil.
        if (_exitCleanupDone || _isPrivate) return;
        var lastNormal = Application.Current.Windows.OfType<MainWindow>().Count(w => !w._isPrivate) <= 1;
        var wantsCleanup = _prefs.ClearCookiesOnExit || _prefs.ClearCacheOnExit || _prefs.ClearHistoryOnExit;
        if (!lastNormal || !wantsCleanup) return;

        e.Cancel = true; // temizlik bitene kadar pencere açık kalır
        _exitCleanupDone = true;
        try { await ClearDataAsync(_prefs.ClearCookiesOnExit, _prefs.ClearCacheOnExit, _prefs.ClearHistoryOnExit); }
        catch { /* temizlik başarısız olsa da kapanışı engelleme */ }
        Close();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        _shieldTimer.Stop();
        _history.Flush();
        foreach (var tab in _tabs) tab.View.Dispose();
        if (_privateFolder is not null) _ = DeleteFolderWithRetryAsync(_privateFolder);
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
        var view = new WebView2 { Visibility = Visibility.Collapsed };
        var tab = new BrowserTab(view);
        ContentHost.Children.Add(view);
        _tabs.Add(tab);
        TabList.SelectedItem = tab;

        if (_isPrivate)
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
            view.CoreWebView2.NavigateToString(StartPage.Build(tab.Token, SearchEngines.NameFor(_prefs), TopSites(), AppState.TotalBlocked));
            AddressBox.Focus();
        }
        else
        {
            view.CoreWebView2.Navigate(url);
        }
        RefreshChrome(forceAddress: true);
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
        core.WebMessageReceived += (_, e) =>
        {
            if (tab != Current) return; // arka plandaki sekme kısayol tetikleyemez
            string message;
            try { message = e.TryGetWebMessageAsString(); } catch { return; }
            var sep = message.IndexOf('|');
            if (sep < 0 || message[..sep] != tab.Token) return;
            HandleMessage(message[(sep + 1)..]);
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
                tab.Favicon = LoadImage(stream);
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
            }
        };

        ApplyTrackingPrevention(core);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All,
            CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += (_, e) => OnResourceRequested(tab, e);
        core.NavigationStarting += (_, e) => OnNavigationStarting(tab, core, e);
        core.DownloadStarting += (_, e) =>
        {
            tab.IsLoading = false; // indirmeye dönen gezinmede yüklenme çubuğu takılı kalmasın
            if (tab == Current) UpdateLoadingUi();
            OnDownloadStarting(e);
        };
        core.ContentLoading += (_, e) => ApplyCosmeticFilter(tab, core, e);
        core.ProcessFailed += (_, e) => Dispatcher.BeginInvoke(() => OnProcessFailed(core, e));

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
        _tabs.Remove(tab);
        ContentHost.Children.Remove(tab.View);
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
            tab.View.Visibility = tab == Current ? Visibility.Visible : Visibility.Collapsed;
        }
        RefreshChrome(forceAddress: true);

        // Sekme değişince (ya da biri kapanınca) odak sayfaya geçsin; yoksa klavye kısayolları sessizce durur.
        Dispatcher.BeginInvoke(() => Current?.View.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) => _ = AddTabAsync(null);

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
        if (e.Key == Key.Enter)
        {
            var target = Omnibox.Resolve(AddressBox.Text);
            if (target is not null && CurrentCore is not null)
            {
                CurrentCore.Navigate(target);
                Current!.View.Focus();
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

        string? command = null;
        if (ctrl && !alt && key == Key.T) command = "newtab";
        else if (ctrl && !alt && key == Key.W) command = "closetab";
        else if ((ctrl && !alt && key == Key.L) || key == Key.F6) command = "address";
        else if (key == Key.F5 || (ctrl && key == Key.R)) command = "reload";
        else if (ctrl && !shift && key == Key.D) command = "bookmark";
        else if (ctrl && !shift && key == Key.H) command = "history";
        else if (ctrl && shift && key == Key.O) command = "bookmarks";
        else if (ctrl && shift && key == Key.N) command = "privatewindow";
        else if (ctrl && !shift && key == Key.OemComma) command = "settings";
        else if (alt && !ctrl && key == Key.Left) command = "back";
        else if (alt && !ctrl && key == Key.Right) command = "forward";
        else if (ctrl && key == Key.Tab) command = shift ? "prevtab" : "nexttab";

        if (command is not null)
        {
            HandleShortcut(command);
            e.Handled = true;
        }
    }

    /// <summary>Hem araç çubuğundan hem sayfa içinden gelen kısayolların ortak girişi.</summary>
    private void HandleShortcut(string command)
    {
        switch (command)
        {
            case "newtab": _ = AddTabAsync(null); break;
            case "closetab": if (Current is { } t) CloseTab(t); break;
            case "address": AddressBox.Focus(); break;
            case "reload": CurrentCore?.Reload(); break;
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
            // Bilinmeyen komutlar yok sayılır.
        }
    }

    /// <summary>Sayfadan gelen (anahtarı doğrulanmış) mesajlar: "komut" ya da "komut|veri".</summary>
    private void HandleMessage(string body)
    {
        var sep = body.IndexOf('|');
        var command = sep < 0 ? body : body[..sep];
        if (command == "search")
        {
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
        if (tab == Current) UpdateLoadingUi();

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

    private void Settings_Click(object sender, RoutedEventArgs e) => ShowSettings();

    private void ShowSettings()
    {
        var window = new SettingsWindow(_prefs, () => ClearDataAsync(cookies: true, cache: true, history: true)) { Owner = this };
        if (window.ShowDialog() != true) return;

        Omnibox.SearchTemplate = SearchEngines.TemplateFor(_prefs);
        foreach (var tab in _tabs)
            if (tab.View.CoreWebView2 is { } core) ApplyTrackingPrevention(core);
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

    private static readonly HashSet<string> RiskyExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".appx", ".bat", ".cmd", ".com", ".scr", ".ps1", ".vbs", ".vbe", ".js", ".jse",
        ".wsf", ".hta", ".jar", ".lnk", ".reg", ".dll", ".docm", ".xlsm", ".pptm",
    };

    /// <summary>Çalıştırılabilir ya da şifresiz (http) indirmelerde, başlamadan önce kullanıcıya sorar.</summary>
    private void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        var name = Path.GetFileName(e.ResultFilePath ?? "");
        var risky = RiskyExtensions.Contains(Path.GetExtension(name));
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

    private void Shield_Click(object sender, RoutedEventArgs e)
    {
        var top = Current?.TopLevelUrl;
        var host = IsWebAddress(top) ? HostOf(top) : null;
        var window = new PrivacyWindow(_prefs, host, _filters, Current?.BlockedCount ?? 0,
            AppState.TotalBlocked, AppState.TopBlocked(8)) { Owner = this };
        window.ShowDialog();

        foreach (var tab in _tabs)
            if (tab.View.CoreWebView2 is { } core) ApplyTrackingPrevention(core);
        if (window.SiteSettingChanged) CurrentCore?.Reload();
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
        new ListWindow("Yer imleri", () => _bookmarks.Items, OpenInCurrentTab,
            entry => { _bookmarks.Remove(entry); UpdateStar(); },
            () => { _bookmarks.Clear(); UpdateStar(); },
            "Tüm yer imleri silinsin mi? Bu işlem geri alınamaz.") { Owner = this }.ShowDialog();
    }

    private void ShowHistory()
    {
        new ListWindow("Geçmiş", () => _history.Items, OpenInCurrentTab,
            _history.Remove, _history.Clear,
            "Tüm geçmiş silinsin mi? Bu işlem geri alınamaz.") { Owner = this }.ShowDialog();
    }

    // ---------------------------------------------------------------- Arayüz durumu

    private void RefreshChrome(bool forceAddress)
    {
        UpdateAddress(forceAddress);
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
}
