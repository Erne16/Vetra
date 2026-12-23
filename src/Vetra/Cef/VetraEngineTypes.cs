using System.IO;
using System.Text.Json;
using CefSharp;
using CefSharp.Enums;

namespace Vetra.Cef;

public enum VetraWebResourceContext
{
    All,
    Document,
    Stylesheet,
    Image,
    Media,
    Font,
    Script,
    XmlHttpRequest,
    Fetch,
    Ping,
    Websocket,
    Other,
}

public enum VetraWebErrorStatus
{
    Unknown,
    OperationCanceled,
    ConnectionAborted,
    ConnectionReset,
    HostNameNotResolved,
    TimedOut,
}

public enum VetraPermissionKind
{
    Unknown,
    Camera,
    Microphone,
    Geolocation,
    Notifications,
    Other,
}

public enum VetraPermissionState { Default, Allow, Deny }
public enum VetraTrackingPreventionLevel { Basic, Balanced, Strict }
public enum VetraPrintDialogKind { Browser, System }
public enum VetraCaptureImageFormat { Png, Jpeg }
public enum VetraFaviconImageFormat { Png }
public enum VetraMemoryUsageTargetLevel { Normal, Low }
public enum VetraContextMenuItemKind { Command, Separator }
public enum VetraContextMenuTargetKind { Page, Link, Image, Selection }
public enum VetraDownloadState { InProgress, Interrupted, Completed }
public enum VetraDownloadInterruptReason { None, UserPaused, UserCanceled, Generic }
public enum VetraCookieSameSiteKind { None, Lax, Strict }

public enum VetraProcessFailedKind
{
    RenderProcessExited,
    RenderProcessUnresponsive,
    BrowserProcessExited,
}

[Flags]
public enum VetraBrowsingDataKinds
{
    None = 0,
    Cookies = 1,
    AllDomStorage = 2,
    DiskCache = 4,
    CacheStorage = 8,
    BrowsingHistory = 16,
}

public sealed class VetraEnvironment
{
    public string BrowserVersionString => CefRuntimeHost.EngineVersion;

    public VetraControllerOptions CreateControllerOptions() => new();
    public VetraFindOptions CreateFindOptions() => new();

    public VetraContextMenuItem CreateContextMenuItem(string label, object? icon, VetraContextMenuItemKind kind)
        => new(label, kind);
}

public sealed class VetraControllerOptions
{
    public string ProfileName { get; set; } = "";
    public bool IsInPrivateModeEnabled { get; set; }
    /// <summary>Aynı gizli pencerenin sekmeleri aynı bellek içi oturumu paylaşsın (giriş yapılmış hesap diğer sekmede de görünsün).</summary>
    public string SessionKey { get; set; } = "";
}

public sealed class VetraSettings
{
    private bool _scriptEnabled = true;
    internal Action<bool>? OnScriptEnabledChanged;

    public bool IsScriptEnabled
    {
        get => _scriptEnabled;
        set
        {
            if (_scriptEnabled == value) return;
            _scriptEnabled = value;
            OnScriptEnabledChanged?.Invoke(value);
        }
    }
    public bool IsPasswordAutosaveEnabled { get; set; }
    public bool IsGeneralAutofillEnabled { get; set; }
    public bool AreDefaultContextMenusEnabled { get; set; } = true;
    public bool AreDevToolsEnabled { get; set; } = true;
    public bool IsStatusBarEnabled { get; set; } = true;
    public string UserAgent { get; set; } = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{CefSharp.Cef.ChromiumVersion.Split('.')[0]}.0.0.0 Safari/537.36";
}

public sealed class VetraDeferral
{
    private readonly Action _onComplete;
    private int _done;

    public VetraDeferral(Action onComplete) => _onComplete = onComplete;
    public void Complete()
    {
        if (Interlocked.Exchange(ref _done, 1) == 0) _onComplete();
    }
}

public sealed class VetraWebResourceRequest
{
    public string Uri { get; init; } = "";
    public VetraRequestHeaders Headers { get; init; } = new();
}

public sealed class VetraRequestHeaders
{
    private readonly Dictionary<string, string> _values;
    private readonly Dictionary<string, string> _overrides = new(StringComparer.OrdinalIgnoreCase);

    public VetraRequestHeaders(Dictionary<string, string>? initial = null)
        => _values = initial ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public bool Contains(string name) => _values.ContainsKey(name) || _overrides.ContainsKey(name);
    public void SetHeader(string name, string value)
    {
        _values[name] = value;
        _overrides[name] = value;
    }

