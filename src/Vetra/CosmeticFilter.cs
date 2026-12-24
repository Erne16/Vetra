using System.Text;

namespace Vetra;

/// <summary>
/// Kozmetik filtreleme: EasyList'in "##seçici" kurallarını okur ve bir site için, engellenen reklamların
/// bıraktığı boş kutuları gizleyen bir CSS üretir.
///
/// Desteklenen: genel (##sel) ve siteye özel (alan,alan2##sel) gizleme, ~alan hariç tutma, "alan.*" (tüm TLD),
/// #@# istisnaları. Atlanan (yanlış gizleme riskine girmemek için): uBlock/ABP genişletilmiş kurallar
/// (#?#, #$#, #%#, +js(), :has-text, :xpath, :-abp-... gibi tarayıcının bilmediği sözde sınıflar).
///
/// Güvenlik: seçiciler CSS'e gömülür; bu yüzden { } ; &lt; url( gibi her şey ve dengesiz tırnak/parantez içeren
/// seçici tümden reddedilir (aksi halde tek kötü satır, sonrasındaki tüm kuralları bozabilir ya da CSS enjekte edebilir).
/// </summary>
public sealed class CosmeticFilter
{
    private sealed class Rule
    {
        public string Selector = "";
        public string[] Include = Array.Empty<string>();
        public string[] Exclude = Array.Empty<string>();
    }

    private sealed class Snapshot
    {
        public List<string> Generic = new();                          // alan koşulu olmayan seçiciler
        public HashSet<string> GenericSet = new(StringComparer.Ordinal);
        public string GenericCss = "";                                // Generic'in hazır CSS'i
        public List<Rule> GenericWithExcludes = new();                // "~a.com##sel": yalnızca hariç tutma olanlar
        public Dictionary<string, List<Rule>> ByDomain = new();       // dahil edilen alan -> kurallar
        public List<(string Prefix, Rule Rule)> Entity = new();       // "google.*" biçimi
        // #@# istisnaları da hide kuralları gibi dahil/hariç alan listesi taşır (~alan, alan.* desteklenir).
        public Dictionary<string, List<Rule>> ExceptionsByDomain = new();
        public List<(string Prefix, Rule Rule)> EntityExceptions = new();
        public List<Rule> GlobalExceptions = new();                   // dahil alan yok (yalnızca ~hariç olabilir)
        public int RuleCount;
        public int Skipped;
    }

    // Load başka bir iş parçacığında çalışır; yayımlanan snapshot'ın diğer iş parçacıklarında görünmesi için volatile.
    private volatile Snapshot _snap = new();

    /// <summary>Okunan (geçerli) kozmetik kural sayısı.</summary>
    public int RuleCount => _snap.RuleCount;

    /// <summary>Okunamayıp atlanan kozmetik kural sayısı (son Load çağrısında).</summary>
    public int SkippedCount => _snap.Skipped;

    private const int MaxSelectorLength = 1000;

    private static readonly HashSet<string> SecondLevel = new(StringComparer.Ordinal)
    {
        "co", "com", "org", "net", "gov", "edu", "ac", "or", "ne", "go", "gen", "web", "biz", "info", "k12", "av", "bel", "tel", "name", "pol", "dr",
    };

    private static readonly HashSet<string> AllowedPseudos = new(StringComparer.Ordinal)
    {
        "not", "is", "where", "has", "first-child", "last-child", "nth-child", "nth-last-child",
        "nth-of-type", "nth-last-of-type", "first-of-type", "last-of-type", "only-child", "only-of-type",
        "empty", "root",
    };

    public void Load(IEnumerable<string> lines)
    {
        var snap = new Snapshot();
        var genericSeen = new HashSet<string>(StringComparer.Ordinal);
        var specificSeen = new HashSet<string>(StringComparer.Ordinal);
        var skipped = 0;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length < 3 || line[0] == '!' || line[0] == '[') continue;

            var op = FindOperator(line, out var opIndex, out var opLength);
            if (op == Op.None) continue;
            if (op == Op.Unsupported) { skipped++; continue; }

