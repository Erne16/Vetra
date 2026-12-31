using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CefSharp;
using CefSharp.DevTools;
using CefSharp.Wpf.HwndHost;

namespace Vetra.Cef;

/// <summary>
/// Microsoft WebView2 kontrolünün yerini alan bağımsız Chromium (CEF HwndHost) görünümü.
/// </summary>
public sealed class VetraWebView : Grid, IDisposable
{
    private ChromiumWebBrowser? _browser;
    private VetraWebCore? _core;
    private System.Windows.Threading.DispatcherTimer? _zoomTimer;
    private bool _disposed;
    private VetraWebCore? _closing;
    private bool _hostsPopup; // tarayıcıyı bir sayfanın window.open çağrısı oluşturdu

    public VetraWebCore? Core => _core;
    public VetraWebCore? CoreWebView2 => _core;
    public System.Drawing.Color DefaultBackgroundColor { get; set; } = System.Drawing.Color.FromArgb(23, 24, 28);

    private double _zoomFactor = 1.0;
    public double ZoomFactor
    {
        get => _zoomFactor;
        set
        {
            var clamped = Math.Clamp(value, 0.25, 5.0);
            if (Math.Abs(_zoomFactor - clamped) < 0.001) return;
            _zoomFactor = clamped;
            if (_browser is { IsBrowserInitialized: true })
            {
                // CEF yakınlaştırma seviyesi logaritmik ölçeklidir: ZoomFactor = 1.2 ^ ZoomLevel
                _browser.ZoomLevel = Math.Log(clamped, 1.2);
            }
        }
    }

    public event EventHandler? ZoomFactorChanged;

    private static readonly Dictionary<string, IRequestContext> PrivateSessions = new();

    /// <summary>Tek kullanımlık sekme profili kapanınca bellek içi oturumunu bırakır (başka sekme aynı profili kullanmıyorsa çağrılır).</summary>
    public static void ReleaseDisposableSession(string profileName)
    {
        if (string.IsNullOrEmpty(profileName)) return;
        lock (PrivateSessions)
        {
            if (PrivateSessions.Remove("p:" + profileName, out var ctx)) { try { ctx.Dispose(); } catch { } }
        }
    }

    /// <summary>Gizli pencere kapanınca bellek içi oturumunu (çerezler dahil) bırakır.</summary>
    public static void ReleasePrivateSession(string sessionKey)
    {
        if (string.IsNullOrEmpty(sessionKey)) return;
        lock (PrivateSessions)
        {
            if (PrivateSessions.Remove("w:" + sessionKey, out var ctx)) { try { ctx.Dispose(); } catch { } }
        }
    }

    public async Task EnsureCoreAsync(VetraEnvironment? env = null, VetraControllerOptions? options = null)
    {
        if (_core is not null || _disposed) return;

        IRequestContext? reqCtx = null;
        string? containerCache = null;

        if (options is not null && (options.IsInPrivateModeEnabled || !string.IsNullOrEmpty(options.ProfileName)))
        {
            if (options.IsInPrivateModeEnabled)
            {
                // Boş CachePath = yalnızca bellekte tutulan gizli/tek kullanımlık profil.
                // Aynı gizli pencerenin (ya da aynı tek kullanımlık profilin) sekmeleri tek oturumu paylaşır.
                var sessionId = !string.IsNullOrEmpty(options.ProfileName) ? "p:" + options.ProfileName
                    : !string.IsNullOrEmpty(options.SessionKey) ? "w:" + options.SessionKey : null;
                if (sessionId is null) reqCtx = new RequestContext(new RequestContextSettings { CachePath = "", PersistSessionCookies = false });
                else
                {
                    lock (PrivateSessions)
                    {
                        if (!PrivateSessions.TryGetValue(sessionId, out reqCtx))
                            PrivateSessions[sessionId] = reqCtx = new RequestContext(new RequestContextSettings { CachePath = "", PersistSessionCookies = false });
                    }
                }
            }
            else if (!string.IsNullOrEmpty(options.ProfileName))
            {
                containerCache = Path.Combine(CefRuntimeHost.ContainersRoot, options.ProfileName);
                Directory.CreateDirectory(containerCache);
                reqCtx = new RequestContext(new RequestContextSettings { CachePath = containerCache, PersistSessionCookies = true });
            }
        }

        await FinishAsync(CreateControl(reqCtx, containerCache, isMainProfile: reqCtx is null, popup: false));
    }

    /// <summary>
    /// Sayfanın açtığı pencereyi (window.open, yeni sekmeye giden form) bu görünümde barındırmak için denetimi hazırlar. Tarayıcıyı motorun kendisi
    /// oluşturur: açan sayfa pencereyi yönetebilir, form verisi ve oturum korunur. Pencere hazır değilse null.
    /// </summary>
    internal CefSharp.Wpf.HwndHost.ChromiumWebBrowser? PrepareForPopup(VetraWebCore opener, out Task ready)
    {
        ready = Task.CompletedTask;
        if (_core is not null || _disposed) return null;
        var control = CreateControl(opener.GetRequestContext(), opener.ContainerCachePath, opener.IsMainProfile, popup: true);
        if (control.Handle == IntPtr.Zero) { Dispose(); return null; }
        ready = FinishAsync(control);
        return control;
    }

