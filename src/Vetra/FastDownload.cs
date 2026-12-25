using System.Buffers;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Vetra;

public enum LiveState { InProgress, Paused, Completed, Failed, Canceled }

/// <summary>Sürmekte olan bir indirme: ya web motorunun kendi indirmesi ya da Vetra'nın çok bağlantılı indirmesi.</summary>
public interface ILiveDownload
{
    long BytesReceived { get; }
    /// <summary>Toplam bayt; bilinmiyorsa 0.</summary>
    long Total { get; }
    LiveState State { get; }
    bool CanResume { get; }
    string? Error { get; }
    void Pause();
    void Resume();
    void Cancel();
    /// <summary>İlerleme ya da durum değişti (herhangi bir iş parçacığından gelebilir).</summary>
    event Action? Changed;
}

/// <summary>
/// Çok bağlantılı (parçalı) indirme. Birçok site tek bağlantıyı yavaşlatır; dosya parçalara bölünüp aynı anda birkaç bağlantıyla
/// indirilince hız artar. Yalnızca sunucu "Range" (parçalı istek) destekliyorsa kullanılır, yoksa normal indirme sürer.
/// Yarım kalan indirme diskte (.vetrapart + .vetrapart.json) tutulur; Vetra kapansa bile kaldığı yerden devam eder.
/// </summary>
public sealed class SegmentedDownload : ILiveDownload
{
    /// <summary>Adrese gidecek istek başlıkları (Cookie, Referer, User-Agent). Her adres (yönlendirmeler dahil) için ayrı sorulur;
    /// çerez yalnızca kendi sitesine gönderilir.</summary>
    public delegate Task<IDictionary<string, string>> HeaderProvider(Uri uri);

    public const long MinSize = 32L << 20;      // bundan küçük dosyalar normal indirilir
    private const int MaxRedirects = 8;

    private readonly string _originalUrl;
    private readonly string _path;
    private readonly string _part;
    private readonly string _meta;
    private readonly HeaderProvider _provider;
    private readonly int _conns;
    private readonly long _limitBytesPerSec;
    private readonly object _rateGate = new();
    private long _rateWindowTicks;
    private long _rateWindowBytes;
    private readonly HttpClient _client;

    private Uri _url;
    private IDictionary<string, string> _headers = new Dictionary<string, string>();
    private long _total;
    private int _chunkSize;
    private string? _etag;
    private byte[] _done = Array.Empty<byte>();
    private long[] _got = Array.Empty<long>();
    private bool[] _busy = Array.Empty<bool>();
    private long _received;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private Task _run = Task.CompletedTask;
    private volatile LiveState _state = LiveState.Paused;
    private volatile string? _error;
    private enum Stop { None, Pause, Cancel }
    private volatile Stop _stop;

    public event Action? Changed;

    private SegmentedDownload(string url, string path, HeaderProvider provider, int connections, string? proxy, int speedLimitKBps = 0)
    {
        _originalUrl = url;
        _url = new Uri(url);
        _path = path;
        _part = PartPath(path);
        _meta = MetaPath(path);
        _provider = provider;
        _conns = Math.Clamp(connections, 2, 16);
        _limitBytesPerSec = speedLimitKBps > 0 ? (long)speedLimitKBps * 1024 : 0;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,          // yönlendirmeleri kendimiz izleriz: çerez başka siteye sızmasın
            AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false,
            MaxConnectionsPerServer = _conns + 2,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(20),
        };
        SecureRoute.Apply(handler);
        if (proxy is not null) handler.Proxy = new WebProxy(SecureRoute.ForDotNet(proxy));
        _client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public static string PartPath(string path) => path + ".vetrapart";
    public static string MetaPath(string path) => path + ".vetrapart.json";
    public static bool HasPartial(string path) => File.Exists(MetaPath(path)) && File.Exists(PartPath(path));

    public long BytesReceived => Interlocked.Read(ref _received);
    public long Total => _total;
    public LiveState State => _state;
    public bool CanResume => _state == LiveState.Paused;
    public string? Error => _error;
    public int Connections => _conns;

    // ------------------------------------------------------------------ Oluşturma