            var domainPart = line[..opIndex];
            var selector = line[(opIndex + opLength)..].Trim();
            if (!IsSafeSelector(selector)) { skipped++; continue; }
            if (!TryParseDomains(domainPart, out var include, out var exclude)) { skipped++; continue; }

            if (op == Op.Exception)
            {
                var exception = new Rule { Selector = selector, Include = include, Exclude = exclude };
                if (include.Length == 0) snap.GlobalExceptions.Add(exception);
                else
                    foreach (var d in include)
                    {
                        if (d.EndsWith(".*", StringComparison.Ordinal))
                        {
                            snap.EntityExceptions.Add((d[..^2], exception));
                        }
                        else
                        {
                            if (!snap.ExceptionsByDomain.TryGetValue(d, out var exList)) snap.ExceptionsByDomain[d] = exList = new List<Rule>();
                            exList.Add(exception);
                        }
                    }
                continue;
            }

            if (include.Length == 0)
            {
                if (exclude.Length == 0)
                {
                    if (genericSeen.Add(selector)) { snap.Generic.Add(selector); snap.GenericSet.Add(selector); snap.RuleCount++; }
                }
                else
                {
                    snap.GenericWithExcludes.Add(new Rule { Selector = selector, Exclude = exclude });
                    snap.RuleCount++;
                }
                continue;
            }

