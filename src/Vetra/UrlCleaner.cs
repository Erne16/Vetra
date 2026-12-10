using System.Net;

namespace Vetra;

/// <summary>Adreslerden izleme parametrelerini ve Google yönlendirmelerini temizler.</summary>
public static class UrlCleaner
{
    private static readonly HashSet<string> TrackingParams = new(StringComparer.OrdinalIgnoreCase)
    {
        "fbclid", "gclid", "gclsrc", "dclid", "gbraid", "wbraid", "msclkid", "yclid", "twclid", "ttclid",
        "igshid", "mc_eid", "mc_cid", "_hsenc", "_hsmi", "mkt_tok", "vero_id", "oly_enc_id", "oly_anon_id",
        "__s", "_openstat", "wickedid", "ref_src", "ref_url",
    };

    /// <summary>Temizlenmiş adresi döndürür; değişiklik yoksa girdiyi olduğu gibi döndürür.</summary>
    public static string Clean(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return url;

        // google.com/url?q=HEDEF → doğrudan hedef
        if (IsGoogleHost(uri.Host) && uri.AbsolutePath == "/url")
        {
            var target = GetParam(uri.Query, "q") ?? GetParam(uri.Query, "url");
            if (target is not null &&
                Uri.TryCreate(target, UriKind.Absolute, out var t) &&
                (t.Scheme == Uri.UriSchemeHttp || t.Scheme == Uri.UriSchemeHttps))
            {
                return Clean(t.AbsoluteUri);
            }
        }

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
