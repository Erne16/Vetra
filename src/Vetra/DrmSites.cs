namespace Vetra;

/// <summary>
/// Yayınını korumalı (DRM) veren siteler. Vetra'da oynamayabileceklerini kullanıcı, video hata verince değil siteye girince öğrensin.
/// Liste yalnızca bu bilgisayarda okunur. Yayınlarının çoğu korumasız olan siteler (YouTube gibi) burada yer almaz.
/// </summary>
public static class DrmSites
{
    /// <summary>Widevine'dan başka Google'ın onayladığı bir tarayıcı da isteyen büyük siteler: ayar açık olsa da uyarılır.</summary>
    private static readonly HashSet<string> ApprovedOnly = new(StringComparer.OrdinalIgnoreCase)
    { "netflix.com", "disneyplus.com", "primevideo.com", "hbomax.com", "max.com", "tv.apple.com" };

    /// <summary>Widevine kuruluysa çalışabilecek siteler: yalnızca "Korumalı video ve müzik" kapalıyken uyarılır.</summary>
    private static readonly HashSet<string> NeedsModule = new(StringComparer.OrdinalIgnoreCase)
    { "open.spotify.com", "music.apple.com", "listen.tidal.com", "deezer.com", "music.amazon.com", "mubi.com", "exxen.com", "todtv.com.tr", "ssportplus.com" };

    /// <summary>Uyarılacak sitenin listedeki adı; uyarı gerekmiyorsa null.</summary>
    public static string? NoticeFor(string? url, bool moduleEnabled)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
        return Match(ApprovedOnly, uri.Host) ?? (moduleEnabled ? null : Match(NeedsModule, uri.Host));
    }

    private static string? Match(HashSet<string> sites, string host)
    {
        for (var name = host.TrimEnd('.').ToLowerInvariant(); name.Contains('.'); name = name[(name.IndexOf('.') + 1)..])
            if (sites.Contains(name)) return name;
        return null;
    }
}
