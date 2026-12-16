using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vetra;

/// <summary>Siteye özel kullanıcı betiği (.user.js mantığı): eşleşen adreslerde sayfa yüklendiğinde çalışır.</summary>
public sealed class UserScriptItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string MatchPattern { get; set; } = "*";
    public string Code { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

/// <summary>Kullanıcı betikleri yalnızca seçili profil klasöründeki userscripts.json içinde saklanır.</summary>
public static class UserScriptStore
{
    private const string FileName = "userscripts.json";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static List<UserScriptItem> Load(string? folder = null)
    {
        var path = Path.Combine(folder ?? AppData.Folder, FileName);
        try
        {
            if (!File.Exists(path)) return new List<UserScriptItem>();
            return JsonSerializer.Deserialize<List<UserScriptItem>>(File.ReadAllText(path)) ?? new List<UserScriptItem>();
        }
        catch
        {
            return new List<UserScriptItem>();
        }
    }

    public static void Save(IEnumerable<UserScriptItem> items, string? folder = null)
    {
        try
        {
            var dir = folder ?? AppData.Folder;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, FileName);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(items.ToList(), JsonOptions));
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }

    public static bool Matches(string? pattern, string? url)
    {
        if (string.IsNullOrWhiteSpace(pattern) || string.IsNullOrWhiteSpace(url)) return false;
        pattern = pattern.Trim();
        if (pattern == "*") return true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        // "example.com" veya "*.example.com" biçimi: alan adı / alt alan adı eşleşmesi
        if (!pattern.Contains("://", StringComparison.Ordinal) && !pattern.Contains('/'))
        {
            var host = uri.Host;
            if (pattern.StartsWith("*.", StringComparison.Ordinal))
            {
                var root = pattern[2..];
                return root.Length > 0 && (host.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                                           host.EndsWith("." + root, StringComparison.OrdinalIgnoreCase));
            }
            if (!pattern.Contains('*'))
            {
                return host.Equals(pattern, StringComparison.OrdinalIgnoreCase) ||
                       host.EndsWith("." + pattern, StringComparison.OrdinalIgnoreCase);
            }
            return WildcardMatch(pattern, host);
        }

        return WildcardMatch(pattern, uri.AbsoluteUri);
    }

    private static bool WildcardMatch(string pattern, string input)
    {
        if (pattern.Length > 200) return false;
        try
        {
            var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
            return Regex.IsMatch(input, regex, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(50));
        }
        catch
        {
            return false;
        }
    }

    public static IReadOnlyList<UserScriptItem> ForUrl(string url, string? folder = null)
        => Load(folder).Where(s => s.Enabled && !string.IsNullOrWhiteSpace(s.Code) && Matches(s.MatchPattern, url)).ToList();
}