    /// <summary>Sunucu parçalı isteği destekliyor ve dosya yeterince büyükse bir indirme hazırlar (başlatmaz); yoksa null.</summary>
    /// <exception cref="IOException">Diskte yeterli boş yer yok.</exception>
    public static async Task<SegmentedDownload?> TryCreateAsync(string url, string path, HeaderProvider provider, int connections, string? proxy, string? expectedMime = null, int speedLimitKBps = 0)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        var d = new SegmentedDownload(url, path, provider, connections, proxy, speedLimitKBps);
        try
        {
            var probe = await d.ProbeAsync(CancellationToken.None);
            if (probe is null || probe.Total < MinSize) { d.Dispose(); return null; }
            // İndirilecek şey bir web sayfası gibi görünüyorsa (oturum süresi bitti, giriş sayfası) dosya sayılmaz.
            if (probe.Mime == "text/html" && expectedMime is not null && !expectedMime.Contains("html", StringComparison.OrdinalIgnoreCase)) { d.Dispose(); return null; }
            EnsureFreeSpace(path, probe.Total);
            d.Apply(probe);
            d.InitChunks();
            d.SaveMeta();
            return d;
        }
        catch (IOException) { d.Dispose(); throw; }
        catch { d.Dispose(); return null; }
    }

    /// <summary>Önceki oturumdan kalan yarım indirmeyi yükler (Resume() ile sürdürülür); kayıt yoksa ya da bozuksa null.</summary>
    public static SegmentedDownload? LoadPartial(string url, string path, HeaderProvider provider, int connections, string? proxy, int speedLimitKBps = 0)
    {
        if (!HasPartial(path) || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        try
        {
            var meta = JsonSerializer.Deserialize<Meta>(File.ReadAllText(MetaPath(path)));
            if (meta is null || meta.Total <= 0 || meta.ChunkSize < 65536) return null;
            var d = new SegmentedDownload(url, path, provider, connections, proxy, speedLimitKBps) { _total = meta.Total, _chunkSize = meta.ChunkSize, _etag = meta.ETag };
            d.InitChunks();
            var bits = Convert.FromBase64String(meta.Done);
            Array.Copy(bits, d._done, Math.Min(bits.Length, d._done.Length));
            d._received = 0;
            long[] got = Array.Empty<long>();
            if (!string.IsNullOrEmpty(meta.Got))
            {
                var raw = Convert.FromBase64String(meta.Got);
                got = new long[raw.Length / 8];
                Buffer.BlockCopy(raw, 0, got, 0, got.Length * 8);
            }
            for (var i = 0; i < d._done.Length; i++)
            {
                if (d._done[i] == 1) d._got[i] = d.ChunkLength(i);
                else if (i < got.Length) d._got[i] = Math.Clamp(got[i], 0, d.ChunkLength(i));   // yarım parça: yazılmış kısım korunur
                d._received += d._got[i];
            }
            return d;
        }
        catch { return null; }
    }

    private static void EnsureFreeSpace(string path, long total)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (root is not null && new DriveInfo(root).AvailableFreeSpace < total + (64L << 20))
                throw new IOException("Diskte yeterli boş yer yok.");
        }
        catch (IOException) { throw; }
        catch { /* sürücü bilgisi okunamadıysa denemeye devam */ }
    }

    private void Apply(Probe p)
    {
        _url = p.Url;
        _headers = p.Headers;
        _total = p.Total;
        _etag = p.ETag;
        if (_chunkSize == 0) _chunkSize = p.Total > (16L << 30) ? 16 << 20 : 8 << 20;
    }

    private void InitChunks()
    {
        var n = (int)((_total + _chunkSize - 1) / _chunkSize);
        _done = new byte[n];
        _got = new long[n];
        _busy = new bool[n];
    }

    private long ChunkStart(int i) => (long)i * _chunkSize;
    private long ChunkLength(int i) => Math.Min(_chunkSize, _total - ChunkStart(i));

    // ------------------------------------------------------------------ Sunucuyu yokla

    private sealed record Probe(Uri Url, long Total, string? ETag, string? Mime, IDictionary<string, string> Headers);

    private async Task<Probe?> ProbeAsync(CancellationToken ct)
    {
        var uri = new Uri(_originalUrl);
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            var headers = await _provider(uri);
            using var req = NewRequest(uri, headers, 0, 0);
            using var resp = await _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            var code = (int)resp.StatusCode;
            if (code is 301 or 302 or 303 or 307 or 308)
            {
                var loc = resp.Headers.Location;
                if (loc is null) return null;
                var next = loc.IsAbsoluteUri ? loc : new Uri(uri, loc);
                if (next.Scheme is not ("http" or "https")) return null;
                if (uri.Scheme == "https" && next.Scheme == "http") return null;   // şifresizliğe düşürme yok
                uri = next;
                continue;
            }
            if (resp.StatusCode != HttpStatusCode.PartialContent) return null;
            var range = resp.Content.Headers.ContentRange;
            if (range?.Length is not > 0 || range.From != 0) return null;
            if (_total > 0 && range.Length != _total) throw new ChangedException();
            if (_etag is not null && resp.Headers.ETag?.Tag is { } tag && tag != _etag) throw new ChangedException();
            return new Probe(uri, range.Length.Value, resp.Headers.ETag?.Tag, resp.Content.Headers.ContentType?.MediaType?.ToLowerInvariant(), headers);
        }
        return null;
    }

    private HttpRequestMessage NewRequest(Uri uri, IDictionary<string, string> headers, long from, long to)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, uri) { Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionOrLower };
        req.Headers.Range = new RangeHeaderValue(from, to);
        req.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
        return req;
    }

    private sealed class ChangedException : Exception { }
    private sealed class FatalException : Exception { public FatalException(string m, bool permanent) : base(m) { Permanent = permanent; } public bool Permanent { get; } }
    private sealed class StatusException : Exception { public StatusException(int code) : base("HTTP " + code) { Code = code; } public int Code { get; } }

    // ------------------------------------------------------------------ Başlat, duraklat, sürdür, iptal

    public void Start()
    {
        if (_state == LiveState.Completed || _state == LiveState.Canceled || _state == LiveState.Failed) return;
        _stop = Stop.None;
        _error = null;
        _state = LiveState.InProgress;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        AppNet.LogManual("Hızlı indirme (çok bağlantılı)", _originalUrl);
        _run = Task.Run(() => RunAsync(ct));
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (_state != LiveState.InProgress) return;
        _stop = Stop.Pause;
        _cts?.Cancel();
    }

    public void Resume()
    {
        if (_state != LiveState.Paused) return;
        _ = ResumeAsync();
    }

    private async Task ResumeAsync()
    {
        _error = null;
        _state = LiveState.InProgress;   // arayüz hemen "sürüyor" göstersin
        Changed?.Invoke();
        try
        {
            await _run;
            var probe = await ProbeAsync(CancellationToken.None);
            if (probe is null) { Fail(LiveState.Paused, "Sunucuya bağlanılamadı ya da bağlantı artık geçerli değil."); return; }
            if (_state != LiveState.InProgress) return;   // bu arada iptal edildi
            _url = probe.Url; _headers = probe.Headers;
            _state = LiveState.Paused;   // Start() yeniden başlatır
            Start();
        }
        catch (ChangedException) { Fail(LiveState.Failed, "Dosya sunucuda değişmiş; indirme sürdürülemez."); }
        catch (Exception) { Fail(LiveState.Paused, "Sunucuya bağlanılamadı."); }
    }

    public void Cancel()
    {
        if (_state is LiveState.Completed or LiveState.Canceled) return;
        if (_state == LiveState.InProgress && !_run.IsCompleted)
        {
            _stop = Stop.Cancel;
            _cts?.Cancel();
            return;
        }
        Cleanup();
        _state = LiveState.Canceled;
        _client.Dispose();
        Changed?.Invoke();
    }

    private void Fail(LiveState state, string message)
    {
        _error = message;
        _state = state;
        if (state == LiveState.Failed) { Cleanup(); _client.Dispose(); }
        Changed?.Invoke();
    }

    private void Cleanup()
    {
        try { if (File.Exists(_part)) File.Delete(_part); } catch { }
        try { if (File.Exists(_meta)) File.Delete(_meta); } catch { }
    }

    // ------------------------------------------------------------------ Çalışma

    private async Task RunAsync(CancellationToken userCt)
    {
        string? fatal = null;
        var permanent = false;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(userCt);
            using (var handle = File.OpenHandle(_part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, FileOptions.Asynchronous))
            {
                if (RandomAccess.GetLength(handle) != _total) RandomAccess.SetLength(handle, _total);
                var remaining = _done.Count(b => b == 0);
                var saver = Task.Run(async () =>
                {
                    try { while (true) { await Task.Delay(5000, linked.Token); SaveMeta(); } } catch (OperationCanceledException) { }
                });
                void Report(string message, bool perm)
                {
                    lock (_gate) { if (fatal is null) { fatal = message; permanent = perm; } }
                    linked.Cancel();
                }
                var workers = Enumerable.Range(0, Math.Max(1, Math.Min(_conns, remaining)))
                    .Select(_ => Task.Run(() => WorkerAsync(handle, linked.Token, Report))).ToArray();
                await Task.WhenAll(workers);
                linked.Cancel();
                await saver;
            }
            SaveMeta();
        }
        catch (Exception ex)
        {
            fatal ??= ex is IOException ? "Dosya yazılamadı (disk dolu olabilir)." : "Beklenmeyen hata.";
        }

        if (_done.All(b => b == 1)) { Finish(); return; }
        if (_stop == Stop.Cancel) { Cleanup(); _state = LiveState.Canceled; _client.Dispose(); Changed?.Invoke(); return; }
        if (_stop == Stop.Pause) { _state = LiveState.Paused; Changed?.Invoke(); return; }
        Fail(permanent ? LiveState.Failed : LiveState.Paused, fatal ?? "Bağlantı kesildi.");
    }

    private void Finish()
    {
        try
        {
            var target = _path;
            for (var i = 1; File.Exists(target) && i < 1000; i++)
                target = Path.Combine(Path.GetDirectoryName(_path) ?? "", $"{Path.GetFileNameWithoutExtension(_path)} ({i}){Path.GetExtension(_path)}");
            File.Move(_part, target);
            try { File.Delete(_meta); } catch { }
            _state = LiveState.Completed;
            FinalPath = target;
            _client.Dispose();
        }
        catch (Exception ex) { _error = "Dosya taşınamadı."; _ = ex; _state = LiveState.Paused; }
        Changed?.Invoke();
    }

    /// <summary>Tamamlanınca dosyanın son yolu (aynı adlı dosya varsa değişmiş olabilir).</summary>
    public string? FinalPath { get; private set; }

    private int Take()
    {
        lock (_gate)
        {
            for (var i = 0; i < _done.Length; i++)
                if (_done[i] == 0 && !_busy[i]) { _busy[i] = true; return i; }
            return -1;
        }
    }

    private void Release(int i) { lock (_gate) _busy[i] = false; }

    private async Task WorkerAsync(Microsoft.Win32.SafeHandles.SafeFileHandle handle, CancellationToken ct, Action<string, bool> report)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var i = Take();
                if (i < 0) return;
                try { await FetchChunkAsync(i, handle, buffer, ct); }
                catch (OperationCanceledException) { return; }
                catch (FatalException f) { report(f.Message, f.Permanent); return; }
                catch (IOException) { report("Dosya yazılamadı (disk dolu olabilir).", false); return; }
                finally { Release(i); }
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private async Task FetchChunkAsync(int i, Microsoft.Win32.SafeHandles.SafeFileHandle handle, byte[] buffer, CancellationToken ct)
    {
        var failures = 0;
        var start = ChunkStart(i);
        var length = ChunkLength(i);
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var before = _got[i];
            StatusException? status = null;
            try
            {
                await FetchOnceAsync(i, start, length, handle, buffer, ct);
                if (_got[i] >= length) { _done[i] = 1; return; }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (FatalException) { throw; }
            catch (StatusException s) { status = s; }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) { /* sunucu sustu (boşta zaman aşımı) */ }

            if (_got[i] > before) failures = 0; else failures++;
            if (status is { Code: 401 or 403 or 404 or 410 } && failures >= 3)
                throw new FatalException(status.Code is 404 or 410 ? "Bağlantı artık geçerli değil." : "Sunucu isteği reddetti; bağlantının süresi dolmuş olabilir.", false);
            if (failures >= 6) throw new FatalException("Bağlantı kesildi.", false);
            await Task.Delay(Math.Min(20000, 500 << Math.Min(failures, 6)), ct);
        }
    }

    private async Task FetchOnceAsync(int i, long start, long length, Microsoft.Win32.SafeHandles.SafeFileHandle handle, byte[] buffer, CancellationToken ct)
    {
        var from = start + _got[i];
        var to = start + length - 1;
        using var req = NewRequest(_url, _headers, from, to);
        if (_etag is not null) req.Headers.TryAddWithoutValidation("If-Range", _etag);
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(ct);
        idle.CancelAfter(TimeSpan.FromSeconds(45));
        using var resp = await _client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, idle.Token);
        var code = (int)resp.StatusCode;
        if (code == 200 || code == 416) throw new FatalException("Sunucu parçalı indirmeyi desteklemiyor ya da dosya değişmiş.", true);
        if (code != 206) throw new StatusException(code);
        if (resp.Content.Headers.ContentRange?.From != from) throw new FatalException("Sunucu beklenmeyen bir parça gönderdi.", true);
        await using var stream = await resp.Content.ReadAsStreamAsync(idle.Token);
        while (_got[i] < length)
        {
            idle.CancelAfter(TimeSpan.FromSeconds(45));
            var want = (int)Math.Min(buffer.Length, length - _got[i]);
            var n = await stream.ReadAsync(buffer.AsMemory(0, want), idle.Token);
            if (n == 0) return;
            await RandomAccess.WriteAsync(handle, buffer.AsMemory(0, n), start + _got[i], ct);
            _got[i] += n;
            Interlocked.Add(ref _received, n);
            Changed?.Invoke();
            await ThrottleAsync(n, ct);
        }
    }

    private async Task ThrottleAsync(int bytes, CancellationToken ct)
    {
        if (_limitBytesPerSec <= 0 || bytes <= 0) return;
        const int windowMs = 250;
        var budgetPerWindow = Math.Max(4096, _limitBytesPerSec * windowMs / 1000);
        while (!ct.IsCancellationRequested)
        {
            int delayMs;
            lock (_rateGate)
            {
                var now = Environment.TickCount64;
                if (_rateWindowTicks == 0 || now - _rateWindowTicks >= windowMs)
                {
                    _rateWindowTicks = now;
                    _rateWindowBytes = 0;
                }
                if (_rateWindowBytes + bytes <= budgetPerWindow)
                {
                    _rateWindowBytes += bytes;
                    return;
                }
                delayMs = Math.Clamp((int)(_rateWindowTicks + windowMs - now), 10, windowMs);
            }
            await Task.Delay(delayMs, ct);
        }
    }

    // ------------------------------------------------------------------ Yarım kalanı diske yaz

    private sealed class Meta
    {
        public long Total { get; set; }
        public int ChunkSize { get; set; }
        public string? ETag { get; set; }
        public string Done { get; set; } = "";
        public string Got { get; set; } = "";
    }

    private void SaveMeta()
    {
        try
        {
            byte[] bits;
            var gotBytes = new byte[_got.Length * 8];
            lock (_gate) { bits = (byte[])_done.Clone(); Buffer.BlockCopy(_got, 0, gotBytes, 0, gotBytes.Length); }
            var json = JsonSerializer.Serialize(new Meta { Total = _total, ChunkSize = _chunkSize, ETag = _etag, Done = Convert.ToBase64String(bits), Got = Convert.ToBase64String(gotBytes) });
            var tmp = _meta + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _meta, overwrite: true);
        }
        catch { /* bir sonraki kayıtta yeniden denenir */ }
    }

    public void Dispose() => _client.Dispose();
}
