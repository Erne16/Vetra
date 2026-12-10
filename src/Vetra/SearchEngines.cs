namespace Vetra;

/// <summary>Seçilebilir arama motorları. Şablondaki {0} yerine kodlanmış sorgu gelir.</summary>
public static class SearchEngines
{
    public static readonly (string Key, string Name, string Template)[] All =
    {
        ("google", "Google", "https://www.google.com/search?q={0}"),
        ("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q={0}"),
        ("bing", "Bing", "https://www.bing.com/search?q={0}"),
        ("startpage", "Startpage", "https://www.startpage.com/do/search?q={0}"),
        ("custom", "Özel adres", ""),
    };

    public static string TemplateFor(Prefs prefs)
    {
        if (prefs.SearchEngine == "custom" && IsValidCustom(prefs.CustomSearchTemplate))
            return prefs.CustomSearchTemplate;
        foreach (var e in All)
            if (e.Key == prefs.SearchEngine && e.Template.Length > 0) return e.Template;
        return All[0].Template;
    }

    public static string NameFor(Prefs prefs)
    {
        if (prefs.SearchEngine == "custom" && IsValidCustom(prefs.CustomSearchTemplate))
            return Uri.TryCreate(prefs.CustomSearchTemplate.Replace("{0}", "x"), UriKind.Absolute, out var u) ? u.Host : "özel arama";
        foreach (var e in All)
            if (e.Key == prefs.SearchEngine && e.Template.Length > 0) return e.Name;
        return All[0].Name;
    }

    /// <summary>Özel şablon http(s) olmalı ve {0} içermeli.</summary>
    public static bool IsValidCustom(string? template)
        => !string.IsNullOrWhiteSpace(template) &&
           template.Contains("{0}") &&
           Uri.TryCreate(template.Replace("{0}", "x"), UriKind.Absolute, out var u) &&
           (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) &&
           !string.IsNullOrEmpty(u.Host);
}
