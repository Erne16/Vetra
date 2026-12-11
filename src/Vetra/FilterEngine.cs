using System.Net;

namespace Vetra;

[Flags]
public enum ResType
{
    None = 0,
    Document = 1,
    Subdocument = 2,
    Stylesheet = 4,
    Image = 8,
    Media = 16,
    Font = 32,
    Script = 64,
    XmlHttpRequest = 128,
    Ping = 256,
    WebSocket = 512,
    Other = 1024,
    Object = 2048,
}

/// <summary>
/// Adblock Plus söz diziminin yaygın alt kümesini işleyen istek filtresi.
/// Desteklenen: ||alan^, |başlangıç, bitiş|, *, ^, @@ istisnaları, $third-party/$~third-party,
/// kaynak türleri ($script, $image ...) ve $domain=. Kozmetik (##) ve regex kuralları atlanır.
/// </summary>
public sealed class FilterEngine
{
    private sealed class Rule
    {
        public string Pattern = "";
        public bool StartAnchor, EndAnchor, DomainAnchor;
        public int ThirdParty; // 0: fark etmez, 1: yalnızca üçüncü taraf, -1: yalnızca birinci taraf
        public ResType Include, Exclude;
        public string[]? DomainsInc, DomainsExc;
    }

    private sealed class RuleSet
    {
        public readonly Dictionary<string, List<Rule>> ByDomain = new();
        public readonly Dictionary<string, List<Rule>> ByToken = new();
        public readonly List<Rule> Loose = new();
        public int Count;

        public void Add(Rule r)
        {
            Count++;
            if (r.DomainAnchor)
            {
                var key = LiteralDomain(r.Pattern);
                if (key is not null)
                {
                    Bucket(ByDomain, key).Add(r);
                    return;
                }
            }
            var token = BestToken(r);
            if (token is not null) Bucket(ByToken, token).Add(r);
            else Loose.Add(r);
        }

        private static List<Rule> Bucket(Dictionary<string, List<Rule>> d, string key)
        {
            if (!d.TryGetValue(key, out var list)) d[key] = list = new List<Rule>();
            return list;
        }

        public bool Match(string url, int hostStart, int hostEnd, bool third, string pageHost, ResType type)
        {
            // 1) Alan çapalı kurallar: ana bilgisayarın her etiket sonekini ara.
            for (var i = hostStart; i < hostEnd; i++)
            {
                if (i != hostStart && url[i - 1] != '.') continue;
                if (ByDomain.TryGetValue(url.Substring(i, hostEnd - i), out var list))
                {
                    foreach (var r in list)
                        if (OptionsMatch(r, third, pageHost, type) && MatchHere(r.Pattern, 0, url, i, r.EndAnchor))
                            return true;
                }
            }

            // 2) Belirteç dizinli kurallar.
            var pos = 0;
            while (pos < url.Length)
            {
                while (pos < url.Length && !IsAlnum(url[pos])) pos++;
                var start = pos;
                while (pos < url.Length && IsAlnum(url[pos])) pos++;
                if (pos - start < 3) continue;
                if (ByToken.TryGetValue(url.Substring(start, pos - start), out var list))
                {
                    foreach (var r in list)
                        if (OptionsMatch(r, third, pageHost, type) && MatchRule(r, url, hostStart, hostEnd))
                            return true;
                }
            }

            // 3) Belirteci olmayan kurallar (az sayıda).
            foreach (var r in Loose)
                if (OptionsMatch(r, third, pageHost, type) && MatchRule(r, url, hostStart, hostEnd))
                    return true;

            return false;
        }
    }

    private RuleSet _block = new();
    private RuleSet _allow = new();

    public int RuleCount => _block.Count + _allow.Count;

    /// <summary>Verilen satırlardan yeni bir kural kümesi kurar ve bir anda devreye alır.</summary>
    public void Load(IEnumerable<string> lines)
    {
        var block = new RuleSet();
        var allow = new RuleSet();
        foreach (var line in lines)
        {
            var rule = Parse(line, out var exception);
            if (rule is null) continue;
            (exception ? allow : block).Add(rule);
        }
        _block = block;
        _allow = allow;
    }

    public bool ShouldBlock(string requestUrl, string pageHost, ResType type)
    {
        var url = requestUrl.ToLowerInvariant();
        var schemeEnd = url.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd < 0) return false;
        var scheme = url[..schemeEnd];
        if (scheme is not ("http" or "https" or "ws" or "wss")) return false;

        var hostStart = schemeEnd + 3;
        var hostEnd = hostStart;
        while (hostEnd < url.Length && url[hostEnd] is not ('/' or '?' or '#' or ':')) hostEnd++;
        if (hostEnd == hostStart) return false;