    private VetraBrowserControl CreateControl(IRequestContext? reqCtx, string? containerCache, bool isMainProfile, bool popup)
    {
        Background = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromRgb(DefaultBackgroundColor.R, DefaultBackgroundColor.G, DefaultBackgroundColor.B));

        var control = new VetraBrowserControl
        {
            Address = popup ? null : "about:blank",
            RequestContext = reqCtx,
            ActivateBrowserOnCreation = false,
            BrowserSettings = new BrowserSettings
            {
                BackgroundColor = (uint)((255 << 24) | (DefaultBackgroundColor.R << 16) | (DefaultBackgroundColor.G << 8) | DefaultBackgroundColor.B),
            },
        };

        _hostsPopup = popup;
        if (popup) control.WaitForPopup();
        _browser = control;
        // Motorun iş parçacıklarından gelen çağrılar alanı (_core) değil bu yereli kullanır: sayfa hâlâ yüklenirken sekme ya da pencere
        // kapatılınca alan boşalır ve son istek bütün tarayıcıyı çökertirdi.
        var core = _core = new VetraWebCore(this, _browser, containerCache) { IsMainProfile = isMainProfile, IsAdoptedPopup = popup };
        _browser.RequestHandler = new VetraCefRequestHandler(core, core.RaiseWebResourceRequested);
        _browser.DisplayHandler = new VetraCefDisplayHandler(_core);
        _browser.LifeSpanHandler = new VetraCefLifeSpanHandler(_core);
        _browser.LoadHandler = new VetraCefLoadHandler(_core);
        _browser.DownloadHandler = new VetraCefDownloadHandler(_core);
        _browser.MenuHandler = new VetraCefContextMenuHandler(_core);
        _browser.PermissionHandler = new VetraCefPermissionHandler(_core);
        _browser.FindHandler = new VetraCefFindHandler(_core.Find);
        _browser.FocusHandler = new VetraCefFocusHandler(_core);
        _browser.KeyboardHandler = new VetraCefKeyboardHandler(_core);
        _browser.DialogHandler = new VetraCefDialogHandler(_core);
        _browser.JsDialogHandler = new VetraCefJsDialogHandler(_core);
        _browser.JavascriptMessageReceived += (_, e) =>
        {
            var msg = e.Message?.ToString();
            if (msg is null) return;
            if (msg == "__vetra_audio__|1") { core.UpdateAudioFromEngine(true); return; }
            if (msg == "__vetra_audio__|0") { core.UpdateAudioFromEngine(false); return; }
            core.RaiseWebMessageReceived(msg);
        };

        _initialized = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnInit(object? s, EventArgs e)
        {
            if (!control.IsBrowserInitialized) return;
            control.IsBrowserInitializedChanged -= OnInit;
            _initialized.TrySetResult();
        }
        control.IsBrowserInitializedChanged += OnInit;