    internal IReadOnlyDictionary<string, string> Overrides => _overrides;
}

public sealed class VetraWebResourceResponse
{
    public int StatusCode { get; init; } = 403;
    public string ReasonPhrase { get; init; } = "Blocked";
}

public sealed class VetraWebResourceRequestedEventArgs : EventArgs
{
    public VetraWebResourceRequest Request { get; init; } = new();
    public VetraWebResourceContext ResourceContext { get; init; }
    public VetraWebResourceResponse? Response { get; set; }
}

public sealed class VetraNavigationStartingEventArgs : EventArgs
{
    public string Uri { get; init; } = "";
    public bool Cancel { get; set; }
    public bool IsUserInitiated { get; init; } = true;
    public bool IsRedirected { get; init; }
}

public sealed class VetraNavigationCompletedEventArgs : EventArgs
{
    public bool IsSuccess { get; init; }
    public VetraWebErrorStatus WebErrorStatus { get; init; }
}

public sealed class VetraContentLoadingEventArgs : EventArgs
{
    public bool IsErrorPage { get; init; }
}

public sealed class VetraWebMessageReceivedEventArgs : EventArgs
{
    private readonly string _msg;
    public VetraWebMessageReceivedEventArgs(string msg) => _msg = msg;
    public string TryGetWebMessageAsString() => _msg;
}

public sealed class VetraNewWindowRequestedEventArgs : EventArgs
{
    public string Uri { get; init; } = "";
    public bool Handled { get; set; }
    public bool IsUserInitiated { get; init; }
    /// <summary>Orta tık / Ctrl+tıkla arka planda açılması istendi.</summary>
    public bool IsBackground { get; init; }
}

public sealed class VetraPermissionRequestedEventArgs : EventArgs
{
    public string Uri { get; init; } = "";
    public VetraPermissionKind PermissionKind { get; init; }
    public VetraPermissionState State { get; set; } = VetraPermissionState.Default;
    /// <summary>Yalnızca durumu öğren: kullanıcıya soru gösterme (kamera+mikrofon birlikte istendiğinde ikinci tür için).</summary>
    public bool ProbeOnly { get; init; }

    private VetraDeferral? _deferral;
    private Action<VetraPermissionState>? _onComplete;
    internal bool Deferred => _deferral is not null;
    internal void SetCompletion(Action<VetraPermissionState> onComplete) => _onComplete = onComplete;
    /// <summary>Karar sonradan (kullanıcı soruya yanıt verince) verilecekse alınır; Complete() çağrılınca State uygulanır.</summary>
    public VetraDeferral GetDeferral() => _deferral ??= new VetraDeferral(() => _onComplete?.Invoke(State));
}

public sealed class VetraLaunchingExternalUriSchemeEventArgs : EventArgs
{
    private VetraDeferral? _deferral;
    private readonly Action<bool> _onComplete;

    public VetraLaunchingExternalUriSchemeEventArgs(string uri, string initiatingOrigin, Action<bool> onComplete)
    {
        Uri = uri;
        InitiatingOrigin = initiatingOrigin;
        _onComplete = onComplete;
    }

    public string Uri { get; }
    public string InitiatingOrigin { get; }
    public bool Cancel { get; set; }

    public VetraDeferral GetDeferral()
        => _deferral ??= new VetraDeferral(() => _onComplete(!Cancel));
}

public sealed class VetraProcessFailedEventArgs : EventArgs
{
    public VetraProcessFailedKind ProcessFailedKind { get; init; }
}

public sealed class VetraContextMenuItem
{
    public VetraContextMenuItem(string label, VetraContextMenuItemKind kind)
    {
        Label = label;
        Kind = kind;
    }

    public string Label { get; }
    public VetraContextMenuItemKind Kind { get; }
    public event EventHandler? CustomItemSelected;

    internal void RaiseSelected() => CustomItemSelected?.Invoke(this, EventArgs.Empty);
}

public sealed class VetraContextMenuTarget
{
    public VetraContextMenuTargetKind Kind { get; init; } = VetraContextMenuTargetKind.Page;
    public bool HasLinkUri { get; init; }
    public string LinkUri { get; init; } = "";
    public bool HasSelection { get; init; }
    public string SelectionText { get; init; } = "";
    public string PageUri { get; init; } = "";
    public string SourceUri { get; init; } = "";
}

