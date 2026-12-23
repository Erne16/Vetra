using System.IO;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Bilgisayarda bulunan bir tarayıcı profili. Chromium'da yer imleri JSON, geçmiş ayrı bir SQLite dosyasıdır; Firefox'ta ikisi de places.sqlite içindedir.
/// Dosya yoksa yol null'dır. Yer imi sayısı yalnızca Chromium'da önceden bilinir.
/// </summary>
public sealed record DetectedBrowserProfile(string Browser, string ProfileName, string? BookmarksPath, string? HistoryPath, int? BookmarkCount, bool IsFirefox = false);

/// <summary>
/// Chromium tabanlı tarayıcıların (Chrome, Edge, Brave, Vivaldi, Opera, Opera GX) düz JSON "Bookmarks" dosyalarını
/// ve Firefox'un yer imi ile geçmiş dosyalarını bulur; yalnızca http/https adresleri alır. Şifrelere ve çerezlere dokunmaz.
/// </summary>
public static class BrowserImporter
{
    public const long MaxFileBytes = 64L * 1024 * 1024;

    public static List<BookmarkHtml.Item> ParseChromiumBookmarksJson(string json)
    {
        var items = new List<BookmarkHtml.Item>();
        if (string.IsNullOrWhiteSpace(json)) return items;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("roots", out var roots) || roots.ValueKind != JsonValueKind.Object)
                return items;

