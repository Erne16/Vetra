using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace Vetra;

/// <summary>
/// Ana sayfa kutucukları için site simgeleri. Simgeler yalnızca sitenin kendisinden alınır (Google'ın simge servisi gibi
/// üçüncü taraf kullanılmaz) ve veri klasöründe saklanır: önce gezinirken tarayıcının aldığı simge, kısayol eklenince de
/// sitenin yüksek çözünürlüklü uygulama simgesi (apple-touch-icon) indirilir.
/// </summary>
public static class SiteIcons
{
    private static readonly string Folder = Path.Combine(AppData.Folder, "icons");
    private static readonly HashSet<string> InFlight = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Tried = new(StringComparer.OrdinalIgnoreCase); // oturum başına bir deneme
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Windows.Media.ImageSource?> ImageCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>İstemci her çağrıda oluşturulur: isteği kullanıcı mı başlattı (kısayol eklendi) bilgisi günlüğe ve sessizlik moduna yansısın.</summary>
    private static HttpClient CreateClient(bool userInitiated, string purpose = "Site simgesi (ana sayfa kutucuğu)")
        => AppNet.CreateClient(purpose, userInitiated, TimeSpan.FromSeconds(8),
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");

    private static string? HostOf(string url)
        => Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == "https" || uri.Scheme == "http") ? uri.Host.ToLowerInvariant() : null;