            var rule = new Rule { Selector = selector, Include = include, Exclude = exclude };
            foreach (var d in include)
            {
                if (d.EndsWith(".*", StringComparison.Ordinal))
                {
                    snap.Entity.Add((d[..^2], rule));
                }
                else
                {
                    if (!snap.ByDomain.TryGetValue(d, out var list)) snap.ByDomain[d] = list = new List<Rule>();
                    list.Add(rule);
                }
            }
            if (specificSeen.Add(SpecificKey(include, selector))) snap.RuleCount++;
        }

        snap.GenericCss = ToCss(snap.Generic);
        snap.Skipped = skipped;
        _snap = snap;
    }

    private static string SpecificKey(string[] include, string selector) => string.Join(',', include) + "##" + selector;

    /// <summary>Bu ana bilgisayar için gizleme CSS'i; uygulanacak kural yoksa boş dize.</summary>
    /// <param name="generic">false: yalnızca bu siteye özel kurallar (bkz. <see cref="FilterEngine.SkipsGenericHiding"/>).</param>
    public string BuildCss(string host, bool generic = true)
    {
        if (string.IsNullOrEmpty(host)) return "";
        var s = _snap;
        host = host.ToLowerInvariant();

        var suffixes = HostSuffixes(host);

        // Bu siteye özel istisnalar (#@#)
        HashSet<string>? exceptions = null;
        void AddException(Rule r)
        {
            if (ExcludesHost(r, host)) return; // "alan,~alt.alan#@#sel": hariç tutulan sitede istisna geçerli değil
            (exceptions ??= new HashSet<string>(StringComparer.Ordinal)).Add(r.Selector);
        }
        foreach (var suf in suffixes)
            if (s.ExceptionsByDomain.TryGetValue(suf, out var exList))
                foreach (var r in exList) AddException(r);
        foreach (var (prefix, r) in s.EntityExceptions)
            if (EntityMatches(prefix, host)) AddException(r);
        foreach (var r in s.GlobalExceptions) AddException(r);

        // Siteye özel kurallar
        var specific = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        void Add(Rule r)
        {
            if (ExcludesHost(r, host)) return;
            if (exceptions is not null && exceptions.Contains(r.Selector)) return;
            if (generic && s.GenericSet.Contains(r.Selector)) return; // genel kurallarda zaten var
            if (seen.Add(r.Selector)) specific.Add(r.Selector);
        }
        foreach (var suf in suffixes)
            if (s.ByDomain.TryGetValue(suf, out var list))
                foreach (var r in list) Add(r);
        foreach (var (prefix, r) in s.Entity)
            if (EntityMatches(prefix, host)) Add(r);

        if (!generic) return ToCss(specific);

        // Genel kurallar
        var extraGeneric = new List<string>();
        foreach (var r in s.GenericWithExcludes)
            if (!ExcludesHost(r, host) && (exceptions is null || !exceptions.Contains(r.Selector)))
                extraGeneric.Add(r.Selector);

        string genericCss;
        if (exceptions is null) genericCss = s.GenericCss; // hazır, önbellekteki CSS
        else genericCss = ToCss(s.Generic.Where(sel => !exceptions.Contains(sel)));

        // Siteye özel ek kural yoksa hazır dizenin kendisi döner (aynı nesne): çağıran tarafta önbelleğe alınabilir
        // ve her gezinmede yarım megabaytlık kopya üretilmez.
        if (specific.Count == 0 && extraGeneric.Count == 0) return genericCss;

        var sb = new StringBuilder(genericCss.Length + 1024);
        sb.Append(genericCss);
        sb.Append(ToCss(extraGeneric));
        sb.Append(ToCss(specific));
        return sb.ToString();
    }

    // ------------------------------------------------------------------ Ayrıştırma yardımcıları

    private enum Op { None, Hide, Exception, Unsupported }

    /// <summary>Satırdaki "##" / "#@#" işlecini bulur; genişletilmiş işleçleri Unsupported sayar.</summary>
    private static Op FindOperator(string line, out int index, out int length)
    {
        index = -1; length = 0;
        var first = line.IndexOf('#');
        if (first < 0) return Op.None;

        // Alan listesi '#' içeremez; ilk '#' işlecin başıdır.
        var rest = line.AsSpan(first);
        if (rest.StartsWith("##", StringComparison.Ordinal))
        {
            index = first; length = 2;
            return Op.Hide;
        }
        if (rest.StartsWith("#@#", StringComparison.Ordinal))
        {
            index = first; length = 3;
            return Op.Exception;
        }
        // #?#, #$#, #%#, #@?#, #@$#, #@%# ... : bilinen ama desteklenmeyen kozmetik işleçler
        if (rest.Length >= 3 && (rest[1] is '?' or '$' or '%' || (rest[1] == '@' && rest.Length >= 4 && rest[2] is '?' or '$' or '%')))
            return Op.Unsupported;
        return Op.None; // '#' başka bir amaçla geçiyor (ağ kuralı olabilir)
    }

    private static bool TryParseDomains(string part, out string[] include, out string[] exclude)
    {
        include = Array.Empty<string>();
        exclude = Array.Empty<string>();
        part = part.Trim();
        if (part.Length == 0) return true;

        var inc = new List<string>();
        var exc = new List<string>();
        foreach (var raw in part.Split(','))
        {
            var d = raw.Trim().ToLowerInvariant();
            if (d.Length == 0) return false;
            var negated = d[0] == '~';
            if (negated) d = d[1..];
            if (d.Length == 0 || d.Length > 253) return false;
            foreach (var c in d)
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c is '.' or '-' or '*' or '_')) return false;
            if (d.Contains('*') && !(d.EndsWith(".*", StringComparison.Ordinal) && d.IndexOf('*') == d.Length - 1)) return false;
            (negated ? exc : inc).Add(d);
        }
        include = inc.ToArray();
        exclude = exc.ToArray();
        return true;
    }

    /// <summary>
    /// Seçici CSS'e olduğu gibi gömüleceği için sıkı doğrulanır: yasak karakterler, dengesiz tırnak/parantez ve
    /// tarayıcının tanımadığı sözde sınıflar (uBO/ABP uzantıları) reddedilir.
    /// </summary>
    public static bool IsSafeSelector(string s)
    {
        if (s.Length == 0 || s.Length > MaxSelectorLength) return false;
        if (s[0] is '+' or '>' or '~' or ',' or '@') return false;

        foreach (var c in s)
        {
            if (c is '{' or '}' or '<') return false; // ';' tırnak içinde zararsızdır, aşağıda tırnak dışında reddedilir
            if (c < ' ') return false; // satir sonu, NUL ve diger denetim karakterleri
            if (char.IsControl(c)) return false;
            // Satir/paragraf ayiricilari (U+2028, U+2029) kontrol karakteri sayilmaz; ayrica elenir.
            if (char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator) return false;
        }
        var lower = s.ToLowerInvariant();
        if (lower.Contains("url(") || lower.Contains("expression(") || lower.Contains("@import") ||
            lower.Contains("image-set(") || lower.Contains("-moz-binding") || lower.Contains("/*") || lower.Contains("*/"))
            return false;

        // Tırnak, [ ] ve ( ) dengesi + sözde sınıf adları
        var stack = new Stack<char>();
        char quote = '\0';
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\\')
            {
                if (i + 1 >= s.Length) return false; // sonda yalnız ters eğik çizgi
                i++;                                  // kaçışlı karakteri atla
                continue;
            }
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                continue;
            }
            switch (c)
            {
                case ';': return false; // tırnak dışındaki ';' bildirimi bitirir: reddet
                case '"': case '\'': quote = c; break;
                case '[': stack.Push('['); break;
                case '(': stack.Push('('); break;
                case ']':
                    if (stack.Count == 0 || stack.Pop() != '[') return false;
                    break;
                case ')':
                    if (stack.Count == 0 || stack.Pop() != '(') return false;
                    break;
                case ':':
                    // Öznitelik değeri [..] içindeki ':' sorun değil; yalnızca sözde sınıfları denetle.
                    if (stack.Count > 0 && stack.Peek() == '[') break;
                    if (i + 1 < s.Length && s[i + 1] == ':') return false; // ::sözde-öğe gizleme için anlamsız
                    var j = i + 1;
                    while (j < s.Length && (char.IsLetterOrDigit(s[j]) || s[j] == '-')) j++;
                    if (j == i + 1) return false;
                    if (!AllowedPseudos.Contains(s[(i + 1)..j].ToLowerInvariant())) return false;
                    break;
            }
        }
        return quote == '\0' && stack.Count == 0;
    }

    // ------------------------------------------------------------------ Alan eşleştirme

    private static List<string> HostSuffixes(string host)
    {
        var list = new List<string>();
        var i = 0;
        while (true)
        {
            list.Add(host[i..]);
            var dot = host.IndexOf('.', i);
            if (dot < 0 || dot == host.Length - 1) break;
            i = dot + 1;
        }
        return list;
    }

    private static bool ExcludesHost(Rule r, string host)
    {
        foreach (var d in r.Exclude)
            if (host == d || host.EndsWith("." + d, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>"google.*": host "google.<tld>" ya da "x.google.<tld>" (tld 1-2 etiket) ise eşleşir.</summary>
    private static bool EntityMatches(string prefix, string host)
    {
        var labels = host.Split('.');
        var prefixLabels = prefix.Split('.');
        for (var start = 0; start + prefixLabels.Length < labels.Length; start++)
        {
            var ok = true;
            for (var k = 0; k < prefixLabels.Length; k++)
                if (labels[start + k] != prefixLabels[k]) { ok = false; break; }
            if (!ok) continue;
            var tldStart = start + prefixLabels.Length;
            var tldLabels = labels.Length - tldStart;
            // TLD tek etiket (com) ya da bilinen ikinci düzey + ülke kodu (co.uk, com.tr) olmalı;
            // "google.example.com" gibi alanlar "google.*" ile eşleşmemeli.
            if (tldLabels == 1) return true;
            if (tldLabels == 2 && SecondLevel.Contains(labels[tldStart])) return true;
        }
        return false;
    }

    private static string ToCss(IEnumerable<string> selectors)
    {
        var sb = new StringBuilder();
        foreach (var sel in selectors)
        {
            sb.Append(sel);
            sb.Append("{display:none!important}\n"); // her kural ayrı: biri geçersizse yalnızca o düşer
        }
        return sb.ToString();
    }
}