            foreach (var root in roots.EnumerateObject())
            {
                if (root.Value.ValueKind != JsonValueKind.Object) continue;
                var topFolder = root.Name switch
                {
                    "bookmark_bar" => null,
                    "other" => Loc.T("Diğer yer imleri"),
                    "synced" => Loc.T("Eşitlenen yer imleri"),
                    _ => null,
                };
                Walk(root.Value, topFolder, isRoot: true, items);
            }
        }
        catch { /* bozuk JSON: güvenli biçimde atlanır */ }
        return items;
    }

    private static void Walk(JsonElement node, string? folder, bool isRoot, List<BookmarkHtml.Item> into)
    {
        if (into.Count >= BookmarkHtml.MaxItems) return;
        var type = node.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        var name = node.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? (n.GetString() ?? "").Trim() : "";

        if (type == "url" &&
            node.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String &&
            u.GetString() is { } rawUrl &&
            Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            into.Add(new BookmarkHtml.Item(folder, name.Length > 0 ? name : uri.AbsoluteUri, uri.AbsoluteUri));
            return;
        }

        if (node.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array)
        {
            var nextFolder = isRoot
                ? folder
                : (string.IsNullOrEmpty(name) ? folder : (string.IsNullOrEmpty(folder) ? name : $"{folder} / {name}"));
            foreach (var child in kids.EnumerateArray())
            {
                if (child.ValueKind == JsonValueKind.Object)
                    Walk(child, nextFolder, isRoot: false, into);
            }
        }
    }

    public static List<DetectedBrowserProfile> DetectProfiles(string? localAppData = null, string? roamingAppData = null)
    {
        var local = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = roamingAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var results = new List<DetectedBrowserProfile>();

        var userDataRoots = new (string Browser, string Root, bool Flat)[]
        {
            ("Google Chrome", Path.Combine(local, "Google", "Chrome", "User Data"), false),
            ("Microsoft Edge", Path.Combine(local, "Microsoft", "Edge", "User Data"), false),
            ("Brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data"), false),
            ("Vivaldi", Path.Combine(local, "Vivaldi", "User Data"), false),
            ("Opera", Path.Combine(roaming, "Opera Software", "Opera Stable"), true),
            ("Opera GX", Path.Combine(roaming, "Opera Software", "Opera GX Stable"), true),
        };

        var profileNames = new[] { "Default", "Profile 1", "Profile 2", "Profile 3", "Profile 4", "Profile 5" };

        foreach (var (browser, root, flat) in userDataRoots)
        {
            if (!Directory.Exists(root)) continue;
            var candidates = flat
                ? new[] { ("Default", root), ("Default", Path.Combine(root, "Default")) }
                : profileNames.Select(p => (p, Path.Combine(root, p))).ToArray();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (profName, folder) in candidates)
            {
                var path = Path.Combine(folder, "Bookmarks");
                if (!seen.Add(path)) continue;
                var count = 0;
                try
                {
                    if (File.Exists(path) && new FileInfo(path).Length <= MaxFileBytes)
                        count = ParseChromiumBookmarksJson(File.ReadAllText(path)).Count;
                }
                catch { }
                var history = Path.Combine(folder, "History");
                var hasHistory = File.Exists(history);
                if (count > 0 || hasHistory)
                    results.Add(new DetectedBrowserProfile(browser, profName, count > 0 ? path : null, hasHistory ? history : null, count));
            }
        }

        var firefox = Path.Combine(roaming, "Mozilla", "Firefox", "Profiles");
        try
        {
            if (Directory.Exists(firefox))
                foreach (var dir in Directory.EnumerateDirectories(firefox))
                {
                    var places = Path.Combine(dir, "places.sqlite");
                    if (!File.Exists(places)) continue;
                    var name = Path.GetFileName(dir); // "ab12cd34.default-release"
                    var dot = name.IndexOf('.');
                    results.Add(new DetectedBrowserProfile("Firefox", dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..] : name, places, places, null, IsFirefox: true));
                }
        }
        catch { }
        return results;
    }

    public static List<BookmarkHtml.Item> ReadBookmarks(DetectedBrowserProfile profile)
    {
        if (profile.BookmarksPath is not { } path) return [];
        return profile.IsFirefox ? ReadFirefoxBookmarks(path) : ParseChromiumBookmarksJson(File.ReadAllText(path));
    }

    private static List<BookmarkHtml.Item> ReadFirefoxBookmarks(string places)
    {
        // type 1 = yer imi, 2 = klasör. Etiketler de "klasör" olarak saklanır; onların altındakiler alınmaz.
        var rows = SqliteReader.Query(places, "SELECT b.id, b.parent, b.type, b.title, b.guid, p.url FROM moz_bookmarks b LEFT JOIN moz_places p ON p.id = b.fk ORDER BY b.parent, b.position", 100_000);
        var folders = rows.Where(r => r[2] == "2").ToDictionary(r => r[0]!, r => (Parent: r[1], Title: (r[3] ?? "").Trim(), Guid: r[4]));
        var items = new List<BookmarkHtml.Item>();
        foreach (var r in rows)
        {
            if (items.Count >= BookmarkHtml.MaxItems) break;
            if (r[2] != "1" || WebUrl(r[5]) is not { } url) continue;
            var parts = new List<string>();
            var skip = false;
            var id = r[1];
            for (var depth = 0; depth < 50 && id is not null && folders.TryGetValue(id, out var f); depth++)
            {
                if (f.Guid == "tags________") { skip = true; break; }
                if (f.Guid is "root________" or "toolbar_____") break; // yer imi çubuğu Vetra'nın köküdür
                parts.Insert(0, f.Guid switch
                {
                    "menu________" or "unfiled_____" => Loc.T("Diğer yer imleri"),
                    "mobile______" => Loc.T("Eşitlenen yer imleri"),
                    _ => f.Title,
                });
                id = f.Parent;
            }
            if (skip) continue;
            var folder = string.Join(" / ", parts.Where(p => p.Length > 0));
            var title = (r[3] ?? "").Trim();
            items.Add(new BookmarkHtml.Item(folder.Length > 0 ? folder : null, title.Length > 0 ? title : url, url));
        }
        return items;
    }

    /// <summary>Profilin son ziyaretleri, en yenisi başta (adres başına bir kayıt).</summary>
    public static List<PageEntry> ReadHistory(DetectedBrowserProfile profile, int max = 5000)
    {
        if (profile.HistoryPath is not { } path) return [];
        var rows = SqliteReader.Query(path, profile.IsFirefox
            ? "SELECT url, title, last_visit_date FROM moz_places WHERE hidden = 0 AND last_visit_date IS NOT NULL ORDER BY last_visit_date DESC"
            : "SELECT url, title, last_visit_time FROM urls WHERE hidden = 0 AND last_visit_time > 0 ORDER BY last_visit_time DESC", max);
        // Chromium 1601'den, Firefox 1970'ten beri geçen mikrosaniyeyi yazar.
        var epoch = profile.IsFirefox ? DateTime.UnixEpoch : new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var items = new List<PageEntry>();
        foreach (var r in rows)
        {
            if (WebUrl(r[0]) is not { } url || !long.TryParse(r[2], out var micros) || micros is <= 0 or > 100_000_000_000_000_000) continue;
            var time = epoch.AddMilliseconds(micros / 1000d);
            if (time > DateTime.UtcNow.AddDays(1)) continue;
            items.Add(new PageEntry { Url = url, Title = string.IsNullOrWhiteSpace(r[1]) ? url : r[1]!.Trim(), Time = time.ToLocalTime() });
        }
        return items;
    }

    private static string? WebUrl(string? text)
        => Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps) ? u.AbsoluteUri : null;

    /// <summary>
    /// Var olan geçmişle içe aktarılanı tarihe göre (en yeni başta) birleştirir. Vetra'da zaten bulunan adres yeniden eklenmez;
    /// <paramref name="max"/> aşılırsa en eskiler düşer. Eklenen kayıt sayısını da döndürür.
    /// </summary>
    public static (List<PageEntry> Items, int Added) MergeHistory(IEnumerable<PageEntry> existing, IEnumerable<PageEntry> imported, int max)
    {
        var own = existing.ToList();
        var seen = own.Select(e => e.Url).ToHashSet(StringComparer.Ordinal);
        var fresh = imported.OrderByDescending(e => e.Time).Where(e => seen.Add(e.Url)).ToHashSet();
        var merged = own.Concat(fresh).OrderByDescending(e => e.Time).Take(max).ToList();
        return (merged, merged.Count(fresh.Contains));
    }
}
