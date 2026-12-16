using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Vetra;

/// <summary>Kasadaki şifrelerin sağlığı: aynı şifrenin tekrar kullanımı, zayıf şifreler ve (isteğe bağlı) bilinen sızıntılar.</summary>
public static class PasswordHealth
{
    public sealed record Report(int Total, List<List<VaultEntry>> Reused, List<VaultEntry> Weak);

    private static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase)
    {
        "123456", "1234567", "12345678", "123456789", "1234567890", "111111", "000000", "123123", "654321", "112233", "121212",
        "password", "password1", "passw0rd", "qwerty", "qwerty123", "qwertyuiop", "abc123", "admin", "admin123", "welcome", "letmein",
        "iloveyou", "monkey", "dragon", "football", "master", "login", "sifre", "şifre", "sifre123", "parola", "parola123",
        "galatasaray", "fenerbahce", "besiktas", "trabzonspor", "ankara06", "istanbul34",
    };

    public static Report Analyze(IEnumerable<VaultEntry> entries)
    {
        var list = entries.Where(e => !string.IsNullOrEmpty(e.Password)).ToList();
        var reused = list.GroupBy(e => e.Password, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList();
        var weak = list.Where(e => IsWeak(e.Password, e.Username)).ToList();
        return new Report(list.Count, reused, weak);
    }

    public static bool IsWeak(string password, string? username = null)
    {
        if (password.Length < 8) return true;
        if (Common.Contains(password)) return true;
        if (!string.IsNullOrEmpty(username) && password.Equals(username, StringComparison.OrdinalIgnoreCase)) return true;
        if (password.Distinct().Count() <= 3) return true;                   // "aaaaaaaa", "12121212"
        var classes = (password.Any(char.IsLower) ? 1 : 0) + (password.Any(char.IsUpper) ? 1 : 0) + (password.Any(char.IsDigit) ? 1 : 0) + (password.Any(c => !char.IsLetterOrDigit(c)) ? 1 : 0);
        return password.Length < 12 && classes < 2;                          // kısa ve tek türden: yalnızca harf ya da yalnızca rakam
    }

    public static string Sha1Hex(string password)
        => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(password)));

    /// <summary>"SONEK:SAYI" satırlarından verilen sonekin sızıntı sayısı (yoksa 0).</summary>
    public static int ParseRange(string body, string suffix)
    {
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            if (!line.AsSpan(0, colon).Equals(suffix, StringComparison.OrdinalIgnoreCase)) continue;
            return int.TryParse(line.AsSpan(colon + 1), out var n) ? n : 0;
        }
        return 0;
    }

    /// <summary>
    /// HaveIBeenPwned "k-anonimlik": her şifrenin SHA-1 özetinin yalnızca ilk 5 karakteri sunucuya gider, şifrenin kendisi ve geri
    /// kalanı gitmez; eşleşme bu bilgisayarda yapılır. Yalnızca kullanıcı isteyince çalışır ve ağ günlüğüne yazılır.
    /// </summary>
    public static async Task<Dictionary<string, int>> CheckBreachedAsync(IEnumerable<VaultEntry> entries, Func<string, Task<string>>? fetch = null, CancellationToken ct = default)
    {
        var result = new Dictionary<string, int>();
        var byHash = entries.Where(e => !string.IsNullOrEmpty(e.Password)).GroupBy(e => Sha1Hex(e.Password)).ToList();
        HttpClient? http = null;
        try
        {
            if (fetch is null)
            {
                http = AppNet.CreateClient("Sızan şifre kontrolü (yalnızca özetin ilk 5 karakteri)", userInitiated: true, TimeSpan.FromSeconds(15));
                http.DefaultRequestHeaders.Add("Add-Padding", "true");
                fetch = prefix => http.GetStringAsync("https://api.pwnedpasswords.com/range/" + prefix, ct);
            }
            foreach (var prefixGroup in byHash.GroupBy(g => g.Key[..5]))
            {
                ct.ThrowIfCancellationRequested();
                var body = await fetch(prefixGroup.Key);
                foreach (var g in prefixGroup)
                {
                    var count = ParseRange(body, g.Key[5..]);
                    if (count > 0) foreach (var e in g) result[e.Id] = count;
                }
            }
        }
        finally { http?.Dispose(); }
        return result;
    }
}