public sealed class VetraContextMenuRequestedEventArgs : EventArgs
{
    public List<VetraContextMenuItem> MenuItems { get; } = new();
    public VetraContextMenuTarget ContextMenuTarget { get; init; } = new();
}

public sealed class VetraDownloadOperation
{
    private IDownloadItemCallback? _callback;

    public string Uri { get; init; } = "";
    public string MimeType { get; init; } = "";
    public string ResultFilePath { get; internal set; } = "";
    public long BytesReceived { get; private set; }
    public long? TotalBytesToReceive { get; private set; }
    public VetraDownloadState State { get; private set; } = VetraDownloadState.InProgress;
    public VetraDownloadInterruptReason InterruptReason { get; private set; } = VetraDownloadInterruptReason.None;
    public bool CanResume { get; private set; }

    public event EventHandler? BytesReceivedChanged;
    public event EventHandler? StateChanged;

    internal void Update(CefSharp.DownloadItem item, IDownloadItemCallback? callback)
    {
        _callback = callback;
        if (!string.IsNullOrEmpty(item.FullPath)) ResultFilePath = item.FullPath;
        BytesReceived = item.ReceivedBytes;
        if (item.TotalBytes > 0) TotalBytesToReceive = item.TotalBytes;

        var prevState = State;
        if (item.IsComplete)
        {
            State = VetraDownloadState.Completed;
            InterruptReason = VetraDownloadInterruptReason.None;
            CanResume = false;
        }
        else if (item.IsCancelled)
        {
            State = VetraDownloadState.Interrupted;
            InterruptReason = VetraDownloadInterruptReason.UserCanceled;
            CanResume = false;
        }
        else if (item.IsPaused)
        {
            State = VetraDownloadState.Interrupted;
            InterruptReason = VetraDownloadInterruptReason.UserPaused;
            CanResume = true;
        }
        else if (item.IsInterrupted)
        {
            State = VetraDownloadState.Interrupted;
            InterruptReason = item.InterruptReason == DownloadInterruptReason.UserCanceled
                ? VetraDownloadInterruptReason.UserCanceled
                : VetraDownloadInterruptReason.Generic;
            CanResume = false;
        }
        else
        {
            State = VetraDownloadState.InProgress;
            InterruptReason = VetraDownloadInterruptReason.None;
            CanResume = false;
        }

        BytesReceivedChanged?.Invoke(this, EventArgs.Empty);
        if (State != prevState) StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Pause() { try { _callback?.Pause(); } catch { } }
    public void Resume() { try { _callback?.Resume(); } catch { } }
    public void Cancel() { try { _callback?.Cancel(); } catch { } }
}

public sealed class VetraDownloadStartingEventArgs : EventArgs
{
    private VetraDeferral? _deferral;
    private readonly Action _onComplete;

    public VetraDownloadStartingEventArgs(VetraDownloadOperation op, Action onComplete)
    {
        DownloadOperation = op;
        ResultFilePath = op.ResultFilePath;
        _onComplete = onComplete;
    }

    public VetraDownloadOperation DownloadOperation { get; }
    public string ResultFilePath { get; set; }
    public bool Cancel { get; set; }
    public bool Handled { get; set; }

    internal bool HasDeferral => _deferral is not null;
    public VetraDeferral GetDeferral() => _deferral ??= new VetraDeferral(_onComplete);
}

public sealed class VetraFindOptions
{
    public string FindTerm { get; set; } = "";
    public bool SuppressDefaultFindDialog { get; set; } = true;
    public bool ShouldHighlightAllMatches { get; set; } = true;
    public bool IsCaseSensitive { get; set; }
}

public sealed class VetraFind
{
    private readonly Func<IBrowserHost?> _hostProvider;
    private string _term = "";
    private bool _caseSensitive;

    internal VetraFind(Func<IBrowserHost?> hostProvider) => _hostProvider = hostProvider;

    public int MatchCount { get; private set; }
    public int ActiveMatchIndex { get; private set; }

    public event EventHandler? MatchCountChanged;
    public event EventHandler? ActiveMatchIndexChanged;

    public Task StartAsync(VetraFindOptions options)
    {
        _term = options.FindTerm ?? "";
        _caseSensitive = options.IsCaseSensitive;
        if (string.IsNullOrEmpty(_term))
        {
            Stop();
            return Task.CompletedTask;
        }
        _hostProvider()?.Find(_term, forward: true, matchCase: _caseSensitive, findNext: false);
        return Task.CompletedTask;
    }

