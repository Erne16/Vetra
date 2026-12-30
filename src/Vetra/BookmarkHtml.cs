using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Vetra;

/// <summary>
/// Chrome / Edge / Brave / Firefox "yer imlerini dışa aktar" HTML dosyasının (Netscape biçimi) okunması ve yazılması.
/// Saf mantık: dosya ya da arayüz kullanmaz, bu yüzden birim testlidir. Yalnızca http/https adresleri alınır
/// (javascript:, place:, file: gibi adresler atlanır). İç içe klasörler "A / B" biçiminde tek ada düzleştirilir.
/// </summary>
public static class BookmarkHtml
{
    /// <param name="Added">Eklendiği an; yalnızca eşitlemede bilinir.</param>
    public sealed record Item(string? Folder, string Title, string Url, DateTime? Added = null);

    public const int MaxItems = 20000;

    // Üst düzey "çubuk" klasörleri bizde kök (yer imleri çubuğu) demektir.
    private static readonly HashSet<string> RootNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Bookmarks bar", "Bookmarks Toolbar", "Favorites bar", "Favorites Bar", "Yer imleri çubuğu", "Yer İmleri Çubuğu",
        Loc.T("Favoriler çubuğu"), "Favoriler Çubuğu", "Yer İşaretleri Araç Çubuğu", "Yer imleri araç çubuğu",
    };

    private static readonly Regex Tokens = new(
        @"<h3[^>]*>(?<folder>.*?)</h3>|(?<open><dl[^>]*>)|(?<close></dl\s*>)|<a\s(?<attrs>[^>]*)>(?<title>.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex Href = new(@"\bhref\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)')", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<Item> Parse(string html)
    {
        var result = new List<Item>();
        if (string.IsNullOrWhiteSpace(html)) return result;
        if (html.Length > 64 * 1024 * 1024) return result;

        var stack = new List<string>();
        string? pending = null;
        foreach (Match m in Tokens.Matches(html))
        {
            if (m.Groups["folder"].Success)
            {
                pending = Clean(m.Groups["folder"].Value);
            }
            else if (m.Groups["open"].Success)
            {
                stack.Add(pending ?? "");
                pending = null;
            }
            else if (m.Groups["close"].Success)
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
            }
            else
            {
                var hrefMatch = Href.Match(m.Groups["attrs"].Value);
                if (!hrefMatch.Success) continue;
                var url = WebUtility.HtmlDecode(hrefMatch.Groups["v"].Value).Trim();
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https") || string.IsNullOrEmpty(uri.Host)) continue;

                var title = Clean(m.Groups["title"].Value);
                var parts = stack.Where(s => s.Length > 0).ToList();
                if (parts.Count > 0 && RootNames.Contains(parts[0])) parts.RemoveAt(0);
                var folder = parts.Count == 0 ? null : string.Join(" / ", parts);
                if (folder is { Length: > 80 }) folder = folder[..80];

                result.Add(new Item(folder, title.Length > 0 ? title : url, uri.AbsoluteUri));
                if (result.Count >= MaxItems) break;
            }
        }
        return result;
    }

    private static string Clean(string raw)
        => WebUtility.HtmlDecode(Regex.Replace(raw, "<[^>]+>", "")).Trim();

    /// <summary>Netscape biçiminde HTML üretir (tüm tarayıcılar içe aktarabilir). Kök girdiler en üstte, klasörler ardından.</summary>
    public static string Write(IEnumerable<PageEntry> entries)
    {
        var list = entries.ToList();
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE NETSCAPE-Bookmark-file-1>");
        sb.AppendLine("<!-- Bu dosya Vetra tarafından yazıldı. -->");
        sb.AppendLine("<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">");
        sb.AppendLine("<TITLE>Bookmarks</TITLE>");
        sb.AppendLine("<H1>Bookmarks</H1>");
        sb.AppendLine("<DL><p>");

        void Line(PageEntry e, string indent)
        {
            var ts = new DateTimeOffset(e.Time).ToUnixTimeSeconds();
            sb.AppendLine($"{indent}<DT><A HREF=\"{WebUtility.HtmlEncode(e.Url)}\" ADD_DATE=\"{ts}\">{WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(e.Title) ? e.Url : e.Title)}</A>");
        }

        foreach (var e in list.Where(x => string.IsNullOrEmpty(x.Folder))) Line(e, "    ");
        foreach (var group in list.Where(x => !string.IsNullOrEmpty(x.Folder)).GroupBy(x => x.Folder!, StringComparer.OrdinalIgnoreCase))
        {
            sb.AppendLine($"    <DT><H3>{WebUtility.HtmlEncode(group.Key)}</H3>");
            sb.AppendLine("    <DL><p>");
            foreach (var e in group) Line(e, "        ");
            sb.AppendLine("    </DL><p>");
        }
        sb.AppendLine("</DL><p>");
        return sb.ToString();
    }
}