    private static string PathFor(string host, bool custom = false)
        => Path.Combine(Folder, string.Concat(host.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' ? c : '_')) + (custom ? ".custom.png" : ".png"));

    public static bool Has(string url) => HostOf(url) is { } host && (File.Exists(PathFor(host, true)) || File.Exists(PathFor(host)));

    public static bool HasCustom(string url) => HostOf(url) is { } host && File.Exists(PathFor(host, true));

    /// <summary>Kullanıcının seçtiği resmi bu sitenin kutucuk simgesi yapar (128 piksel PNG'ye küçültülür).</summary>
    public static bool SetCustom(string url, string imageFile)
    {
        if (HostOf(url) is not { } host) return false;
        var png = ToPng(File.ReadAllBytes(imageFile), 128);
        if (png is null) return false;
        Directory.CreateDirectory(Folder);
        File.WriteAllBytes(PathFor(host, true), png);
        Forget(host);
        return true;
    }

    public static void ClearCustom(string url)
    {
        if (HostOf(url) is { } host)
        {
            try { File.Delete(PathFor(host, true)); } catch { }
            Forget(host);
        }
    }

    /// <summary>Kayıtlı simgeyi WPF görseli olarak (bellek önbelleğinden) döner; yoksa null.</summary>
    public static System.Windows.Media.ImageSource? ImageFor(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || HostOf(url) is not { } host) return null;
        return ImageCache.GetOrAdd(host, h =>
        {
            try
            {
                var path = SameSite(h).SelectMany(x => new[] { PathFor(x, true), PathFor(x) }).FirstOrDefault(File.Exists);
                return path is null ? null : Decode(File.ReadAllBytes(path));
            }
            catch { return null; }
        });
    }

    /// <summary>Simgesi aynı olan adresler: sitenin kendisi, "www."li ya da "www."siz hâli ve ana alan adı (accounts.google.com → google.com).</summary>
    public static IEnumerable<string> SameSite(string host)
    {
        yield return host;
        var root = ThirdParties.Registrable(host);
        // github.io gibi ortak alanlarda ana ad başkasınındır.
        if (ThirdParties.IsSharedSuffix(root) || System.Net.IPAddress.TryParse(host, out _)) yield break;
        foreach (var other in new[] { host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : "www." + host, root, "www." + root }.Distinct())
            if (other != host) yield return other;
    }

    public static System.Windows.Media.ImageSource? Decode(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.DecodePixelWidth = 64; // şifre ayrıntısında 36 piksel, yüksek çözünürlüklü ekranda iki katı
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    /// <summary>Bir sitenin simgesi değişti: onu kullanan bütün adreslerin bellekteki görseli atılır.</summary>
    private static void Forget(string host)
    {
        var root = ThirdParties.Registrable(host);
        foreach (var key in ImageCache.Keys.Where(k => k == host || ThirdParties.Registrable(k) == root).ToList()) ImageCache.TryRemove(key, out _);
    }

    /// <summary>Kayıtlı simgenin data adresi; yoksa null (kutucukta harf gösterilir).</summary>
    public static string? DataUri(string url)
    {
        try
        {
            if (HostOf(url) is not { } host) return null;
            var path = File.Exists(PathFor(host, true)) ? PathFor(host, true) : PathFor(host);
            return File.Exists(path) ? "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(path)) : null;
        }
        catch { return null; }
    }

    /// <summary>Simgesi olmayan ve bu oturumda denenmemiş siteler (her site için bir adres; en çok <paramref name="max"/>).</summary>
    public static List<string> Missing(IEnumerable<string> urls, int max)
    {
        var result = new List<string>();
        var hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var url in urls)
        {
            if (HostOf(url) is not { } host || !hosts.Add(host) || Has(url)) continue;
            lock (InFlight) { if (Tried.Contains(host)) continue; }
            result.Add(url);
            if (result.Count >= max) break;
        }
        return result;
    }

    /// <summary>Kullanıcının bastığı "eksik simgeleri indir": her siteden yalnızca kendi simgesi istenir (günlüğe yazılır), en çok 4 eşzamanlı.</summary>
    public static async Task<int> FetchManyAsync(IEnumerable<string> urls)
    {
        var gate = new SemaphoreSlim(4);
        var ok = 0;
        await Task.WhenAll(urls.Select(async url =>
        {
            await gate.WaitAsync();
            try { if (await FetchAsync(url, userInitiated: true)) { Forget(HostOf(url) ?? ""); Interlocked.Increment(ref ok); } }
            catch { }
            finally { gate.Release(); }
        }));
        return ok;
    }

    /// <summary>Gezinirken tarayıcının aldığı simge (PNG); daha büyüğü yoksa kaydedilir.</summary>
    public static void SaveFromBrowser(string url, byte[] png)
    {
        try
        {
            if (HostOf(url) is not { } host || png.Length < 100) return;
            var path = PathFor(host);
            if (File.Exists(path) && new FileInfo(path).Length >= png.Length) return;
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(path, png);
            Forget(host);
        }
        catch { }
    }

    /// <summary>
    /// Sitenin büyük simgesini (apple-touch-icon / en büyük "icon", yoksa favicon.ico) indirip 128 piksele küçültür.
    /// Yalnızca kullanıcının eklediği ya da sık gezdiği sitelere, o sitenin kendisinden istenir. Başarılıysa true.
    /// </summary>
    public static async Task<bool> FetchAsync(string url, bool userInitiated = false)
    {
        if (HostOf(url) is not { } host) return false;
        if (AppNet.SilentMode && !userInitiated) return false; // Mutlak Sessizlik Modu: otomatik simge indirme yok (ve "denendi" sayılmaz)
        lock (InFlight) { if (!Tried.Add(host) || !InFlight.Add(host)) return false; }
        try
        {
            using var http = CreateClient(userInitiated);
            if (await DownloadAsync(http, url) is not { } png) return false;
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(PathFor(host), png);
            return true;
        }
        catch { return false; }
        finally { lock (InFlight) InFlight.Remove(host); }
    }

    /// <summary>Şifre listesi için: simge klasöre yazılmadan döner. Site simge vermediyse null; siteye hiç ulaşılamadıysa istisna.</summary>
    public static async Task<byte[]?> DownloadForVaultAsync(string origin)
    {
        using var http = CreateClient(userInitiated: true, "Site simgesi (şifre listesi)");
        return await DownloadAsync(http, origin);
    }

    private static async Task<byte[]?> DownloadAsync(HttpClient http, string url)
    {
        var page = new Uri(url);
        var origin = new Uri($"{page.Scheme}://{page.Authority}/");
        var candidates = new List<(Uri Uri, int Score)>();
        var reached = false;
        Exception? failure = null;
        try
        {
            using var response = await http.GetAsync(origin, HttpCompletionOption.ResponseHeadersRead);
            reached = true;
            var html = await ReadLimitedAsync(response, 512 * 1024);
            foreach (Match link in Regex.Matches(html, @"<link\b[^>]*>", RegexOptions.IgnoreCase))
            {
                var tag = link.Value;
                var rel = Attr(tag, "rel")?.ToLowerInvariant() ?? "";
                var href = Attr(tag, "href");
                if (href is null || !rel.Contains("icon") || href.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
                if (!Uri.TryCreate(response.RequestMessage?.RequestUri ?? origin, System.Net.WebUtility.HtmlDecode(href), out var iconUri)) continue;
                if (iconUri.Scheme != "https" && iconUri.Scheme != "http") continue;
                var size = int.TryParse(Regex.Match(Attr(tag, "sizes") ?? "", @"\d+").Value, out var s) ? s : 32;
                var score = (rel.Contains("apple-touch-icon") ? 1000 : 0) + Math.Min(size, 512);
                candidates.Add((iconUri, score));
            }
        }
        catch (Exception ex) { failure = ex; /* sayfa alınamadı: yalnızca favicon.ico denenir */ }
        candidates.Add((new Uri(origin, "/apple-touch-icon.png"), 900));
        candidates.Add((new Uri(origin, "/favicon.ico"), 1));

        foreach (var (iconUri, _) in candidates.OrderByDescending(c => c.Score))
        {
            try
            {
                using var response = await http.GetAsync(iconUri, HttpCompletionOption.ResponseHeadersRead);
                reached = true;
                if (!response.IsSuccessStatusCode) continue;
                var bytes = await ReadBytesLimitedAsync(response, 400 * 1024);
                var png = ToPng(bytes, 128);
                if (png is null) continue;
                return png;
            }
            catch (Exception ex) { failure = ex; /* sıradaki aday */ }
        }
        return reached ? null : throw failure ?? new HttpRequestException();
    }

    private static string? Attr(string tag, string name)
    {
        var m = Regex.Match(tag, name + @"\s*=\s*(""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
        return !m.Success ? null : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value;
    }

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, int max)
        => System.Text.Encoding.UTF8.GetString(await ReadBytesLimitedAsync(response, max));

    private static async Task<byte[]> ReadBytesLimitedAsync(HttpResponseMessage response, int max)
    {
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var memory = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            memory.Write(buffer, 0, Math.Min(read, max - (int)memory.Length));
            if (memory.Length >= max) break;
        }
        return memory.ToArray();
    }

    /// <summary>PNG/ICO/JPG/GIF/BMP baytlarını kare PNG'ye çevirir (en büyük kare seçilir); çözülemezse null.</summary>
    private static byte[]? ToPng(byte[] bytes, int size)
    {
        try
        {
            using var input = new MemoryStream(bytes);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
            if (frame.PixelWidth < 16) return null;
            BitmapSource source = frame;
            // Kare değilse ortadan kare kesilir (fotoğraflar kutucukta ezilmesin).
            if (frame.PixelWidth != frame.PixelHeight)
            {
                var side = Math.Min(frame.PixelWidth, frame.PixelHeight);
                source = new CroppedBitmap(frame, new System.Windows.Int32Rect((frame.PixelWidth - side) / 2, (frame.PixelHeight - side) / 2, side, side));
            }
            if (source.PixelWidth > size)
                source = new TransformedBitmap(source, new System.Windows.Media.ScaleTransform((double)size / source.PixelWidth, (double)size / source.PixelHeight));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch { return null; }
    }
}
