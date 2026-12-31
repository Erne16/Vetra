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
    /// <summary>Sayfa tek tıklamanın ardından birden fazla dosya indirmek istiyor.</summary>
    MultipleDownloads,
    /// <summary>Ekran paylaşımı: her seferinde sorulur, karar kaydedilmez.</summary>
    ScreenCapture,
    /// <summary>Ev ağındaki cihazlar (modem, yazıcı).</summary>
    LocalNetwork,
    /// <summary>Bu bilgisayarda çalışan programlar (localhost; e-imza uygulamaları gibi).</summary>
    LoopbackNetwork,
    /// <summary>Panodaki metni ya da resmi okumak.</summary>
    Clipboard,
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
public enum VetraCookieSameSiteKind { None, Lax, Strict, Unspecified }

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

    public string? Get(string name) => _values.GetValueOrDefault(name);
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

    /// <summary>Doluysa istek hata vermez: ağa hiç çıkmadan bu içerik verilir.</summary>
    public RequestStub? Stub { get; init; }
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
    /// <summary>Gönderilen form gibi veri taşıyan istek: iptal edilip yeniden açılırsa veri kaybolur.</summary>
    public bool HasBody { get; init; }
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
    /// <summary>Yönlendirmelerden önce istenen adres.</summary>
    public string OriginalUri { get; init; } = "";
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
    private readonly Action _onComplete;
    private int _pending = 1; // 1: olay işleyicileri sürüyor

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

    /// <summary>
    /// Risk uyarısı, "nereye kaydedilsin" ve hızlı indirme denemesi ayrı ayrı bekletme alır; indirme ancak hepsi bitince başlar.
    /// (Eskiden tek bekletme paylaşılıyordu: konum seçilir seçilmez motor da, hızlı indirme de aynı dosyaya yazıyordu.)
    /// </summary>
    public VetraDeferral GetDeferral()
    {
        Interlocked.Increment(ref _pending);
        return new VetraDeferral(Release);
    }

    /// <summary>Olay işleyicileri döndü ya da bir bekletme bitti.</summary>
    internal void Release()
    {
        if (Interlocked.Decrement(ref _pending) == 0) _onComplete();
    }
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
    /// <summary>-1 düşük, 0 orta, 1 yüksek.</summary>
    public int Priority { get; set; }
    /// <summary>Çerezin değerinin en son değiştiği an.</summary>
    public DateTime Created { get; init; } = DateTime.MinValue;
}

public sealed class VetraCookieManager
{
    private readonly Func<IRequestContext?> _ctxProvider;

    internal VetraCookieManager(Func<IRequestContext?> ctxProvider) => _ctxProvider = ctxProvider;

    /// <summary>Ana profilin çerezleri; açık bir sekme gerektirmez (kapanışta sekmeler kapanmış olabilir).</summary>
    public static VetraCookieManager MainProfile { get; } = new(() => CefSharp.Cef.IsInitialized == true ? CefSharp.Cef.GetGlobalRequestContext() : null);

    private ICookieManager? Manager() => _ctxProvider()?.GetCookieManager(null);

    public async Task<List<VetraCookie>> GetCookiesAsync(string? uri)
        => await ReadAsync(uri).ConfigureAwait(false) ?? new List<VetraCookie>();

