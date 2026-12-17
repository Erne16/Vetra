namespace Vetra.Cef;

/// <summary>Motor işleyicilerinin saf (CefSharp'a bağlı olmayan) kuralları; birim testlenir.</summary>
public static class EnginePolicies
{
    // "X ile giriş" açılır pencereleri sayfanın window.opener bağına ihtiyaç duyar (postMessage ile oturumu ana sayfaya döndürür).
    // Yalnızca bilinen kimlik sağlayıcıların, kullanıcı tıklamasıyla açılan açılır pencereleri sekmeye çevrilmez, gerçek açılır pencere olarak kalır.
    private static readonly (string Host, string PathPrefix)[] OAuthPopups =
    {
        ("accounts.google.com", "/"),
        ("login.microsoftonline.com", "/"),
        ("login.live.com", "/"),
        ("appleid.apple.com", "/auth"),
        ("github.com", "/login/oauth"),
        ("github.com", "/login"),
        ("www.facebook.com", "/dialog"),
        ("www.facebook.com", "/v"),
        ("discord.com", "/oauth2"),
        ("id.twitch.tv", "/oauth2"),
        ("x.com", "/i/oauth2"),
        ("twitter.com", "/i/oauth2"),
        ("twitter.com", "/oauth"),
        ("api.twitter.com", "/oauth"),
    };

    public static bool KeepsOpener(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps) return false;
        foreach (var (host, prefix) in OAuthPopups)
            if (u.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && u.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Sayfadaki "dosya seç" kutusunun kabul ettiği uzantı/MIME listesinden Windows dosya iletişim kutusu süzgeci üretir.</summary>
    public static string BuildFileFilter(IEnumerable<string> acceptFilters, IEnumerable<string> acceptExtensions, string supportedLabel, string allLabel)
    {
        var patterns = new List<string>();
        void Add(string e)
        {
            e = e.Trim();
            if (e.Length == 0 || e.Contains('/')) return;
            if (!e.StartsWith('.')) e = "." + e;
            var p = "*" + e;
            if (!patterns.Contains(p, StringComparer.OrdinalIgnoreCase)) patterns.Add(p);
        }
        foreach (var e in acceptExtensions) Add(e);
        foreach (var f in acceptFilters)
        {
            var s = f.Trim().ToLowerInvariant();
            if (s.StartsWith('.')) { Add(s); continue; }
            switch (s)
            {
                case "image/*": foreach (var e in new[] { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp", ".svg", ".avif" }) Add(e); break;
                case "audio/*": foreach (var e in new[] { ".mp3", ".wav", ".ogg", ".m4a", ".flac", ".aac" }) Add(e); break;
                case "video/*": foreach (var e in new[] { ".mp4", ".webm", ".mkv", ".mov", ".avi" }) Add(e); break;
                case "application/pdf": Add(".pdf"); break;
                case "text/plain": Add(".txt"); break;
                case "application/zip": Add(".zip"); break;
            }
        }
        var all = allLabel + "|*.*";
        return patterns.Count == 0 ? all : supportedLabel + "|" + string.Join(";", patterns) + "|" + all;
    }

    /// <summary>
    /// Sayfanın bildirdiği simge adreslerinden WPF'in çözebileceği birini seçer: png/ico/jpg/gif/webp/bmp. Yalnızca SVG bildiren siteler
    /// (ör. GitHub: önce .svg, sonra .png) için listedeki raster simge; hiç raster yoksa sitenin /favicon.ico dosyası denenir.
    /// </summary>
    public static string? PickFavicon(IEnumerable<string>? urls, string? pageUrl)
    {
        var list = (urls ?? Array.Empty<string>()).Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
        static bool Raster(string u)
        {
            var path = Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.AbsolutePath : u;
            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            return ext is ".png" or ".ico" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" || u.StartsWith("data:image/png", StringComparison.OrdinalIgnoreCase);
        }
        var raster = list.FirstOrDefault(Raster);
        if (raster is not null) return raster;
        if (list.Count == 0) return null;
        if (Uri.TryCreate(pageUrl, UriKind.Absolute, out var page) && (page.Scheme == Uri.UriSchemeHttp || page.Scheme == Uri.UriSchemeHttps))
            return page.GetLeftPart(UriPartial.Authority) + "/favicon.ico";
        return null;
    }

    /// <summary>Durum çubuğu (bağlantı üzerine gelince) metnini çok uzunsa ortasından keser; alan adı başta ve sonda görünür kalır.</summary>
    public static string ShortenForStatus(string text, int max = 100)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= max) return text ?? "";
        var head = max * 2 / 3;
        var tail = max - head - 1;
        return text[..head] + "…" + text[^tail..];
    }

    /// <summary>file:// adresine, kullanıcı o sırada adres vermediyse (ör. sayfaya yanlışlıkla dosya bırakıldıysa) web sayfasından geçilmesin.</summary>
    public static bool IsAccidentalFileNavigation(string? targetUrl, string? currentSource, bool userTypedRecently)
    {
        if (userTypedRecently) return false;
        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var target) || target.Scheme != Uri.UriSchemeFile) return false;
        return Uri.TryCreate(currentSource, UriKind.Absolute, out var cur) && (cur.Scheme == Uri.UriSchemeHttp || cur.Scheme == Uri.UriSchemeHttps);
    }
}