    public void FindNext()
    {
        if (!string.IsNullOrEmpty(_term))
            _hostProvider()?.Find(_term, forward: true, matchCase: _caseSensitive, findNext: true);
    }

    public void FindPrevious()
    {
        if (!string.IsNullOrEmpty(_term))
            _hostProvider()?.Find(_term, forward: false, matchCase: _caseSensitive, findNext: true);
    }

    public void Stop()
    {
        _term = "";
        MatchCount = 0;
        ActiveMatchIndex = 0;
        _hostProvider()?.StopFinding(clearSelection: true);
        MatchCountChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void UpdateResult(int count, int activeOrdinal, bool finalUpdate)
    {
        MatchCount = Math.Max(0, count);
        ActiveMatchIndex = Math.Max(0, activeOrdinal - 1);
        MatchCountChanged?.Invoke(this, EventArgs.Empty);
        ActiveMatchIndexChanged?.Invoke(this, EventArgs.Empty);
    }
}

public sealed class VetraCookie
{
    public string Name { get; init; } = "";
    public string Value { get; set; } = "";
    public string Domain { get; init; } = "";
    public string Path { get; init; } = "/";
    public DateTime Expires { get; set; } = DateTime.MinValue;
    public bool IsSession => Expires == DateTime.MinValue || Expires.Year <= 1970;
    public bool IsHttpOnly { get; set; }
    public bool IsSecure { get; set; }
    public VetraCookieSameSiteKind SameSite { get; set; } = VetraCookieSameSiteKind.Lax;
}

public sealed class VetraCookieManager
{
    private readonly Func<IRequestContext?> _ctxProvider;

    internal VetraCookieManager(Func<IRequestContext?> ctxProvider) => _ctxProvider = ctxProvider;

    private ICookieManager? Manager() => _ctxProvider()?.GetCookieManager(null);

    public async Task<List<VetraCookie>> GetCookiesAsync(string? uri)
    {
        var mgr = Manager();
        if (mgr is null) return new List<VetraCookie>();
        var visitor = new TaskCookieVisitor();
        var ok = string.IsNullOrWhiteSpace(uri)
            ? mgr.VisitAllCookies(visitor)
            : mgr.VisitUrlCookies(uri, includeHttpOnly: true, visitor);
        if (!ok) return new List<VetraCookie>();
        var list = await visitor.Task.ConfigureAwait(false);
        return list.Select(c => new VetraCookie
        {
            Name = c.Name,
            Value = c.Value,
            Domain = c.Domain,
            Path = string.IsNullOrEmpty(c.Path) ? "/" : c.Path,
            Expires = c.Expires ?? DateTime.MinValue,
            IsHttpOnly = c.HttpOnly,
            IsSecure = c.Secure,
            SameSite = c.SameSite switch
            {
                CookieSameSite.NoRestriction => VetraCookieSameSiteKind.None,
                CookieSameSite.StrictMode => VetraCookieSameSiteKind.Strict,
                _ => VetraCookieSameSiteKind.Lax,
            },
        }).ToList();
    }

    public VetraCookie CreateCookie(string name, string value, string domain, string path)
        => new() { Name = name, Value = value, Domain = domain, Path = string.IsNullOrEmpty(path) ? "/" : path };

    public void AddOrUpdateCookie(VetraCookie cookie)
    {
        var mgr = Manager();
        if (mgr is null) return;
        var host = cookie.Domain.TrimStart('.');
        if (string.IsNullOrWhiteSpace(host)) return;
        var url = (cookie.IsSecure ? "https://" : "http://") + host + (cookie.Path.StartsWith('/') ? cookie.Path : "/" + cookie.Path);
        var cefCookie = new Cookie
        {
            Name = cookie.Name,
            Value = cookie.Value,
            // Başında nokta yoksa çerez yalnızca o siteye aittir (host-only): Domain verilirse Chromium onu alan çerezine çevirir ve
            // sitenin kendi koyduğu çerezle çift kayıt oluşur (Google "CookieMismatch" hatası). Bu yüzden Domain boş bırakılır.
            Domain = cookie.Domain.StartsWith('.') ? cookie.Domain : null,
            Path = cookie.Path,
            HttpOnly = cookie.IsHttpOnly,
            Secure = cookie.IsSecure,
            Expires = cookie.IsSession ? null : cookie.Expires,
            SameSite = cookie.SameSite switch
            {
                VetraCookieSameSiteKind.None => CookieSameSite.NoRestriction,
                VetraCookieSameSiteKind.Strict => CookieSameSite.StrictMode,
                _ => CookieSameSite.LaxMode,
            },
        };
        mgr.SetCookie(url, cefCookie);
    }

