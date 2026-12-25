using System.Net.Http;

namespace Vetra;

/// <summary>Vetra'nın kendi kodunun yaptığı bir dış isteğin kaydı.</summary>
public sealed record NetLogEntry(DateTime Time, string Purpose, string Url, bool UserInitiated, string Outcome);

/// <summary>Mutlak Sessizlik Modu açıkken kullanıcı başlatmadığı için gönderilmeyen istek.</summary>
public sealed class NetBlockedException : HttpRequestException
{
    public NetBlockedException(string message) : base(message) { }
}

/// <summary>
/// Vetra'nın KENDİ kodunun yaptığı tüm dış HTTP istekleri buradan geçer: kayda alınır (tarih, adres, amaç, kullanıcı mı
/// başlattı, sonuç) ve "Mutlak Sessizlik Modu" açıksa kullanıcının başlatmadığı hiçbir istek gitmez.
///
/// Kapsam (dürüstçe): yalnızca bu uygulamanın kendi istekleri. Gezdiğiniz sitelerin ağ istekleri doğrudan bağımsız Chromium (CEF) motoru tarafından yürütülür ve reklam/izleyici süzgecinden geçer.
///
/// Gizlilik: kayıt yalnızca bellekte tutulur (en çok 500 satır), diske yazılmaz; adreslerin sorgu kısmı (?…) kayda alınmaz,
/// böylece arama önerisi gibi isteklerde yazdığınız metin günlükte durmaz.
/// </summary>
public static class AppNet
{
    private const int MaxEntries = 500;
    private static readonly object Gate = new();
    private static readonly List<NetLogEntry> Entries = new();
    private static volatile bool _silent;

    /// <summary>Sessizlik modu: açıkken kullanıcı başlatmayan istekler (otomatik liste güncelleme, simge, öneri) gönderilmez.</summary>
    public static bool SilentMode { get => _silent; set => _silent = value; }

    /// <summary>Günlüğe yeni satır eklendi (arka plan iş parçacığından gelebilir).</summary>
    public static event Action? Logged;

    /// <summary>
    /// Kayıt tutan ve sessizlik modunu uygulayan bir HttpClient. <paramref name="userInitiated"/>: bu isteği kullanıcı
    /// bir düğmeye basarak mı başlattı (true) yoksa Vetra kendiliğinden mi yapıyor (false).
    /// </summary>
    public static HttpClient CreateClient(string purpose, bool userInitiated, TimeSpan timeout, string? userAgent = null)
    {
        var route = new SocketsHttpHandler { AllowAutoRedirect = true, PooledConnectionLifetime = TimeSpan.FromMinutes(10) };
        SecureRoute.Apply(route);
        var client = new HttpClient(new GateHandler(purpose, userInitiated, route), disposeHandler: true)
        {
            Timeout = timeout,
        };
        if (userAgent is not null) client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
        return client;
    }

    /// <summary>Web motoruna yaptırılan, kullanıcının seçtiği bir gezinmeyi (ör. Google Çeviri) günlüğe yazar. İsteği engellemez.</summary>
    public static void LogManual(string purpose, string url) => Add(new NetLogEntry(DateTime.Now, purpose, Sanitize(url), true, "tarayıcıda açıldı"));

    public static IReadOnlyList<NetLogEntry> Snapshot()
    {
        lock (Gate) return Entries.ToList();
    }

    public static void Clear()
    {
        lock (Gate) Entries.Clear();
        Logged?.Invoke();
    }

    /// <summary>Adresin yalnızca şema + ana bilgisayar + yol kısmı (sorgu, parça ve kullanıcı bilgisi atılır; uzun yollar kısaltılır).</summary>
    public static string Sanitize(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "(adres yok)";
        var path = uri.AbsolutePath;
        if (path.Length > 80) path = path[..80] + "…";
        return $"{uri.Scheme}://{uri.Authority}{path}";
    }

    private static void Add(NetLogEntry entry)
    {
        lock (Gate)
        {
            Entries.Add(entry);
            if (Entries.Count > MaxEntries) Entries.RemoveRange(0, Entries.Count - MaxEntries);
        }
        Logged?.Invoke();
    }

    private sealed class GateHandler : DelegatingHandler
    {
        private readonly string _purpose;
        private readonly bool _user;

        public GateHandler(string purpose, bool userInitiated, HttpMessageHandler inner) : base(inner)
        {
            _purpose = purpose;
            _user = userInitiated;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = Sanitize(request.RequestUri?.ToString());
            if (_silent && !_user)
            {
                Add(new NetLogEntry(DateTime.Now, _purpose, url, false, "gönderilmedi (Mutlak Sessizlik Modu)"));
                throw new NetBlockedException("Mutlak Sessizlik Modu açık: kullanıcı başlatmayan bağlantılar kapalı.");
            }

            try
            {
                var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                var finalUrl = response.RequestMessage?.RequestUri?.ToString();
                var redirected = finalUrl is not null && Sanitize(finalUrl) != url ? " → " + Sanitize(finalUrl) : "";
                Add(new NetLogEntry(DateTime.Now, _purpose, url, _user, $"{(int)response.StatusCode}{redirected}"));
                return response;
            }
            catch (OperationCanceledException)
            {
                Add(new NetLogEntry(DateTime.Now, _purpose, url, _user, "iptal / zaman aşımı"));
                throw;
            }
            catch (Exception ex)
            {
                Add(new NetLogEntry(DateTime.Now, _purpose, url, _user, "hata: " + ex.GetType().Name));
                throw;
            }
        }
    }
}
