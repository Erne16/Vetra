using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace Vetra;

/// <summary>
/// Vetra'nın kendi bağlantılarının yolu: Ayarlar'daki şifreli DNS (DoH) ve vekil sunucu yalnızca sayfalara değil bunlara da uygulanır.
/// Şifreli DNS açıkken yanıt alınamazsa bağlantı kurulmaz, Windows'un şifresiz DNS'ine sessizce dönülmez (sayfalarda da böyledir).
/// </summary>
public static class SecureRoute
{
    private static volatile string? _doh, _proxy;
    private static readonly ConcurrentDictionary<string, (IPAddress[] Addresses, long Expires)> Cache = new(StringComparer.OrdinalIgnoreCase);

    // DoH sunucusunun kendi adı Windows'tan öğrenilir; başka türlü ilk bağlantı kurulamaz.
    private static readonly Lazy<HttpClient> DohClient = new(() => new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5), PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    }) { Timeout = TimeSpan.FromSeconds(8), DefaultRequestVersion = HttpVersion.Version20 });

    /// <summary>Uygulama açılırken, ilk istekten önce çağrılır (motor da bu ayarları açılışta okur). Boş değer: kapalı.</summary>
    public static void Configure(string? dohUrl, string? proxy)
    {
        _doh = string.IsNullOrWhiteSpace(dohUrl) ? null : dohUrl;
        _proxy = string.IsNullOrWhiteSpace(proxy) ? null : proxy;
        Cache.Clear();
    }

    public static void Apply(SocketsHttpHandler handler)
    {
        // Ad çözümünü de vekil yapar. Bu bilgisayarın kendisine giden istekler vekile verilmez (motor da böyle davranır).
        if (_proxy is { } proxy) handler.Proxy = new WebProxy(ForDotNet(proxy)) { BypassList = new[] { @"^https?://(localhost|[^/]+\.localhost|127\.[0-9.]+|\[::1\])(:\d+)?(/|$)" } };
        handler.ConnectCallback = ConnectAsync;
    }

    /// <summary>.NET, "socks4" vekilde site adını Windows'un şifresiz DNS'ine sorar; "socks4a" adı vekile gönderir.</summary>
    public static string ForDotNet(string proxy) => proxy.StartsWith("socks4://", StringComparison.OrdinalIgnoreCase) ? "socks4a://" + proxy[9..] : proxy;

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        var target = context.DnsEndPoint;
        // Bağlanılan yer istenen site değilse vekil sunucudur; onun adı (çoğu kez yerel) Windows'tan çözülür.
        var viaProxy = context.InitialRequestMessage.Method == HttpMethod.Connect || !string.Equals(context.InitialRequestMessage.RequestUri?.IdnHost.Trim('[', ']'), target.Host.Trim('[', ']'), StringComparison.OrdinalIgnoreCase);
        var addresses = !viaProxy && _doh is { } doh && NeedsLookup(target.Host)
            ? await ResolveAsync(doh, target.Host, ct).ConfigureAwait(false)
            : await Dns.GetHostAddressesAsync(target.Host, ct).ConfigureAwait(false);

        Exception? last = null;
        for (var i = 0; i < addresses.Length; i++)
        {
            var socket = new Socket(addresses[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            if (i < addresses.Length - 1) limit.CancelAfter(TimeSpan.FromSeconds(4)); // yanıtsız adres sıradakini bekletmesin
            try
            {
                await socket.ConnectAsync(new IPEndPoint(addresses[i], target.Port), limit.Token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                ct.ThrowIfCancellationRequested();
                last = ex;
            }
        }
        throw new HttpRequestException($"{target.Host} adresine bağlanılamadı.", last);
    }

    /// <summary>IP adresleri ile yalnızca bu bilgisayarda ya da ev ağında anlamı olan adlar şifreli DNS'e sorulmaz.</summary>
    public static bool NeedsLookup(string host)
    {
        host = host.Trim('[', ']').TrimEnd('.');
        if (!host.Contains('.') || IPAddress.TryParse(host, out _)) return false;
        return !new[] { ".localhost", ".local", ".lan", ".internal", ".home.arpa" }.Any(s => host.EndsWith(s, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<IPAddress[]> ResolveAsync(string doh, string host, CancellationToken ct)
    {
        if (Cache.TryGetValue(host, out var hit) && hit.Expires > Environment.TickCount64) return hit.Addresses;
        var v4 = AskAsync(doh, host, 1, ct);
        var v6 = AskAsync(doh, host, 28, ct);
        try { await Task.WhenAll(v4, v6).ConfigureAwait(false); } catch { ct.ThrowIfCancellationRequested(); } // biri yanıt verdiyse yeter
        var answers = new[] { v4, v6 }.Where(t => t.IsCompletedSuccessfully).Select(t => t.Result).ToList();
        var addresses = answers.SelectMany(a => a.Addresses).ToArray();
        if (addresses.Length == 0)
            throw new HttpRequestException($"Şifreli DNS {host} adresini bulamadı.", v4.Exception?.InnerException ?? v6.Exception?.InnerException);
        var ttl = Math.Clamp(answers.Where(a => a.Addresses.Length > 0).Min(a => a.Ttl), 30, 3600);
        if (answers.Count == 2) // yarım yanıt yalnızca bu bağlantıda kullanılır: IPv4 sorusu bir an yanıtsız kaldı diye site bir saat erişilmez olmasın
        {
            if (Cache.Count > 500) Cache.Clear();
            Cache[host] = (addresses, Environment.TickCount64 + ttl * 1000L);
        }
        return addresses;
    }

    private static async Task<(IPAddress[] Addresses, int Ttl)> AskAsync(string doh, string host, ushort type, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, doh) { Version = HttpVersion.Version20, Content = new ByteArrayContent(BuildQuery(host, type)) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/dns-message");
        request.Headers.Accept.ParseAdd("application/dns-message");
        using var response = await DohClient.Value.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return ParseAnswer(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), type);
    }

    /// <summary>RFC 1035 sorgusu. Kimlik 0'dır (RFC 8484: istek zaten kendi yanıtını alır).</summary>
    public static byte[] BuildQuery(string host, ushort type)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 0, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 }); // özyinelemeli tek soru
        foreach (var label in new System.Globalization.IdnMapping().GetAscii(host.TrimEnd('.')).Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length is 0 or > 63) throw new HttpRequestException("Geçersiz alan adı: " + host);
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }
        ms.Write(new byte[] { 0, (byte)(type >> 8), (byte)type, 0, 1 });
        return ms.ToArray();
    }

    /// <summary>Yanıttaki istenen türden adresler ve en kısa geçerlilik süreleri. Bozuk ileti InvalidDataException verir.</summary>
    public static (IPAddress[] Addresses, int Ttl) ParseAnswer(byte[] m, ushort type)
    {
        try
        {
            if ((m[2] & 0x80) == 0 || (m[3] & 0x0F) is not (0 or 3)) throw new InvalidDataException("DNS yanıtı hatalı.");
            int questions = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(4)), answers = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(6)), at = 12;
            for (var i = 0; i < questions; i++) at = SkipName(m, at) + 4;
            var found = new List<IPAddress>();
            var ttl = int.MaxValue;
            for (var i = 0; i < answers; i++)
            {
                at = SkipName(m, at);
                var rtype = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at));
                var life = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(m.AsSpan(at + 4)), int.MaxValue);
                int size = BinaryPrimitives.ReadUInt16BigEndian(m.AsSpan(at + 8));
                var data = m.AsSpan(at + 10, size);
                if (rtype == type && size == (type == 1 ? 4 : 16)) { found.Add(new IPAddress(data)); ttl = Math.Min(ttl, life); }
                at += 10 + size;
            }
            return (found.ToArray(), found.Count > 0 ? ttl : 0);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException) { throw new InvalidDataException("DNS yanıtı eksik."); }
    }

    private static int SkipName(byte[] m, int at)
    {
        while (true)
        {
            var len = m[at];
            if (len == 0) return at + 1;
            if ((len & 0xC0) == 0xC0) return at + 2; // sıkıştırılmış ad: başka yere işaret eder
            at += len + 1;
        }
    }
}