    public void DeleteCookie(VetraCookie cookie)
    {
        var mgr = Manager();
        if (mgr is null) return;
        var host = cookie.Domain.TrimStart('.');
        if (string.IsNullOrWhiteSpace(host)) return;
        var url = (cookie.IsSecure ? "https://" : "http://") + host + (cookie.Path.StartsWith('/') ? cookie.Path : "/" + cookie.Path);
        mgr.DeleteCookies(url, cookie.Name);
    }

    public void ClearAllCookies()
    {
        try { Manager()?.DeleteCookies("", ""); } catch { }
    }
}

public sealed class VetraBrowserExtension
{
    public VetraBrowserExtension(string id, string name, string folder, bool enabled, Prefs prefs)
    {
        Id = id;
        Name = name;
        Folder = folder;
        IsEnabled = enabled;
        _prefs = prefs;
    }

    private readonly Prefs _prefs;
    public string Id { get; }
    public string Name { get; }
    public string Folder { get; }
    public bool IsEnabled { get; private set; }
    /// <summary>Yeni eklenen uzantı yeniden başlatmadan yüklendi mi?</summary>
    public bool IsLive { get; init; }

    /// <summary>Hemen uygulandıysa true; false ise yeniden başlatınca geçerli olur.</summary>
    public async Task<bool> EnableAsync(bool enabled)
    {
        IsEnabled = enabled;
        var entry = _prefs.Extensions.FirstOrDefault(e => e.WebViewId == Id || e.Folder.Equals(Folder, StringComparison.OrdinalIgnoreCase));
        if (entry is not null)
        {
            entry.Enabled = enabled;
            try { _prefs.Save(); } catch { }
        }
        if (await ExtensionControl.ListAsync() is not { } loaded) return false;
        var id = loaded.FirstOrDefault(l => l.Id == Id || l.Path.Equals(Folder, StringComparison.OrdinalIgnoreCase))?.Id;
        if (id is null)
        {
            if (!enabled) return true;
            if ((id = await ExtensionControl.LoadAsync(Folder)) is null) return false; // açılışta kapalıydı: motorda henüz yok
        }
        return await ExtensionControl.SetEnabledAsync(id, enabled);
    }

    /// <summary>Hemen kaldırıldıysa true; false ise yeniden başlatınca kaybolur.</summary>
    public async Task<bool> RemoveAsync()
    {
        _prefs.Extensions.RemoveAll(e => e.WebViewId == Id || e.Folder.Equals(Folder, StringComparison.OrdinalIgnoreCase));
        try { _prefs.Save(); } catch { }
        if (await ExtensionControl.ListAsync() is not { } loaded) return false;
        var id = loaded.FirstOrDefault(l => l.Id == Id || l.Path.Equals(Folder, StringComparison.OrdinalIgnoreCase))?.Id;
        // Açılışta yüklenmiş uzantıyı Chromium kaldırmaz; o zaman kapatılır, sonraki açılışta da artık yüklenmez.
        return id is null || await ExtensionControl.UninstallAsync(id) || await ExtensionControl.SetEnabledAsync(id, false);
    }
}

public sealed class VetraProfile
{
    private readonly VetraWebCore _core;
    private VetraTrackingPreventionLevel _trackingLevel = VetraTrackingPreventionLevel.Strict;

    internal VetraProfile(VetraWebCore core) => _core = core;

    public VetraTrackingPreventionLevel PreferredTrackingPreventionLevel
    {
        get => _trackingLevel;
        set
        {
            _trackingLevel = value;
            try
            {
                var mode = value == VetraTrackingPreventionLevel.Strict ? 1 : 0;
                _ = CefSharp.Cef.UIThreadTaskFactory.StartNew(() =>
                {
                    try { _core.GetRequestContext()?.SetPreference("profile.cookie_controls_mode", mode, out _); } catch { }
                });
            }
            catch { }
        }
    }

    internal static bool ShouldBlockThirdPartyCookie(VetraTrackingPreventionLevel level, string? pageHost, string? requestHost, Prefs? prefs)
        => ThirdParties.ShouldBlockThirdPartyCookie(
            level == VetraTrackingPreventionLevel.Strict,
            pageHost,
            requestHost,
            prefs?.IsDisabledFor(pageHost) ?? false);