    /// <summary>Tüm çerezler; motor yanıt vermezse null döner ("çerez yok" ile karıştırılmasın: boş liste kasanın üzerine yazılırdı).</summary>
    public async Task<List<VetraCookie>?> TryGetAllAsync(TimeSpan limit)
    {
        try
        {
            var read = ReadAsync(null);
            return await Task.WhenAny(read, Task.Delay(limit)).ConfigureAwait(false) == read ? await read.ConfigureAwait(false) : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// Aynı ad, alan ve yolda iki çerez varsa biri "bölümlenmiştir" (Partitioned: yalnızca belli bir sitenin içindeyken geçerli). CEF bunu
    /// bildirmez ve geri yazarken ikisi tek çereze iner; giriş çerezinin yerine öbürü geçmesin diye sitenin asıl çerezi bırakılır. Adrese
    /// göre okumada CEF bölümlenmişleri vermez, asıl çerez oradan anlaşılır; anlaşılamazsa en yenisi kalır.
    /// </summary>
    public async Task<List<VetraCookie>> DropPartitionedTwinsAsync(List<VetraCookie> cookies, TimeSpan limit)
    {
        var result = new List<VetraCookie>(cookies.Count);
        var end = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        foreach (var group in cookies.GroupBy(c => (c.Domain.ToLowerInvariant(), c.Path, c.Name)))
        {
            var twins = group.ToList();
            var keep = twins.MaxBy(c => c.Created)!;
            var left = end - Environment.TickCount64;
            if (twins.Count > 1 && left > 0)
            {
                try
                {
                    var read = ReadAsync((keep.IsSecure ? "https://" : "http://") + keep.Domain.TrimStart('.') + keep.Path);
                    if (await Task.WhenAny(read, Task.Delay((int)left)).ConfigureAwait(false) == read && await read.ConfigureAwait(false) is { } own)
                    {
                        var match = own.Where(c => c.Name == keep.Name && c.Path == keep.Path && c.Domain.Equals(keep.Domain, StringComparison.OrdinalIgnoreCase)).ToList();
                        if (match.Count == 1) keep = match[0];
                    }
                }
                catch { /* en yenisi kalır */ }
            }
            result.Add(keep);
        }
        return result;
    }

    private async Task<List<VetraCookie>?> ReadAsync(string? uri)
    {
        var mgr = Manager();
        if (mgr is null) return null;
        var visitor = new TaskCookieVisitor();
        var ok = string.IsNullOrWhiteSpace(uri)
            ? mgr.VisitAllCookies(visitor)
            : mgr.VisitUrlCookies(uri, includeHttpOnly: true, visitor);
        if (!ok) return null;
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
                CookieSameSite.LaxMode => VetraCookieSameSiteKind.Lax,
                _ => VetraCookieSameSiteKind.Unspecified,
            },
            Priority = (int)c.Priority,
            Created = c.Creation,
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
        // Chromium çerezin https'ten mi http'den mi geldiğini de saklar. "Secure" işareti olmayan çerezler de (ör. Google'ın SID'i) hemen
        // her zaman https'ten gelir; http yazılırsa https sayfalarına gönderilmemeleri söz konusu olur. Yalnızca yerel adreslerde http kullanılır.
        var url = (cookie.IsSecure || !IsLocalHost(host) ? "https://" : "http://") + host + (cookie.Path.StartsWith('/') ? cookie.Path : "/" + cookie.Path);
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
                VetraCookieSameSiteKind.Unspecified => CookieSameSite.Unspecified,
                _ => CookieSameSite.LaxMode,
            },
            Priority = (CefSharp.Enums.CookiePriority)Math.Clamp(cookie.Priority, -1, 1),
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

    /// <summary>
    /// Yalnızca bu çerezi siler: aynı kimlikle, süresi geçmiş olarak yazılır. (Adres + ad ile silme, üst alanın aynı adlı çerezlerini de siler.)
    /// </summary>
    public void Expire(VetraCookie cookie)
    {
        cookie.Expires = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        AddOrUpdateCookie(cookie);
    }

    public void ClearAllCookies()
    {
        try { Manager()?.DeleteCookies("", ""); } catch { }
    }

    /// <summary>Bekleyen değişikliklerin profil dosyasına yazılmasını bekler (en çok <paramref name="limit"/>).</summary>
    public async Task FlushAsync(TimeSpan limit)
    {
        try
        {
            if (Manager() is not { } mgr) return;
            var flushed = new TaskCompletionCallback();
            if (mgr.FlushStore(flushed)) await Task.WhenAny(flushed.Task, Task.Delay(limit)).ConfigureAwait(false);
        }
        catch { }
    }

    /// <summary>Tüm çerezleri siler ve silmenin diske yazılmasını bekler (en çok <paramref name="limit"/>).</summary>
    public async Task ClearAllAsync(TimeSpan limit)
    {
        try
        {
            if (Manager() is not { } mgr) return;
            await Task.WhenAny(mgr.DeleteCookiesAsync("", ""), Task.Delay(limit)).ConfigureAwait(false);
            await FlushAsync(limit).ConfigureAwait(false);
        }
        catch { }
    }

    /// <summary>
    /// Motorun oturumunu bu bilgisayarın güvenlik çipine bağladığı siteler (yalnızca google.com ve youtube.com olabilir). Bu oturumların anahtarını
    /// motor kendisi yeniler; çerezleri silinirse çerezsiz istek atar, reddedilir ve bağı kalıcı olarak bırakır.
    /// </summary>
    /// <returns>null: motor yanıt vermedi ("bağ yok" ile karıştırılmasın: çerezler silinir, bağ bozulurdu).</returns>
    public async Task<IReadOnlySet<string>?> BoundSitesAsync(TimeSpan limit)
    {
        var sites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var read = CefSharp.Cef.UIThreadTaskFactory.StartNew(() => _ctxProvider()?.GetPreference("bound_session_credentials_bound_session_params") as IDictionary<string, object>);
            if (await Task.WhenAny(read, Task.Delay(limit)).ConfigureAwait(false) != read) return null;
            if (await read.ConfigureAwait(false) is not { } bound) return sites;
            foreach (var (site, sessions) in bound)
                if (sessions is IDictionary<string, object> { Count: > 0 } && Uri.TryCreate(site, UriKind.Absolute, out var uri)) sites.Add(ThirdParties.Registrable(uri.Host));
            return sites;
        }
        catch { return null; }
    }

