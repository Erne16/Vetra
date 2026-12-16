using System.Net;

namespace Vetra;

/// <summary>
/// Yerel önbellekli oltalama (phishing) ve zararlı alan adı listesi.
/// Gezdiğiniz adresleri dışarıya göndermez; yalnızca yerel liste üzerinden alan adını denetler.
/// </summary>
public sealed class PhishingShield
{
    public const string BuiltinTestHost = "phishing-test.vetra.invalid";

    private volatile HashSet<string> _domains = new(StringComparer.OrdinalIgnoreCase) { BuiltinTestHost };

    public int Count => _domains.Count;

    public void Load(IEnumerable<string> lines)
    {
        var next = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { BuiltinTestHost };
        foreach (var raw in lines)
        {
            var host = ParseLine(raw);
            if (host is not null) next.Add(host);
        }
        _domains = next;
    }

    /// <summary>Alan adını ya da üst alan adlarını yerel listede arar (alt alan adlarını da kapsar).</summary>
    public bool IsDangerous(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var cur = host.Trim().Trim('.');
        if (cur.Length == 0 || IPAddress.TryParse(cur, out _)) return false;
        var set = _domains;
        while (true)
        {
            if (set.Contains(cur)) return true;
            var dot = cur.IndexOf('.');
            if (dot < 0) break;
            var parent = cur[(dot + 1)..];
            if (!parent.Contains('.')) break; // tek etiketli TLD'yi eşleştirme
            cur = parent;
        }
        return false;
    }

    internal static string? ParseLine(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();
        if (s[0] is '#' or '!' or ';') return null;

        // Adblock biçimi: ||alan.ornek^
        if (s.StartsWith("||", StringComparison.Ordinal))
        {
            s = s[2..];
            var end = s.IndexOfAny(new[] { '^', '/', '$', ' ', '\t' });
            if (end >= 0) s = s[..end];
        }
        else
        {
            // Hosts biçimi: "0.0.0.0 alan.ornek" veya "127.0.0.1 alan.ornek"
            var hash = s.IndexOf('#');
            if (hash >= 0) s = s[..hash].Trim();
            var parts = s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && (parts[0] is "0.0.0.0" or "127.0.0.1" or "::1")) s = parts[1];
            else if (parts.Length == 1) s = parts[0];
            else return null;
        }

        s = s.Trim().TrimStart('*').Trim('.');
        if (s.Length < 4 || s.Length > 253) return null;
        if (!s.Contains('.') || s.IndexOfAny(new[] { '/', '\\', ' ', '\t', ':', '?', '@' }) >= 0) return null;
        if (IPAddress.TryParse(s, out _)) return null;
        if (s is "localhost" or "localhost.localdomain") return null;
        return s.ToLowerInvariant();
    }
}
