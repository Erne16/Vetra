namespace Vetra;

/// <summary>
/// Hiç liste indirilmemiş olsa bile çalışan küçük başlangıç kuralları (üçüncü taraf reklam/izleyici alan adları).
/// Gerçek koruma için kalkandaki "Şimdi güncelle" ile EasyList / EasyPrivacy indirilir.
/// </summary>
public static class BuiltinRules
{
    public const string Text = """
        ||doubleclick.net^$third-party
        ||googlesyndication.com^$third-party
        ||googleadservices.com^$third-party
        ||google-analytics.com^$third-party
        ||googletagmanager.com^$third-party
        ||googletagservices.com^$third-party
        ||adservice.google.com^$third-party
        ||pagead2.googlesyndication.com^
        ||connect.facebook.net^$third-party
        ||facebook.com/tr^$third-party
        ||analytics.twitter.com^$third-party
        ||ads-twitter.com^$third-party
        ||ads.linkedin.com^$third-party
        ||px.ads.linkedin.com^$third-party
        ||analytics.tiktok.com^$third-party
        ||scorecardresearch.com^$third-party
        ||quantserve.com^$third-party
        ||hotjar.com^$third-party
        ||static.hotjar.com^$third-party
        ||taboola.com^$third-party
        ||outbrain.com^$third-party
        ||criteo.com^$third-party
        ||criteo.net^$third-party
        ||adnxs.com^$third-party
        ||rubiconproject.com^$third-party
        ||pubmatic.com^$third-party
        ||openx.net^$third-party
        ||amazon-adsystem.com^$third-party
        ||adsrvr.org^$third-party
        ||bat.bing.com^$third-party
        ||clarity.ms^$third-party
        ||mixpanel.com^$third-party
        ||segment.io^$third-party
        ||segment.com/analytics.js^$third-party
        ||fullstory.com^$third-party
        ||mouseflow.com^$third-party
        ||yandex.ru/metrika^$third-party
        ||mc.yandex.ru^$third-party
        ||adform.net^$third-party
        ||moatads.com^$third-party
        ||smartadserver.com^$third-party
        ##ins.adsbygoogle
        ##.adsbygoogle
        ###google_ads_frame1
        ##iframe[src*="doubleclick.net"]
        ##iframe[src*="googlesyndication.com"]
        ##[id^="div-gpt-ad"]
        ||accounts.google.com/gsi/iframe/select
        ###credential_picker_container
        ###credential_picker_iframe
        ##iframe[src*="accounts.google.com/gsi/iframe/select"]
        """;
}