    /// <summary>Verilen siteler dışındaki bütün çerezleri siler ve silmenin diske yazılmasını bekler. Liste boşsa hepsini siler.</summary>
    public async Task ClearExceptAsync(IReadOnlySet<string> sites, TimeSpan limit)
    {
        if (sites.Count == 0 || await TryGetAllAsync(limit).ConfigureAwait(false) is not { } cookies) { await ClearAllAsync(limit).ConfigureAwait(false); return; }
        foreach (var c in cookies.Where(c => !Belongs(c))) try { DeleteCookie(c); } catch { }
        // Okuma, bekleyen silmelerden sonra yanıtlanır; adresle silinemeyen kalırsa süresi geçmiş olarak yazılır.
        foreach (var c in (await TryGetAllAsync(limit).ConfigureAwait(false) ?? new()).Where(c => !Belongs(c))) try { Expire(c); } catch { }
        await FlushAsync(limit).ConfigureAwait(false);

        bool Belongs(VetraCookie c) => sites.Contains(ThirdParties.Registrable(c.Domain.TrimStart('.')));
    }

    /// <summary>Bu bilgisayar, yerel ağ ya da IP adresi: https kullanmayabilir.</summary>
    private static bool IsLocalHost(string host)
        => !host.Contains('.') || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
           System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _);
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

    /// <summary>
    /// Kalkanın kapalı olduğu sitelerin sayfalarında üçüncü taraf çerezlerine izin verilir. Chromium'un kendi engeli bütün siteler için
    /// ortaktır; istisna, Chrome'un "üçüncü taraf çerezlerini kullanabilen siteler" listesiyle verilir.
    /// </summary>
    public void SetThirdPartyCookieExceptions(IEnumerable<string> sites)
    {
        var rules = new Dictionary<string, object>();
        foreach (var site in sites)
            rules[(System.Net.IPAddress.TryParse(site.Trim('[', ']'), out _) ? "*," : "*,[*.]") + site] = new Dictionary<string, object> { ["setting"] = 1 };
        try
        {
            _ = CefSharp.Cef.UIThreadTaskFactory.StartNew(() =>
            {
                try
                {
                    if (_core.GetRequestContext()?.SetPreference("profile.content_settings.exceptions.cookies", rules, out var error) == false)
                        DebugTrace.Write("üçüncü taraf çerez istisnası uygulanamadı: " + error);
                }
                catch { }
            });
        }
        catch { }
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
            await _core.ClearHttpCacheAsync();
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
