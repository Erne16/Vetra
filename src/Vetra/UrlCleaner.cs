using System.Net;

namespace Vetra;

/// <summary>Adreslerden izleme parametrelerini temizler, tıklamayı kaydeden ara sayfaları atlar.</summary>
public static class UrlCleaner
{
    private static readonly HashSet<string> TrackingParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "gclsrc", "dclid", "gbraid", "wbraid", "msclkid", "yclid", "twclid", "ttclid",
        "igshid", "mc_eid", "mc_cid", "_hsenc", "_hsmi", "mkt_tok", "vero_id", "oly_enc_id", "oly_anon_id",
        "__s", "_openstat", "wickedid", "ref_src", "ref_url",
        "__hssc", "__hstc", "__hsfp", "hsctatracking", "ml_subscriber", "ml_subscriber_hash", "rb_clickid", "s_cid", "vero_conv",
    };

    /// <summary>
    /// Tek işi tıklamayı kaydedip asıl adrese göndermek olan sayfalar ve asıl adresin durduğu parametre. Uyarı gösteren ara sayfalar (Steam, VK) ve
    /// mağaza ortaklık bağlantıları bilerek yoktur: ilki kişiyi korur, ikincisinde atlamak para iadesini ya da siteye verilen desteği bozar.
    /// </summary>
    private static readonly (string Host, string Path, string Param)[] ClickTrackers =
    {
        ("l.facebook.com", "/l.php", "u"), ("lm.facebook.com", "/l.php", "u"), ("l.messenger.com", "/l.php", "u"),
        ("l.instagram.com", "/", "u"), ("l.threads.com", "/", "u"), ("l.threads.net", "/", "u"), ("l.wl.co", "/l", "u"),
        ("www.youtube.com", "/redirect", "q"), ("m.youtube.com", "/redirect", "q"),
        ("out.reddit.com", "*", "url"), ("t.umblr.com", "/redirect", "z"), ("www.linkedin.com", "/redir/redirect", "url"),
        ("duckduckgo.com", "/l/", "uddg"), ("www.bing.com", "/ck/a", "u"),
        ("slack-redir.net", "/link", "url"), ("gate.sc", "/", "url"), ("exit.sc", "/", "url"), ("medium.com", "/r/", "url"),
    };

    /// <summary>Temizlenmiş adresi döndürür; değişiklik yoksa girdiyi olduğu gibi döndürür.</summary>
    public static string Clean(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return url;

        if (Destination(uri) is { } target) return Clean(target);

        var hash = url.IndexOf('#');
        var fragment = hash >= 0 ? url[hash..] : "";
        var beforeFragment = hash >= 0 ? url[..hash] : url;

        var q = beforeFragment.IndexOf('?');
        if (q < 0) return url;

        var basePart = beforeFragment[..q];
        var kept = new List<string>();
        var removed = false;
        foreach (var pair in beforeFragment[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = pair.Split('=', 2)[0];
            if (name.StartsWith("utm_", StringComparison.OrdinalIgnoreCase) || TrackingParams.Contains(name))
                removed = true;
            else
                kept.Add(pair);
        }

        if (!removed) return url;
        return basePart + (kept.Count > 0 ? "?" + string.Join('&', kept) : "") + fragment;
    }

    /// <summary>Adres bir tıklama kaydedicisiyse gidilecek asıl adres; değilse ya da hedef düz bir web adresi değilse null.</summary>
    private static string? Destination(Uri uri)
    {
        string? target = null;
        if (IsGoogleHost(uri.Host) && uri.AbsolutePath == "/url") target = GetParam(uri.Query, "q") ?? GetParam(uri.Query, "url");
        else
            foreach (var (host, path, param) in ClickTrackers)
                if (uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && (path == "*" || uri.AbsolutePath == path)) { target = GetParam(uri.Query, param); break; }
        if (target is not null && uri.Host.Equals("www.bing.com", StringComparison.OrdinalIgnoreCase)) target = FromBing(target);
        return Uri.TryCreate(target, UriKind.Absolute, out var t) && (t.Scheme == Uri.UriSchemeHttp || t.Scheme == Uri.UriSchemeHttps) ? t.AbsoluteUri : null;
    }

    /// <summary>Bing asıl adresi "a1" ile başlayan, adrese uygun base64 olarak yazar.</summary>
    private static string? FromBing(string value)
    {
        if (!value.StartsWith("a1", StringComparison.Ordinal)) return null;
        var b = value[2..].Replace('-', '+').Replace('_', '/');
        try { return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '='))); }
        catch (FormatException) { return null; }
    }

    private static bool IsGoogleHost(string host)
        => host.StartsWith("www.google.", StringComparison.OrdinalIgnoreCase) ||
           host.StartsWith("google.", StringComparison.OrdinalIgnoreCase);

    private static string? GetParam(string query, string name)
    {
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv[0] == name && kv.Length == 2) return WebUtility.UrlDecode(kv[1]);
        }
        return null;
    }
}
