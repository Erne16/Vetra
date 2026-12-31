namespace Vetra;

/// <summary>
/// Sayfanın hangi üçüncü taraf alan adlarına istek attığını gruplamak için saf yardımcılar. Şirket tablosu elle derlenmiş
/// küçük bir listedir (herkesçe bilinen büyük reklam/ölçüm/sosyal hizmetler); tabloda olmayan alan adı kendi adıyla gösterilir.
/// </summary>
public static class ThirdParties
{
    // Basit kayıtlı-alan-adı kuralı: son iki etiket, ama aşağıdaki iki parçalı sonekler için son üç etiket.
    private static readonly HashSet<string> TwoPartSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "com.tr", "org.tr", "net.tr", "gov.tr", "edu.tr", "gen.tr", "web.tr", "bel.tr", "k12.tr", "av.tr", "dr.tr", "pol.tr", "mil.tr", "biz.tr", "info.tr", "name.tr", "tel.tr", "tv.tr", "co.uk", "org.uk", "ac.uk", "gov.uk",
        "com.au", "net.au", "org.au", "co.jp", "co.kr", "co.in", "com.br", "com.mx", "co.za", "com.cn", "com.sg", "co.nz",
    };

    /// <summary>Herkesin kendi alt adresini açtığı barındırma alanları: "ali.github.io" ile "veli.github.io" aynı site değildir.</summary>
    private static readonly HashSet<string> HostingDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "github.io", "gitlab.io", "blogspot.com", "blogspot.com.tr", "wordpress.com", "web.app", "firebaseapp.com", "pages.dev", "workers.dev",
        "vercel.app", "netlify.app", "herokuapp.com", "onrender.com", "azurewebsites.net", "cloudfront.net", "amazonaws.com", "myshopify.com",
        "wixsite.com", "weebly.com", "tumblr.com", "glitch.me", "surge.sh", "neocities.org", "fly.dev", "translate.goog",
    };

    /// <summary>Birçok sitenin paylaştığı ortak uzantı mı ("com.tr", "co.uk", "github.io")?</summary>
    /// <summary>Altındaki her ad ayrı bir site olan uzantılar ve barındırma alanları.</summary>
    public static IEnumerable<string> SharedSuffixes => TwoPartSuffixes.Concat(HostingDomains);

    public static bool IsSharedSuffix(string domain) => TwoPartSuffixes.Contains(domain) || HostingDomains.Contains(domain);

    public static string Registrable(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return "";
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _)) return host;
        var parts = host.Split('.');
        if (parts.Length <= 2) return host;
        var lastTwo = parts[^2] + "." + parts[^1];
        return TwoPartSuffixes.Contains(lastTwo) ? string.Join('.', parts[^3..]) : lastTwo;
    }

    public static bool IsThirdParty(string? pageHost, string? requestHost)
    {
        var a = Registrable(pageHost); var b = Registrable(requestHost);
        return a.Length > 0 && b.Length > 0 && !string.Equals(a, b, StringComparison.Ordinal);
    }

    public static bool ShouldBlockThirdPartyCookie(bool strict, string? pageHost, string? requestHost, bool siteDisabled)
        => strict && !siteDisabled && IsThirdParty(pageHost, requestHost) && !SameLoginProvider(pageHost, requestHost);

    /// <summary>
    /// Başka siteye giden istekte "hangi sayfadan geliyorum" bilgisinin kısaltılmış hâli: yol ve sorgu gitmez, yalnızca sitenin adı gider;
    /// sıkı kipte boş. Değişmeyecekse null. Ölçü isteği yapan belgedir, sekmedeki sayfa değil: gömülü oynatıcının isteği dış sayfadan
    /// geliyormuş gibi gösterilirse video sunucusu reddeder (JW Player "232011") ve dış sayfanın adı gereksiz yere yayılır.
    /// </summary>
    public static string? ShortReferer(string? referer, string? requestHost, bool strict)
    {
        if (!Uri.TryCreate(referer, UriKind.Absolute, out var from) || from.Scheme is not ("http" or "https")) return null;
        if (!IsThirdParty(from.Host, requestHost)) return null;
        var wanted = strict ? "" : from.GetLeftPart(UriPartial.Authority) + "/";
        return wanted == referer ? null : wanted;
    }

    /// <summary>
    /// Bir isteğin çerezi kesilsin mi? Sayfa değişirken "sekmedeki sayfa" iki yönde de yanıltır: yeni sayfanın ilk isteklerinde motor hâlâ eski
    /// adresi bildirir (<paramref name="start"/>), eski sayfadan kalan isteğin yanıtı gelince de yenisini (<paramref name="current"/>).
    /// İsteği başlatan sayfa bu iki durumu ayırır: siteye yabancıysa eski adrese bakılmaz.
    /// </summary>
    /// <param name="foreignTo">İstek bu sayfaya göre üçüncü taraf mı (kalkanı kapalı siteler ve giriş sağlayıcıları dahil)?</param>
    /// <param name="initiator">İsteği başlatan belgenin sitesi; bilinmiyorsa null.</param>
    /// <param name="fromMainFrame">İstek sayfanın kendisinden mi geldi (gömülü bir çerçeveden değil)?</param>
    public static bool BlocksCookie(Func<string?, bool> foreignTo, string? current, string? start, string? initiator, bool fromMainFrame)
    {
        if (!foreignTo(current)) return false;
        if (initiator is null) return start is null || foreignTo(start);
        if (foreignTo(initiator)) return true;
        return !fromMainFrame && (start is null || foreignTo(start)); // yabancı sayfaya gömülü çerçevenin kendi sitesine isteği yine kesilir
    }

    /// <summary>
    /// Google ve Microsoft hesapları giriş sırasında kendi alan adları arasında çerez taşır (accounts.google.com ↔ youtube.com ↔ google.com.tr,
    /// login.live.com ↔ microsoftonline.com). Bu sitelerin kendi aralarındaki istekler "üçüncü taraf" sayılıp çerezi kesilirse giriş
    /// "çerez ayarlarınızda sorun var" diyerek takılır. Başka sitelerin Google/Microsoft'a attığı istekler yine engellenir.
    /// </summary>
    public static bool SameLoginProvider(string? pageHost, string? requestHost)
    {
        var a = OwnerOf(pageHost); var b = OwnerOf(requestHost);
        return a is not null && a == b;
    }

    private static string? OwnerOf(string? host)
    {
        var reg = Registrable(host);
        if (reg.StartsWith("google.", StringComparison.Ordinal)) return "Google"; // google.com.tr, google.de ...
        var company = CompanyOf(host);
        return company is "Google" or "Microsoft" ? company : null;
    }

    private static readonly Dictionary<string, string> Companies = new(StringComparer.OrdinalIgnoreCase)
    {
        ["google-analytics.com"] = "Google", ["googletagmanager.com"] = "Google", ["doubleclick.net"] = "Google", ["googlesyndication.com"] = "Google",
        ["googleadservices.com"] = "Google", ["gstatic.com"] = "Google", ["googleapis.com"] = "Google", ["google.com"] = "Google", ["youtube.com"] = "Google",
        ["ytimg.com"] = "Google", ["googlevideo.com"] = "Google", ["g.doubleclick.net"] = "Google", ["admob.com"] = "Google",
        ["facebook.com"] = "Meta", ["facebook.net"] = "Meta", ["fbcdn.net"] = "Meta", ["instagram.com"] = "Meta", ["whatsapp.com"] = "Meta",
        ["twitter.com"] = "X", ["twimg.com"] = "X", ["t.co"] = "X", ["x.com"] = "X",
        ["linkedin.com"] = "Microsoft", ["licdn.com"] = "Microsoft", ["bing.com"] = "Microsoft", ["clarity.ms"] = "Microsoft", ["msn.com"] = "Microsoft",
        ["microsoft.com"] = "Microsoft", ["live.com"] = "Microsoft", ["office.com"] = "Microsoft",
        ["microsoftonline.com"] = "Microsoft", ["msauth.net"] = "Microsoft", ["msftauth.net"] = "Microsoft", ["outlook.com"] = "Microsoft",
        ["gmail.com"] = "Google", ["googleusercontent.com"] = "Google", ["gvt1.com"] = "Google",
        ["amazon-adsystem.com"] = "Amazon", ["amazonaws.com"] = "Amazon", ["cloudfront.net"] = "Amazon",
        ["tiktok.com"] = "TikTok", ["tiktokcdn.com"] = "TikTok", ["byteoversea.com"] = "TikTok",
        ["criteo.com"] = "Criteo", ["criteo.net"] = "Criteo", ["taboola.com"] = "Taboola", ["outbrain.com"] = "Outbrain",
        ["adnxs.com"] = "Xandr (Microsoft)", ["rubiconproject.com"] = "Magnite", ["pubmatic.com"] = "PubMatic", ["openx.net"] = "OpenX",
        ["casalemedia.com"] = "Index Exchange", ["adsrvr.org"] = "The Trade Desk", ["scorecardresearch.com"] = "Comscore",
        ["hotjar.com"] = "Hotjar", ["hotjar.io"] = "Hotjar", ["segment.com"] = "Twilio Segment", ["segment.io"] = "Twilio Segment",
        ["mixpanel.com"] = "Mixpanel", ["amplitude.com"] = "Amplitude", ["optimizely.com"] = "Optimizely", ["newrelic.com"] = "New Relic",
        ["nr-data.net"] = "New Relic", ["sentry.io"] = "Sentry", ["cloudflare.com"] = "Cloudflare", ["cloudflareinsights.com"] = "Cloudflare",
        ["yandex.ru"] = "Yandex", ["yandex.com"] = "Yandex", ["yandex.net"] = "Yandex", ["mc.yandex.ru"] = "Yandex",
        ["pinterest.com"] = "Pinterest", ["pinimg.com"] = "Pinterest", ["snapchat.com"] = "Snap", ["sc-static.net"] = "Snap",
        ["adobe.com"] = "Adobe", ["demdex.net"] = "Adobe", ["omtrdc.net"] = "Adobe", ["typekit.net"] = "Adobe",
        ["yahoo.com"] = "Yahoo", ["adtech.com"] = "Yahoo", ["quantserve.com"] = "Quantcast", ["quantcount.com"] = "Quantcast",
        ["hubspot.com"] = "HubSpot", ["hs-analytics.net"] = "HubSpot", ["hsforms.com"] = "HubSpot", ["intercom.io"] = "Intercom",
        ["zendesk.com"] = "Zendesk", ["stripe.com"] = "Stripe", ["paypal.com"] = "PayPal", ["recaptcha.net"] = "Google",
        ["jsdelivr.net"] = "jsDelivr", ["unpkg.com"] = "unpkg", ["bootstrapcdn.com"] = "BootstrapCDN", ["fontawesome.com"] = "Font Awesome",
        ["akamaihd.net"] = "Akamai", ["akamaized.net"] = "Akamai", ["fastly.net"] = "Fastly", ["smartadserver.com"] = "Equativ",
        ["adform.net"] = "Adform", ["bidswitch.net"] = "IPONWEB", ["3lift.com"] = "TripleLift", ["sharethrough.com"] = "Sharethrough",
        ["teads.tv"] = "Teads", ["moatads.com"] = "Oracle", ["bluekai.com"] = "Oracle", ["addthis.com"] = "Oracle", ["sharethis.com"] = "ShareThis",
        ["gemius.pl"] = "Gemius", ["gemius.com"] = "Gemius", ["hit.gemius.pl"] = "Gemius", ["onesignal.com"] = "OneSignal",
        ["disqus.com"] = "Disqus", ["vimeo.com"] = "Vimeo", ["vimeocdn.com"] = "Vimeo", ["spotify.com"] = "Spotify", ["scdn.co"] = "Spotify",
    };

    /// <summary>Alan adının şirketi; tabloda yoksa null.</summary>
    public static string? CompanyOf(string? host)
    {
        var reg = Registrable(host);
        return Companies.TryGetValue(reg, out var c) ? c : null;
    }

    /// <summary>İstekleri şirkete (yoksa kayıtlı alan adına) göre toplar, en çok istek atan önce.</summary>
    public static List<(string Name, int Requests, int Blocked, List<string> Domains)> Group(IReadOnlyDictionary<string, (int Total, int Blocked)> byDomain)
    {
        return byDomain
            .GroupBy(kv => CompanyOf(kv.Key) ?? kv.Key)
            .Select(g => (Name: g.Key, Requests: g.Sum(x => x.Value.Total), Blocked: g.Sum(x => x.Value.Blocked), Domains: g.Select(x => x.Key).OrderBy(x => x).ToList()))
            .OrderByDescending(x => x.Requests).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