    public Task<IReadOnlyList<VetraBrowserExtension>> GetBrowserExtensionsAsync()
    {
        var prefs = AppState.Settings;
        IReadOnlyList<VetraBrowserExtension> list = prefs.Extensions
            .Where(e => Directory.Exists(e.Folder))
            .Select(e =>
            {
                var computed = Extensions.ComputeExtensionId(e.Folder);
                var id = string.IsNullOrWhiteSpace(e.WebViewId) || e.WebViewId.Length != 32 || !e.WebViewId.All(c => c is >= 'a' and <= 'p')
                    ? computed
                    : e.WebViewId;
                return new VetraBrowserExtension(id, e.Name, e.Folder, e.Enabled, prefs);
            })
            .ToList();
        return Task.FromResult(list);
    }

    public async Task<VetraBrowserExtension> AddBrowserExtensionAsync(string folder)
    {
        var (name, _) = Extensions.ReadManifestInfo(folder);
        var loadedId = await ExtensionControl.LoadAsync(folder);
        // Daha önce kapatılıp yeniden eklenen uzantıyı Chromium kapalı hatırlayabilir.
        if (loadedId is not null && (await ExtensionControl.ListAsync())?.Any(l => l.Id == loadedId && !l.Enabled) == true &&
            !await ExtensionControl.SetEnabledAsync(loadedId, true)) loadedId = null;
        return new VetraBrowserExtension(loadedId ?? Extensions.ComputeExtensionId(folder), name, folder, true, AppState.Settings) { IsLive = loadedId is not null };
    }

    public async Task ClearBrowsingDataAsync(VetraBrowsingDataKinds kinds)
    {
        HashSet<string>? storageOrigins = null;
        if (kinds.HasFlag(VetraBrowsingDataKinds.AllDomStorage))
        {
            storageOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            static void AddOrigin(HashSet<string> set, string? url)
            {
                if (Uri.TryCreate(url, UriKind.Absolute, out var u) &&
                    (u.Scheme == "http" || u.Scheme == "https") &&
                    !string.IsNullOrEmpty(u.Authority))
                    set.Add($"{u.Scheme}://{u.Authority}");
            }

            AddOrigin(storageOrigins, _core.Source);
            try
            {
                var cookies = await _core.CookieManager.GetCookiesAsync(null);
                foreach (var c in cookies)
                {
                    var dom = (c.Domain ?? "").Trim().TrimStart('.');
                    if (dom.Length == 0 || dom.Contains(' ')) continue;
                    storageOrigins.Add($"https://{dom}");
                    storageOrigins.Add($"http://{dom}");
                }
            }
            catch { }

            try
            {
                var hist = AppState.History.Items;
                for (var i = hist.Count - 1; i >= 0 && storageOrigins.Count < 300; i--)
                    AddOrigin(storageOrigins, hist[i].Url);
            }
            catch { }
        }

        if (kinds.HasFlag(VetraBrowsingDataKinds.Cookies))
        {
            _core.CookieManager.ClearAllCookies();
            try { await _core.CallDevToolsProtocolMethodAsync("Network.clearBrowserCookies", "{}"); } catch { }
        }
        if (kinds.HasFlag(VetraBrowsingDataKinds.DiskCache) || kinds.HasFlag(VetraBrowsingDataKinds.CacheStorage))
        {
            _core.ClearHttpCache();
            try { await _core.CallDevToolsProtocolMethodAsync("Network.clearBrowserCache", "{}"); } catch { }
        }
        if (storageOrigins is not null)
        {
            try
            {
                await _core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                    JsonSerializer.Serialize(new { origin = "*", storageTypes = "all" }));
            }
            catch { }

            foreach (var origin in storageOrigins)
            {
                try
                {
                    await _core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                        JsonSerializer.Serialize(new { origin, storageTypes = "all" }));
                }
                catch { }
            }
        }
    }

    public void Delete()
    {
        _core.CookieManager.ClearAllCookies();
        if (!string.IsNullOrEmpty(_core.ContainerCachePath) && Directory.Exists(_core.ContainerCachePath))
        {
            var dir = _core.ContainerCachePath;
            _ = Task.Run(async () =>
            {
                for (var i = 0; i < 6; i++)
                {
                    try { if (Directory.Exists(dir)) Directory.Delete(dir, true); return; }
                    catch { await Task.Delay(500); }
                }
            });
        }
    }
}