        var reqHost = url[hostStart..hostEnd];
        var third = IsThirdParty(reqHost, pageHost);
        var block = _block;
        var allow = _allow;

        if (!block.Match(url, hostStart, hostEnd, third, pageHost, type)) return false;
        return !allow.Match(url, hostStart, hostEnd, third, pageHost, type);
    }

    // ------------------------------------------------------------------ Ayrıştırma

    private static Rule? Parse(string line, out bool exception)
    {
        exception = false;
        line = line.Trim();
        if (line.Length < 3 || line[0] == '!' || line[0] == '[') return null;
        if (line.Contains("##") || line.Contains("#@#") || line.Contains("#?#") || line.Contains("#$#") || line.Contains("#%#"))
            return null;

        if (line.StartsWith("@@", StringComparison.Ordinal))
        {
            exception = true;
            line = line[2..];
        }

        var rule = new Rule();
        var dollar = line.LastIndexOf('$');
        if (dollar >= 0 && !(line.StartsWith('/') && line.EndsWith('/')))
        {
            if (!ParseOptions(line[(dollar + 1)..], rule)) return null;
            line = line[..dollar];
        }

        if (line.Length > 2 && line[0] == '/' && line[^1] == '/') return null; // regex kuralı

        line = line.ToLowerInvariant();
        if (line.StartsWith("||", StringComparison.Ordinal)) { rule.DomainAnchor = true; line = line[2..]; }
        else if (line.StartsWith('|')) { rule.StartAnchor = true; line = line[1..]; }
        if (line.EndsWith('|')) { rule.EndAnchor = true; line = line[..^1]; }

        if (line.Length == 0) return null;
        rule.Pattern = line;
        return rule;
    }

    private static bool ParseOptions(string options, Rule rule)
    {
        foreach (var raw in options.Split(','))
        {
            var opt = raw.Trim().ToLowerInvariant();
            if (opt.Length == 0) continue;
            var negated = opt[0] == '~';
            var name = negated ? opt[1..] : opt;

            if (name.StartsWith("domain=", StringComparison.Ordinal))
            {
                var inc = new List<string>();
                var exc = new List<string>();
                foreach (var d in name[7..].Split('|'))
                {
                    if (d.StartsWith('~')) exc.Add(d[1..]); else if (d.Length > 0) inc.Add(d);
                }
                if (inc.Count > 0) rule.DomainsInc = inc.ToArray();
                if (exc.Count > 0) rule.DomainsExc = exc.ToArray();
                continue;
            }

            switch (name)
            {
                case "third-party": case "3p": rule.ThirdParty = negated ? -1 : 1; continue;
                case "first-party": case "1p": rule.ThirdParty = negated ? 1 : -1; continue;
                case "important": case "match-case": continue;
            }

            var type = name switch
            {
                "script" => ResType.Script,
                "image" => ResType.Image,
                "stylesheet" => ResType.Stylesheet,
                "xmlhttprequest" or "xhr" => ResType.XmlHttpRequest,
                "subdocument" or "frame" => ResType.Subdocument,
                "font" => ResType.Font,
                "media" => ResType.Media,
                "object" => ResType.Object,
                "ping" => ResType.Ping,
                "websocket" => ResType.WebSocket,
                "other" => ResType.Other,
                _ => ResType.None,
            };
            if (type != ResType.None)
            {
                if (negated) rule.Exclude |= type; else rule.Include |= type;
                continue;
            }

            // Tanınmayan ya da desteklenmeyen seçenek (csp, redirect, removeparam, popup, document ...):
            // yanlış engelleme riskine girmemek için kuralın tamamını atla.
            return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ Eşleştirme

    private static bool OptionsMatch(Rule r, bool third, string pageHost, ResType type)
    {
        if (r.ThirdParty == 1 && !third) return false;
        if (r.ThirdParty == -1 && third) return false;
        if (r.Include != ResType.None && (r.Include & type) == 0) return false;
        if (r.Exclude != ResType.None && (r.Exclude & type) != 0) return false;
        if (r.DomainsInc is not null && !r.DomainsInc.Any(d => HostMatches(pageHost, d))) return false;
        if (r.DomainsExc is not null && r.DomainsExc.Any(d => HostMatches(pageHost, d))) return false;
        return true;
    }

    private static bool HostMatches(string host, string domain)
        => host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
           host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);

    private static bool MatchRule(Rule r, string url, int hostStart, int hostEnd)
    {
        if (r.DomainAnchor)
        {
            for (var i = hostStart; i < hostEnd; i++)
            {
                if (i != hostStart && url[i - 1] != '.') continue;
                if (MatchHere(r.Pattern, 0, url, i, r.EndAnchor)) return true;
            }
            return false;
        }
        if (r.StartAnchor) return MatchHere(r.Pattern, 0, url, 0, r.EndAnchor);

        for (var i = 0; i <= url.Length; i++)
            if (MatchHere(r.Pattern, 0, url, i, r.EndAnchor)) return true;
        return false;
    }

    /// <summary>
    /// * herhangi bir dizi, ^ ayırıcı (harf/rakam/_-.% dışı) ya da adres sonu.
    /// Doğrusal (özyinelemesiz): son yıldıza dönerek geri izler. Eskiden her * için ayrı özyineleme vardı ve çok yıldızlı
    /// desenler uzun adreslerde üstel/çok terimli sürede çalışabiliyordu; sonuçlar birebir aynıdır, en kötü süre O(n·m).
    /// </summary>
    internal static bool MatchHere(string p, int pi, string s, int si, bool endAnchor)
    {
        int starPi = -1, starSi = 0; // en son görülen * ve onun şu ana kadar yuttuğu konum
        while (true)
        {
            var failed = false;
            while (pi < p.Length)
            {
                var c = p[pi];
                if (c == '*')
                {
                    while (pi < p.Length && p[pi] == '*') pi++;
                    if (pi == p.Length) return true; // sondaki * her şeyi (adres sonu dahil) yutar
                    starPi = pi;
                    starSi = si;
                    continue;
                }
                if (c == '^')
                {
                    if (si == s.Length) { pi++; continue; }          // adres sonu da ayırıcıdır (karakter tüketmez)
                    if (IsSeparator(s[si])) { si++; pi++; continue; }
                    failed = true;
                    break;
                }
                if (si < s.Length && s[si] == c) { si++; pi++; continue; }
                failed = true;
                break;
            }
            if (!failed && (!endAnchor || si == s.Length)) return true;

            // Uymadı: son * bir karakter daha yutsun ve desenin geri kalanını oradan yeniden dene.
            if (starPi < 0) return false;
            starSi++;
            if (starSi > s.Length) return false;
            pi = starPi;
            si = starSi;
        }
    }

    private static bool IsAlnum(char c) => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
    private static bool IsSeparator(char c) => !(IsAlnum(c) || (c >= 'A' && c <= 'Z') || c is '_' or '-' or '.' or '%');

    // ------------------------------------------------------------------ Dizin yardımcıları

    private static string? LiteralDomain(string pattern)
    {
        var end = 0;
        while (end < pattern.Length && (IsAlnum(pattern[end]) || pattern[end] is '.' or '-')) end++;
        if (end == 0) return null;
        var key = pattern[..end];
        if (!key.Contains('.') || key.EndsWith('.') || key.StartsWith('.')) return null;
        // Etiket sınırı bozulmasın: alan adının ardından * ya da harf/rakam gelmemeli.
        if (end < pattern.Length && pattern[end] == '*') return null;
        return key;
    }

    private static string? BestToken(Rule r)
    {
        var p = r.Pattern;
        string? best = null;
        var i = 0;
        while (i < p.Length)
        {
            if (!IsAlnum(p[i])) { i++; continue; }
            var start = i;
            while (i < p.Length && IsAlnum(p[i])) i++;
            var len = i - start;
            if (len < 3) continue;

            var leftOk = start == 0 ? (r.StartAnchor || r.DomainAnchor) : p[start - 1] != '*';
            var rightOk = i == p.Length ? r.EndAnchor : p[i] != '*';
            if (!leftOk || !rightOk) continue;

            if (best is null || len > best.Length) best = p.Substring(start, len);
        }
        return best;
    }

    // ------------------------------------------------------------------ Üçüncü taraf

    private static readonly HashSet<string> SecondLevel = new(StringComparer.Ordinal)
    {
        "co", "com", "org", "net", "gov", "edu", "ac", "gen", "web", "biz", "info", "k12", "av", "bel", "tel", "name", "pol", "dr",
    };

    /// <summary>Basit "kayıtlı alan adı" tahmini (tam Public Suffix List değil).</summary>
    public static string RegistrableDomain(string host)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out _)) return host;
        var labels = host.Split('.');
        if (labels.Length <= 2) return host;
        var take = labels[^1].Length == 2 && SecondLevel.Contains(labels[^2]) ? 3 : 2;
        return string.Join('.', labels[^take..]);
    }

    public static bool IsThirdParty(string requestHost, string pageHost)
        => !string.Equals(RegistrableDomain(requestHost), RegistrableDomain(pageHost), StringComparison.OrdinalIgnoreCase);
}