        Children.Add(control);
        if (popup) UpdateLayout(); // penceresi ve boyutu, motor tarayıcıyı içine kurmadan önce hazır olmalı
        if (control.IsBrowserInitialized) _initialized.TrySetResult();
        return control;
    }

    private TaskCompletionSource _initialized = new();

    private async Task FinishAsync(VetraBrowserControl control)
    {
        var core = _core!;
        await _initialized.Task;
        await core.OnBrowserReadyAsync();
        _ = UncoverWhenPaintedAsync(control, core);
        StartZoomWatcher();
    }

    /// <summary>İlk kare çizilince sayfayı gösterir. Gezinme beklemeyi yarıda keserse yeniden denenir; her durumda en geç 3 sn sonra gösterilir.</summary>
    private static async Task UncoverWhenPaintedAsync(VetraBrowserControl control, VetraWebCore core)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 3000 && !await core.WaitForFirstFrameAsync(3000 - (int)sw.ElapsedMilliseconds))
            await Task.Delay(30);
        DebugTrace.Mark("sayfa alanı gösterildi");
        try { control.Uncover(); } catch { /* sekme bu arada kapatıldı */ }
    }

    private void StartZoomWatcher()
    {
        if (_zoomTimer is not null) return;
        _zoomTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _zoomTimer.Tick += async (_, _) =>
        {
            if (_disposed || Visibility != Visibility.Visible || _browser is not { IsBrowserInitialized: true }) return;
            try
            {
                var level = await _browser.GetZoomLevelAsync();
                var factor = Math.Clamp(Math.Round(Math.Pow(1.2, level), 2), 0.25, 5.0);
                if (Math.Abs(factor - _zoomFactor) >= 0.01)
                {
                    _zoomFactor = factor;
                    RaiseZoomChanged();
                }
            }
            catch { }
        };
        _zoomTimer.Start();
    }

    public Task EnsureCoreWebView2Async(VetraEnvironment? env = null, VetraControllerOptions? options = null)
        => EnsureCoreAsync(env, options);

    public void Reload() => _core?.Reload();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetFocus();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsChild(IntPtr parent, IntPtr child);

    /// <summary>Klavye şu an bu sayfada mı? WPF'in odak bilgisi yetmez: sayfanın penceresi Chromium'undur, tıklama WPF'e hiç uğramaz.</summary>
    public bool HasNativeFocus => _browser is { } b && b.Handle != IntPtr.Zero && IsChild(b.Handle, GetFocus());

    /// <summary>Bu pencere (Chromium'un iç pencerelerinden biri) bu sayfaya mı ait?</summary>
    public bool Owns(IntPtr window) => _browser is { } b && b.Handle != IntPtr.Zero && IsChild(b.Handle, window);

    public new bool Focus()
    {
        if (_browser is null) return base.Focus();
        if (HasNativeFocus) return true; // klavye zaten sayfada: yeniden vermek sayfaya bir an odak kaybettirir, tıklanan açılır liste kapanırdı
        var focused = _browser.Focus();
        // WPF odağın zaten burada olduğunu sanıyorsa Focus() hiçbir şey yapmaz; klavye gerçekte sayfada değilse motora doğrudan söylenir.
        if (_browser.IsBrowserInitialized && !HasNativeFocus) { try { _browser.GetBrowserHost()?.SetFocus(true); } catch { } }
        return focused;
    }

    public void Sleep()
    {
        if (_disposed || _browser is null) return;
        _zoomTimer?.Stop();
        _closing = _core;
        _core?.Dispose();
        _core = null;
        CloseBrowser();
    }

    /// <summary>
    /// Önce motor kapatılır, denetim pencereden sonra çıkarılır. Tersi sırada WPF, motorun yaşayan penceresini gizli bir pencereye taşıyıp hemen
    /// ardından yok ediyordu; motor bu sırada kendi pencere iş parçacığında çöküp bütün Vetra'yı kapatabiliyordu.
    /// </summary>
    private void CloseBrowser()
    {
        if (_browser is not { } browser) return;
        _browser = null;
        // "Ayrılmak istiyor musunuz?" diyen sayfa, sorusu yanıtlanana dek kapanmayı bekletir. Vetra soruyu sekme kapanmadan sorar (bkz.
        // MainWindow.Leaving); burada zorlanmazsa sayfa, sekmesi gittikten sonra görünmeden çalışmayı sürdürüyordu.
        try
        {
            if (browser.IsBrowserInitialized) browser.GetBrowserHost()?.CloseBrowser(true);
            // Sayfanın açtığı pencere, işleyicileri bağlıyken bitirilir (bkz. VetraCefLifeSpanHandler.DoClose). Denetim önce bırakılırsa motor
            // "kapan" iletisini en üstteki pencereye gönderiyor ve bütün Vetra kapanıyordu.
            if (_hostsPopup && _closing is { } closing) closing.WaitUntilClosed(1500);
        }
        catch { }
        try { browser.Dispose(); } catch { }
        Children.Remove(browser);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _zoomTimer?.Stop();
        _closing = _core;
        _core?.Dispose();
        _core = null;
        CloseBrowser();
    }

    internal void RaiseZoomChanged() => ZoomFactorChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class VetraWebCore : IDisposable
{
    private const string WebMessageShimScript = """
        (function(){
          // Sekme kapanırken "ayrılmak istiyor musunuz" sorusunu Vetra sorar. Yanıttan sonra sayfanınki susturulur: motor onu bir kez daha,
          // kapanan sekmenin görünmeyen penceresinde sorup Vetra'yı kilitliyordu. Sayfanın betiklerinden önce eklendiği için ilk bu çalışır.
          var leaving = false;
          addEventListener('beforeunload', function(e){ if (leaving) e.stopImmediatePropagation(); }, true);
          window.__vetraLeave = function(){
            leaving = true;
            for (var i = 0; i < frames.length; i++) { try { frames[i].__vetraLeave(); } catch(e) {} }
          };
          var listeners = [];
          window.chrome = window.chrome || {};
          window.chrome.webview = {
            postMessage: function(m){
              if (window.CefSharp && typeof CefSharp.PostMessage === 'function')
                CefSharp.PostMessage(typeof m === 'string' ? m : JSON.stringify(m));
            },
            addEventListener: function(t, fn){
              if (t === 'message' && typeof fn === 'function') listeners.push(fn);
            }
          };
          window.__vetraDispatchMessage = function(data){
            for (var i = 0; i < listeners.length; i++) {
              try { listeners[i]({ data: data }); } catch(e) {}
            }
          };
          var lastAud = false;
          function checkAud(){
            var playing = false;
            try {
              var els = document.querySelectorAll('video,audio');
              for (var i = 0; i < els.length; i++) {
                var m = els[i];
                if (!m.paused && !m.ended && !m.muted && m.volume > 0 && m.readyState >= 2) { playing = true; break; }
              }
            } catch(e){}
            if (playing !== lastAud) {
              lastAud = playing;
              if (window.CefSharp && typeof CefSharp.PostMessage === 'function')
                CefSharp.PostMessage('__vetra_audio__|' + (playing ? '1' : '0'));
            }
          }
          ['play','playing','pause','ended','volumechange','emptied'].forEach(function(ev){
            document.addEventListener(ev, checkAud, true);
          });
          setInterval(checkAud, 1500);
        })();
        """;

    internal const string VirtualOrigin = "http://vetra.localhost/";

    private readonly VetraWebView _owner;
    private readonly ChromiumWebBrowser _browser;
    private DevToolsClient? _devTools;
    private readonly Dictionary<string, string> _docScripts = new();
    private readonly FrameScripts _frameScripts = new();
    private volatile string? _virtualHtml;
    private static int _virtualSeq;
    private volatile string _source = "";
    private volatile string _title = "";
    private volatile string _faviconUri = "";
    private volatile bool _canGoBack;
    private volatile bool _canGoForward;
    private volatile bool _isMuted;
    private volatile bool _containsFullscreen;
    private volatile bool _isAudioPlaying;
    private volatile bool _disposed;

    internal string? ContainerCachePath { get; }
    /// <summary>Gizli, tek kullanımlık ya da konteyner değil: çerezleri ana profildedir.</summary>
    internal bool IsMainProfile { get; init; }
    /// <summary>Tarayıcıyı bir sayfanın window.open çağrısı oluşturdu. Motor onu "açılır pencere" sayar ama Vetra'da sıradan bir sekmedir.</summary>
    internal bool IsAdoptedPopup { get; init; }
    /// <summary>Sekmenin kendi sayfası mı, yoksa sekmenin açtığı ayrı bir pencere mi (ör. "Google ile giriş")? İkincisinin olayları sekmeyi değiştirmez.</summary>
    internal bool IsOtherWindow(IBrowser? browser) => browser?.IsPopup == true && !IsAdoptedPopup;

    /// <summary>
    /// Sayfa yeni pencere istedi: barındıracak görünümü döndürür. (true, null): engellendi. (false, null): eski yol, adres yeni sekmede açılır.
    /// Motorun iş parçacığı yanıtı bekler.
    /// </summary>
    public Func<VetraNewWindowRequestedEventArgs, (bool Handled, ChromiumWebBrowser? Host)>? HostPopup { get; set; }
    /// <summary>Sayfa kendini kapattı (window.close).</summary>
    public event EventHandler? ClosedByPage;
    internal void RaiseClosedByPage() => InvokeOnUi(() => ClosedByPage?.Invoke(this, EventArgs.Empty));
    internal bool IsDisposed => _disposed;

    private readonly ManualResetEventSlim _closed = new();
    internal void MarkClosed() => _closed.Set();
    internal bool WaitUntilClosed(int milliseconds) => _closed.Wait(milliseconds);
    internal string? CurrentVirtualHtml => _virtualHtml;

    internal VetraWebCore(VetraWebView owner, ChromiumWebBrowser browser, string? containerCache)
    {
        _owner = owner;
        _browser = browser;
        ContainerCachePath = containerCache;
        Settings = new VetraSettings
        {
            OnScriptEnabledChanged = enabled =>
                _ = CallDevToolsProtocolMethodAsync("Emulation.setScriptExecutionDisabled", enabled ? "{\"value\":false}" : "{\"value\":true}"),
        };
        Find = new VetraFind(() => _browser.IsBrowserInitialized ? _browser.GetBrowser()?.GetHost() : null);
        CookieManager = new VetraCookieManager(() => _browser.RequestContext ?? CefSharp.Cef.GetGlobalRequestContext());
        Profile = new VetraProfile(this);
    }

    public string Source => _source;
    public string DocumentTitle => _title;
    public string FaviconUri => _faviconUri;
    public bool CanGoBack => _canGoBack;
    public bool CanGoForward => _canGoForward;
    public bool IsDocumentPlayingAudio => _isAudioPlaying;
    public bool ContainsFullScreenElement => _containsFullscreen;
    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (_isMuted == value) return;
            _isMuted = value;
            try { if (_browser.IsBrowserInitialized) _browser.GetBrowser()?.GetHost()?.SetAudioMuted(value); } catch { }
            IsMutedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public VetraMemoryUsageTargetLevel MemoryUsageTargetLevel { get; set; } = VetraMemoryUsageTargetLevel.Normal;
    public VetraSettings Settings { get; }
    public VetraProfile Profile { get; }
    public VetraCookieManager CookieManager { get; }
    public VetraFind Find { get; }

    public event EventHandler<VetraNavigationStartingEventArgs>? NavigationStarting;
    public event EventHandler<VetraNavigationCompletedEventArgs>? NavigationCompleted;
    public event EventHandler<VetraContentLoadingEventArgs>? ContentLoading;
    public event EventHandler<VetraWebResourceRequestedEventArgs>? WebResourceRequested;
    public event EventHandler<VetraWebMessageReceivedEventArgs>? WebMessageReceived;
    public event EventHandler? DocumentTitleChanged;
    public event EventHandler? SourceChanged;
    public event EventHandler? HistoryChanged;
    public event EventHandler? FaviconChanged;
    public event EventHandler? ContainsFullScreenElementChanged;
    public event EventHandler<VetraDownloadStartingEventArgs>? DownloadStarting;
    public event EventHandler<VetraContextMenuRequestedEventArgs>? ContextMenuRequested;
    public event EventHandler<VetraNewWindowRequestedEventArgs>? NewWindowRequested;
    public event EventHandler<VetraPermissionRequestedEventArgs>? PermissionRequested;
    /// <summary>Klavye bu sayfaya geçti (tıklandı ya da odak verildi).</summary>
    public event EventHandler? GotFocus;
    public event EventHandler<VetraLaunchingExternalUriSchemeEventArgs>? LaunchingExternalUriScheme;
    public event EventHandler<VetraProcessFailedEventArgs>? ProcessFailed;
    public event EventHandler? IsDocumentPlayingAudioChanged;
    public event EventHandler? IsMutedChanged;

    internal async Task OnBrowserReadyAsync()
    {
        try
        {
            // Chromium'un kendi parola yöneticisi ve otomatik doldurması kapalı: parolalar yalnızca Vetra kasasındadır.
            try
            {
                await CefSharp.Cef.UIThreadTaskFactory.StartNew(() =>
                {
                    var rc = _browser.GetBrowserHost()?.RequestContext;
                    if (rc is null) return;
                    foreach (var name in new[] { "credentials_enable_service", "profile.password_manager_enabled", "autofill.profile_enabled", "autofill.credit_card_enabled", "spellcheck.use_spelling_service" })
                        rc.SetPreference(name, false, out _);
                    // Yazım denetimi (Windows sözlükleri): arayüz dili + İngilizce. Hata verirse sessizce kapalı kalır.
                    rc.SetPreference("browser.enable_spellchecking", true, out _);
                    var dicts = Loc.IsEnglish ? new List<object> { "en-US" } : new List<object> { "tr", "en-US" };
                    rc.SetPreference("spellcheck.dictionaries", dicts, out _);
                });
            }
            catch { }
            if (_disposed) return;
            var devTools = _devTools = _browser.GetDevToolsClient();
            await devTools.Page.EnableAsync();
            await devTools.Page.AddScriptToEvaluateOnNewDocumentAsync(WebMessageShimScript);
            if (!_disposed && _browser.GetBrowserHost() is { } host) await CefSharp.Cef.UIThreadTaskFactory.StartNew(() => _frameScripts.Attach(host));
        }
        catch { }
    }

    public void Navigate(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        _lastUserNavTicks = Environment.TickCount64;
        _source = url;
        _browser.LoadUrl(url);
    }

    public void NavigateToString(string html)
    {
        _virtualHtml = html;
        _source = "about:blank";
        var id = Interlocked.Increment(ref _virtualSeq);
        _browser.LoadUrl($"{VirtualOrigin}doc-{id}");
    }

    /// <summary>Adresteki dosyayı (sayfa açmadan) indirmeye başlar; <see cref="DownloadStarting"/> olayı gelir.</summary>
    public void StartDownload(string url)
    {
        try { if (_browser.IsBrowserInitialized) _browser.GetBrowser()?.GetHost()?.StartDownload(url); } catch { }
    }

    public void Reload(bool ignoreCache = false)
    {
        if (_browser.IsBrowserInitialized) _browser.Reload(ignoreCache);
    }

    public void Stop()
    {
        if (_browser.IsBrowserInitialized) _browser.Stop();
    }

    public void GoBack()
    {
        if (_browser.IsBrowserInitialized && _canGoBack) _browser.Back();
    }

    public void GoForward()
    {
        if (_browser.IsBrowserInitialized && _canGoForward) _browser.Forward();
    }

    public async Task<string> ExecuteScriptAsync(string script)
    {
        if (!_browser.IsBrowserInitialized) return "null";
        var resp = await _browser.EvaluateScriptAsync(script);
        if (!resp.Success) return "null";
        return JsonSerializer.Serialize(resp.Result);
    }

    /// <summary>
    /// Betiği ana çerçevede çalıştırır, sonucunu beklemez. <see cref="ExecuteScriptAsync"/>, sayfa daha yeni oluşurken (motor betik ortamının
    /// hazır olduğunu bildirmeden önce) hata verir; hızlı açılan sayfalarda iş sessizce atlanırdı. Bu yol o anda da çalışır.
    /// </summary>
    public void RunScript(string script)
    {
        try { if (_browser.GetMainFrame() is { IsValid: true } frame) frame.ExecuteJavaScriptAsync(script); }
        catch { /* sekme bu arada kapandı */ }
    }

    /// <summary>Kapanacak sayfa artık "ayrılmak istiyor musunuz" diye sormasın. Kapatmadan önce beklenir; donmuş sayfa en çok yarım saniye.</summary>
    public async Task LeaveQuietlyAsync()
    {
        try { await Task.WhenAny(ExecuteScriptAsync("window.__vetraLeave && window.__vetraLeave()"), Task.Delay(500)); } catch { }
    }

    public void PostWebMessageAsJson(string json)
    {
        if (!_browser.IsBrowserInitialized) return;
        _browser.ExecuteScriptAsync($"window.__vetraDispatchMessage && window.__vetraDispatchMessage({json});");
    }

    /// <param name="foreignFrames">Sayfaya gömülü başka sitelerde de çalışsın mı? Sekmenin gizli anahtarını taşıyan betiklere verilmez.</param>
    /// <summary>Sayfanın arka plan işçileri (Worker) başlamadan önce çalışacak betiği verir: (sayfanın adresi, işçinin adresi) → betik ya da null.</summary>
    public Func<string?, string, string?>? WorkerScript { set => _frameScripts.WorkerScript = value; }

    public async Task<string> AddScriptToExecuteOnDocumentCreatedAsync(string script, bool foreignFrames = false)
    {
        if (_devTools is null) return Guid.NewGuid().ToString("N");
        try
        {
            var res = await _devTools.Page.AddScriptToEvaluateOnNewDocumentAsync(script);
            _docScripts[res.Identifier] = script;
            if (foreignFrames) _frameScripts.Add(res.Identifier, script);
            return res.Identifier;
        }
        catch
        {
            return Guid.NewGuid().ToString("N");
        }
    }

    public void RemoveScriptToExecuteOnDocumentCreated(string id)
    {
        _frameScripts.Remove(id);
        if (_devTools is null || !_docScripts.Remove(id)) return;
        _ = _devTools.Page.RemoveScriptToEvaluateOnNewDocumentAsync(id);
    }

    public async Task<string> CallDevToolsProtocolMethodAsync(string methodName, string parametersAsJson)
    {
        if (_devTools is null) return "{}";
        Dictionary<string, object>? dict = null;
        if (!string.IsNullOrWhiteSpace(parametersAsJson) && parametersAsJson != "{}")
        {
            try
            {
                using var doc = JsonDocument.Parse(parametersAsJson);
                dict = ToObjectDict(doc.RootElement);
            }
            catch { }
        }
        var res = await _devTools.ExecuteDevToolsMethodAsync(methodName, dict);
        return string.IsNullOrWhiteSpace(res.ResponseAsJsonString) ? "{}" : res.ResponseAsJsonString;
    }

    private static Dictionary<string, object> ToObjectDict(JsonElement el)
    {
        var dict = new Dictionary<string, object>();
        if (el.ValueKind != JsonValueKind.Object) return dict;
        foreach (var prop in el.EnumerateObject())
        {
            dict[prop.Name] = prop.Value.ValueKind switch
            {
                JsonValueKind.String => prop.Value.GetString() ?? "",
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number when prop.Value.TryGetInt64(out var l) => l,
                JsonValueKind.Number => prop.Value.GetDouble(),
                JsonValueKind.Object => ToObjectDict(prop.Value),
                _ => prop.Value.GetRawText(),
            };
        }
        return dict;
    }

    /// <summary>
    /// Sayfa ilk kareyi gerçekten çizene kadar bekler (en çok <paramref name="timeoutMs"/> ms). "Yükleme bitti" sinyali ile ekrana ilk karenin
    /// gelmesi arasında kısa bir boşluk vardır; pencere bu boşlukta gösterilirse sayfa alanı boş görünür.
    /// Sayfa gerçekten bir kare çizdiyse true; süre dolduysa ya da gezinme beklemeyi kestiyse false.
    /// </summary>
    public async Task<bool> WaitForFirstFrameAsync(int timeoutMs)
    {
        try
        {
            if (_devTools is null) return false;
            var task = _devTools.Runtime.EvaluateAsync("new Promise(r => requestAnimationFrame(() => requestAnimationFrame(() => r(1))))", awaitPromise: true);
            if (await Task.WhenAny(task, Task.Delay(Math.Max(1, timeoutMs))) != task) return false;
            return (await task)?.ExceptionDetails is null;
        }
        catch { return false; }
    }

    public async Task CapturePreviewAsync(VetraCaptureImageFormat _, Stream target)
    {
        if (_devTools is null) return;
        var res = await _devTools.Page.CaptureScreenshotAsync(CefSharp.DevTools.Page.CaptureScreenshotFormat.Png);
        if (res?.Data is { Length: > 0 } bytes)
            await target.WriteAsync(bytes);
    }

    public async Task<Stream?> GetFaviconAsync(VetraFaviconImageFormat _)
    {
        var uri = _faviconUri;
        if (string.IsNullOrWhiteSpace(uri) || !Uri.TryCreate(uri, UriKind.Absolute, out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps || uri.StartsWith(VirtualOrigin, StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            // Sekme simgesi, kullanıcının açtığı sayfanın kendi bildirdiği simgedir (eskiden motor bunu kendisi indirirdi); Sessizlik Modu bunu engellemesin.
            using var http = AppNet.CreateClient("Site simgesi (favicon)", userInitiated: true, TimeSpan.FromSeconds(5));
            var bytes = await http.GetByteArrayAsync(u);
            return new MemoryStream(bytes);
        }
        catch { return null; }
    }

    public async Task<bool> PrintToPdfAsync(string path)
    {
        if (!_browser.IsBrowserInitialized) return false;
        return await _browser.PrintToPdfAsync(path);
    }

    public void ShowPrintUI(VetraPrintDialogKind _ = VetraPrintDialogKind.Browser)
    {
        if (_browser.IsBrowserInitialized) _browser.Print();
    }

    public async Task<string?> ShowSaveAsUIAsync()
    {
        if (!_browser.IsBrowserInitialized) return null;
        var cleanTitle = string.Concat((_title ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
        var baseName = cleanTitle.Length > 0 ? cleanTitle[..Math.Min(cleanTitle.Length, 80)] : "sayfa";
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Sayfayı kaydet"),
            Filter = Loc.T("Tek dosya web sayfası (MHTML) (*.mhtml)|*.mhtml|Yalnızca HTML (*.html)|*.html"),
            FilterIndex = 1,
            DefaultExt = ".mhtml",
            FileName = baseName,
        };
        if (dlg.ShowDialog(OwnerWindow) != true) return null;

        if (dlg.FileName.EndsWith(".mhtml", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var snapJson = await CallDevToolsProtocolMethodAsync("Page.captureSnapshot", "{\"format\":\"mhtml\"}");
                using var doc = JsonDocument.Parse(snapJson);
                if (doc.RootElement.TryGetProperty("data", out var dataProp) && dataProp.GetString() is { Length: > 0 } mhtml)
                {
                    await File.WriteAllTextAsync(dlg.FileName, mhtml, System.Text.Encoding.UTF8);
                    return dlg.FileName;
                }
            }
            catch { }
        }

        var res = await _browser.EvaluateScriptAsync("document.documentElement.outerHTML");
        if (!res.Success || res.Result is not string html) return null;
        await File.WriteAllTextAsync(dlg.FileName, html, System.Text.Encoding.UTF8);
        return dlg.FileName;
    }

    public void OpenDevToolsWindow()
    {
        if (_browser.IsBrowserInitialized) _browser.ShowDevTools();
    }

    public Task<bool> TrySuspendAsync() => Task.FromResult(false);

    // ---- Olay tetikleyicileri (CEF geri çağrılarından gelir, UI iş parçacığına yönlendirilir)

    internal void InvokeOnUi(Action action) => _owner.Dispatcher.BeginInvoke(action);

    /// <summary>Sayfa odaktayken basılan tuş birleşimi için Vetra penceresinin kararı: true = tarayıcı kısayoludur, sayfaya iletilmez.</summary>
    public Func<System.Windows.Input.Key, bool, bool, bool, bool>? PreviewShortcut { get; set; }
    /// <summary>Fare bir bağlantının üstüne gelince / sayfa durum yazısı değişince (boş = yazı kalktı).</summary>
    public event EventHandler<string>? StatusMessageChanged;
    internal void RaiseStatusMessage(string text) => InvokeOnUi(() => StatusMessageChanged?.Invoke(this, text));
    private long _lastUserNavTicks;
    internal bool UserNavigatedRecently => Environment.TickCount64 - _lastUserNavTicks < 3000;
    /// <summary>Kullanıcının en son açmaya çalıştığı sitenin alan adı (sertifika uyarısı yalnızca bunun için sorulur).</summary>
    internal string? LastNavigationHost { get; set; }
    internal System.Windows.Window? OwnerWindow => System.Windows.Window.GetWindow(_owner);

    internal void InvokeOnUiSync(Action action)
    {
        if (_owner.Dispatcher.CheckAccess()) action();
        else _owner.Dispatcher.Invoke(action);
    }

    internal void RaiseWebResourceRequested(VetraWebResourceRequestedEventArgs args)
        => WebResourceRequested?.Invoke(this, args);

    internal void RaiseNavigationStarting(VetraNavigationStartingEventArgs args)
    {
        UpdateAudioFromEngine(false);
        NavigationStarting?.Invoke(this, args);
    }

    internal void UpdateAudioFromEngine(bool playing)
    {
        if (_isAudioPlaying == playing) return;
        _isAudioPlaying = playing;
        InvokeOnUi(() => IsDocumentPlayingAudioChanged?.Invoke(this, EventArgs.Empty));
    }

    private VetraNavigationCompletedEventArgs? _missedCompletion;

    internal void RaiseNavigationCompleted(VetraNavigationCompletedEventArgs args)
        => InvokeOnUi(() => { if (NavigationCompleted is { } listeners) listeners(this, args); else _missedCompletion = args; });

    /// <summary>
    /// Sayfanın açtığı pencere, sekme hazırlanmadan yüklenmeye başlar: kaçan olaylar yeniden bildirilir, "her yeni belgede" eklenen betikler
    /// o an duran belgede bir kez çalıştırılır.
    /// </summary>
    public async Task CatchUpAsync()
    {
        // Sayfa o an yüklenmeye başlıyor olabilir: ExecuteScriptAsync bu sırada hata verir, DevTools vermez. Yanıt gelmezse yeni belge betikleri zaten alır.
        var missing = false;
        try { missing = _devTools is not null && (await _devTools.Runtime.EvaluateAsync("typeof window.__vetraDispatchMessage"))?.Result?.Value?.ToString() != "function"; } catch { }
        if (missing)
        {
            RunScript(WebMessageShimScript);
            foreach (var script in _docScripts.Values.ToList()) RunScript(script);
        }
        SourceChanged?.Invoke(this, EventArgs.Empty);
        if (_title.Length > 0) DocumentTitleChanged?.Invoke(this, EventArgs.Empty);
        if (_faviconUri.Length > 0) FaviconChanged?.Invoke(this, EventArgs.Empty);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
        if (_missedCompletion is { } missed) { _missedCompletion = null; NavigationCompleted?.Invoke(this, missed); }
    }

    internal void RaiseContentLoading(VetraContentLoadingEventArgs args)
        => InvokeOnUi(() => ContentLoading?.Invoke(this, args));

    internal void RaiseWebMessageReceived(string msg)
        => InvokeOnUi(() => WebMessageReceived?.Invoke(this, new VetraWebMessageReceivedEventArgs(msg)));

    internal void RaiseDownloadStarting(VetraDownloadStartingEventArgs args)
        => DownloadStarting?.Invoke(this, args);

    internal void RaiseContextMenuRequested(VetraContextMenuRequestedEventArgs args)
        => ContextMenuRequested?.Invoke(this, args);

    internal void RaiseNewWindowRequested(VetraNewWindowRequestedEventArgs args)
        => InvokeOnUi(() => NewWindowRequested?.Invoke(this, args));

    internal void RaiseGotFocus() => InvokeOnUi(() => GotFocus?.Invoke(this, EventArgs.Empty));

    internal void RaisePermissionRequested(VetraPermissionRequestedEventArgs args)
        => PermissionRequested?.Invoke(this, args);

    internal void RaiseLaunchingExternal(VetraLaunchingExternalUriSchemeEventArgs args)
        => InvokeOnUi(() => LaunchingExternalUriScheme?.Invoke(this, args));

    internal void RaiseProcessFailed(VetraProcessFailedEventArgs args)
        => InvokeOnUi(() => ProcessFailed?.Invoke(this, args));

    internal void UpdateSourceFromEngine(string url)
    {
        if (url.StartsWith(VirtualOrigin, StringComparison.OrdinalIgnoreCase)) url = "about:blank";
        _source = url;
        InvokeOnUi(() => SourceChanged?.Invoke(this, EventArgs.Empty));
    }

    internal void UpdateTitleFromEngine(string title)
    {
        _title = title;
        InvokeOnUi(() => DocumentTitleChanged?.Invoke(this, EventArgs.Empty));
    }

    internal void UpdateFaviconFromEngine(string url)
    {
        _faviconUri = url;
        InvokeOnUi(() => FaviconChanged?.Invoke(this, EventArgs.Empty));
    }

    internal void UpdateFullscreenFromEngine(bool fs)
    {
        _containsFullscreen = fs;
        InvokeOnUi(() => ContainsFullScreenElementChanged?.Invoke(this, EventArgs.Empty));
    }

    internal void UpdateHistoryStateFromEngine(bool back, bool forward)
    {
        _canGoBack = back;
        _canGoForward = forward;
        InvokeOnUi(() => HistoryChanged?.Invoke(this, EventArgs.Empty));
    }

    internal IRequestContext? GetRequestContext() => _browser.RequestContext ?? CefSharp.Cef.GetGlobalRequestContext();

    /// <summary>Motorun kendi izin kaydını Vetra'nın ayarına getirir (Default: kaydı siler, motor yeniden sorar).</summary>
    internal void SetEnginePermission(string origin, VetraPermissionKind kind, VetraPermissionState site, VetraPermissionState general)
    {
        // Motor sürümü değişince numaralar kayabilir ve yanlış numara motoru çökertir: yeni motorda yeniden doğrulanana dek yazılmaz.
        if (kind is VetraPermissionKind.LocalNetwork or VetraPermissionKind.LoopbackNetwork && !CefSharp.Cef.ChromiumVersion.StartsWith("158.", StringComparison.Ordinal)) return;
        var type = kind switch
        {
            VetraPermissionKind.Geolocation => CefSharp.Enums.ContentSettingTypes.Geolocation,
            VetraPermissionKind.Notifications => CefSharp.Enums.ContentSettingTypes.Notifications,
            VetraPermissionKind.Clipboard => CefSharp.Enums.ContentSettingTypes.ClipboardReadWrite,
            // CefSharp'ta adları yok; numaralar CEF 158'de denenerek doğrulandı.
            VetraPermissionKind.LocalNetwork => (CefSharp.Enums.ContentSettingTypes)127,
            VetraPermissionKind.LoopbackNetwork => (CefSharp.Enums.ContentSettingTypes)128,
            _ => CefSharp.Enums.ContentSettingTypes.AutomaticDownloads,
        };
        static CefSharp.Enums.ContentSettingValues Value(VetraPermissionState state) => state switch
        {
            VetraPermissionState.Allow => CefSharp.Enums.ContentSettingValues.Allow,
            VetraPermissionState.Deny => CefSharp.Enums.ContentSettingValues.Block,
            _ => CefSharp.Enums.ContentSettingValues.Default,
        };
        try
        {
            if (GetRequestContext() is not { } context) return;
            context.SetContentSetting(null, null, type, Value(general));
            context.SetContentSetting(origin, origin, type, Value(site));
        }
        catch { }
    }

    /// <summary>Üç kez yanıtsız kalan bir izni Chromium o site için bir hafta sormadan reddeder; Vetra'da görünmeyen bu kayıt silinir.</summary>
    internal void ForgetUnansweredPermissions(string origin)
    {
        try { GetRequestContext()?.SetWebsiteSetting(origin, origin, CefSharp.Enums.ContentSettingTypes.PermissionAutoblockerData, null); }
        catch { }
    }

    /// <summary>Önbelleği siler ve bitmesini (en çok birkaç saniye) bekler. Alıcı boş bırakılamaz: motor, iş bitince boş alıcıyı çağırıp çöküyordu.</summary>
    internal async Task ClearHttpCacheAsync()
    {
        try
        {
            if (GetRequestContext() is not { } context) return;
            var cleared = new TaskCompletionCallback();
            context.ClearHttpCache(cleared);
            await Task.WhenAny(cleared.Task, Task.Delay(3000));
        }
        catch { }
    }

    public void Dispose()
    {
        // DevTools kayıtları motorun kendi iş parçacığında, bir kez bırakılır. Beklenmez: motor o sırada arayüzü bekliyor olabilir.
        _disposed = true;
        var devTools = _devTools;
        _devTools = null;
        void Release()
        {
            _frameScripts.Dispose();
            try { devTools?.Dispose(); } catch { }
        }
        try { _ = CefSharp.Cef.UIThreadTaskFactory.StartNew(Release); }
        catch { Release(); } // motor kapanmış
    }
}
