using System.Net;
using System.Text.RegularExpressions;

namespace Vetra;

/// <summary>
/// Adres çubuğuna yazılan metni ya bir adrese ya da arama sorgusuna çevirir.
/// Arama şablonu tek bir yerde durur; ileride ayarlardan değiştirilebilir.
/// </summary>
public static class Omnibox
{
    // {0} yerine URL-kodlanmış sorgu gelir. Ayarlardaki arama motoruna göre uygulama değiştirir.
    public static string SearchTemplate { get; set; } = "https://www.google.com/search?q={0}";

    /// <summary>"yt kedi", "gh vetra" gibi kısayollar: ilk kelime sitenin kısaltması, gerisi o sitenin içinde aranır.</summary>
    public static readonly IReadOnlyDictionary<string, string> SearchShortcuts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["yt"] = "https://www.youtube.com/results?search_query={0}",
        ["gh"] = "https://github.com/search?q={0}",
        ["w"] = "https://tr.wikipedia.org/w/index.php?search={0}",
        ["so"] = "https://stackoverflow.com/search?q={0}",
        ["maps"] = "https://www.google.com/maps/search/{0}",
    };

    private static readonly Regex TldPattern = new(@"^[a-z]{2,24}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Kullanıcının kendi yazdığı ya da yapıştırdığı metin: "C:\Belgeler\not.pdf" gibi bir yol dosyayı açar, gerisi <see cref="Resolve"/> gibidir.
    /// Sayfadan gelen metin için kullanılmaz. Ağ yolları (\\bilgisayar\…) açılmaz: Windows oraya kendiliğinden oturum bilgisi gönderir.
    /// </summary>
    public static string? ResolveTyped(string? input) => LocalFile(input) ?? Resolve(input);

    public static string? LocalFile(string? input)
    {
        var s = (input ?? "").Trim().Trim('"').Trim();
        var isUri = s.StartsWith("file:///", StringComparison.OrdinalIgnoreCase);
        if (!isUri && !(s.Length >= 3 && char.IsAsciiLetter(s[0]) && s[1] == ':' && s[2] is '\\' or '/')) return null;
        if (!Uri.TryCreate(isUri ? s : "file:///" + Uri.EscapeDataString(s.Replace('\\', '/')).Replace("%2F", "/").Replace("%3A", ":"), UriKind.Absolute, out var uri)) return null;
        return uri.IsFile && !uri.IsUnc && uri.Host.Length == 0 ? uri.AbsoluteUri : null;
    }

    public static string? Resolve(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        input = input.Trim();

        // Tam adres: yalnızca http/https kabul edilir (javascript:, file: vb. arama sayılır).
        if (Uri.TryCreate(input, UriKind.Absolute, out var abs) &&
            (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps) &&
            !string.IsNullOrEmpty(abs.Host))
        {
            return abs.AbsoluteUri;
        }

        var space = input.IndexOf(' ');
        if (space > 0 && space < input.Length - 1 && SearchShortcuts.TryGetValue(input[..space], out var shortcut) && input[(space + 1)..].Trim() is { Length: > 0 } rest)
            return shortcut.Replace("{0}", Uri.EscapeDataString(rest));

        if (LooksLikeHost(input))
        {
            // Yerel geliştirme sunucuları ve IP adresleri genelde HTTPS sunmaz; diğerleri HTTPS ile açılır.
            return (IsLocalHost(input) ? "http://" : "https://") + input;
        }

        return SearchTemplate.Replace("{0}", Uri.EscapeDataString(input));
    }

    private static bool IsLocalHost(string input)
    {
        if (!Uri.TryCreate("http://" + input, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host;
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
               IPAddress.TryParse(host.Trim('[', ']'), out _);
    }

    /// <summary>
    /// Girdi bir site adresine benziyor mu (ör. "github.com", "sirket.local/panel", "192.168.1.1:8080")? Öneri için arama
    /// motoruna gönderilmemesi gereken girdileri ayıklamakta kullanılır: yazılan adresler motora sızmasın.
    /// </summary>
    public static bool IsAddressLike(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        input = input.Trim();
        if (input.Contains("://", StringComparison.Ordinal) || LocalFile(input) is not null || input.TrimStart('"').StartsWith(@"\\")) return true;
        // "yol/dosya" biçimi ve host:port da adrestir.
        var firstPart = input.Split('/', '?', '#')[0];
        return LooksLikeHost(firstPart) || (input.Contains('/') && !input.Any(char.IsWhiteSpace) && LooksLikeHost(firstPart));
    }

    private static bool LooksLikeHost(string input)
    {
        if (input.Any(char.IsWhiteSpace)) return false;
        if (!Uri.TryCreate("https://" + input, UriKind.Absolute, out var uri)) return false;

        var host = uri.Host;
        if (string.IsNullOrEmpty(host)) return false;
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (IPAddress.TryParse(host.Trim('[', ']'), out _)) return true;

        var labels = host.Split('.');
        return labels.Length >= 2 && labels.All(l => l.Length > 0) && TldPattern.IsMatch(labels[^1]);
    }
}
