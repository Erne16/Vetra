using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Vetra;

/// <summary>
/// Filtre listelerindeki "site##+js(ad, değer, ...)" kuralları: "reklam engelleyicini kapat" uyarılarını, tıklayınca açılan
/// reklam pencerelerini ve sayfanın kendi içine gömülü reklamları durdurur.
///
/// Güvenlik: listeden yalnızca ad ve değerler okunur; sayfada çalışan kod her zaman Vetra'nın kendi dosyasıdır (Assets/Scriptlets.js).
/// Sayfaya yazılabilecek değerler küçük bir kümeyle sınırlıdır (true, false, 0..32767 ...), bu yüzden kötü niyetli bir liste satırı
/// kod çalıştıramaz ve çereze ya da depolamaya dilediğini yazamaz. Site adı verilmemiş, tanınmayan ya da eksik kurallar atlanır.
/// </summary>
public sealed class ScriptletRules
{
    private const int MaxRules = 5000, MaxLine = 2000;

    /// <summary>Listelerde geçen kısa ve eski adlar.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["set"] = "set-constant",
        ["aopr"] = "abort-on-property-read",
        ["aopw"] = "abort-on-property-write",
        ["acs"] = "abort-current-script", ["acis"] = "abort-current-script", ["abort-current-inline-script"] = "abort-current-script",
        ["aeld"] = "addEventListener-defuser", ["prevent-addEventListener"] = "addEventListener-defuser",
        ["nowoif"] = "no-window-open-if", ["prevent-window-open"] = "no-window-open-if", ["window.open-defuser"] = "no-window-open-if",
        ["nostif"] = "no-setTimeout-if", ["prevent-setTimeout"] = "no-setTimeout-if", ["setTimeout-defuser"] = "no-setTimeout-if",
        ["nosiif"] = "no-setInterval-if", ["prevent-setInterval"] = "no-setInterval-if", ["setInterval-defuser"] = "no-setInterval-if",
        ["nano-stb"] = "adjust-setTimeout", ["nano-setTimeout-booster"] = "adjust-setTimeout",
        ["nano-sib"] = "adjust-setInterval", ["nano-setInterval-booster"] = "adjust-setInterval",
        ["ra"] = "remove-attr", ["rc"] = "remove-class",
        ["no-fetch-if"] = "prevent-fetch", ["prevent-xhr"] = "no-xhr-if",
        ["rmnt"] = "remove-node-text",
        ["cookie-remover"] = "remove-cookie",
        ["prevent-eval-if"] = "noeval-if",
    };

    private static readonly HashSet<string> Constants = new(StringComparer.Ordinal)
    {
        "undefined", "null", "true", "false", "", "''", "[]", "{}", "emptyArr", "emptyObj", "yes", "no", "on", "off",
        "noopFunc", "trueFunc", "falseFunc", "throwFunc", "noopPromiseResolve", "noopPromiseReject",
    };

    private static readonly HashSet<string> StoredValues = new(StringComparer.OrdinalIgnoreCase)
    {
        "", "undefined", "null", "true", "false", "yes", "no", "y", "n", "ok", "on", "off", "accept", "accepted", "reject", "rejected",
        "allow", "allowed", "deny", "denied", "necessary", "required", "close", "closed", "dismiss", "dismissed", "hide", "hidden",
        "enable", "enabled", "disable", "disabled", "done", "seen", "[]", "{}", "''", "emptyArr", "emptyObj",
    };

    /// <summary>Kaldırılması sayfanın güvenliğini zayıflatacak öznitelikler: listede istense de dokunulmaz.</summary>
    private static readonly HashSet<string> ProtectedAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        "integrity", "sandbox", "csp", "nonce", "rel", "referrerpolicy", "crossorigin", "allow", "credentialless",
    };

    private static readonly Regex Chain = new(@"^[\p{L}\p{N}_$][\p{L}\p{N}_$.\-]*$", RegexOptions.CultureInvariant);
    private static readonly Regex Name = new(@"^[\w.\-:%\[\]]{1,120}$", RegexOptions.CultureInvariant);
    private static readonly Regex AttributeList = new(@"^[\w\-:]+(\|[\w\-:]+)*$", RegexOptions.CultureInvariant);
    private static readonly Regex JsonPath = new(@"^[\w$\-\[\]{}*]+(\.[\w$\-\[\]{}*]+)*$", RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string? _source;

    private volatile string _script = "";

    /// <summary>Sayfaya eklenecek hazır betik; uygulanacak kural yoksa boş dize.</summary>
    public string Script => _script;

    /// <summary>Kullanılabilen kural sayısı (son <see cref="Load"/> çağrısında).</summary>
    public int RuleCount { get; private set; }

    /// <summary>Tanınmadığı ya da güvenli sayılmadığı için atlanan kural sayısı.</summary>
    public int SkippedCount { get; private set; }

    /// <summary>Kurallar değişti: açık sekmelerdeki koruma betiği yenilenmelidir. Arka plan iş parçacığından gelebilir.</summary>
    public event Action? Changed;

    public void Load(IEnumerable<string> lines)
    {
        var rules = new List<string[]>();
        var index = new Dictionary<string, int>(StringComparer.Ordinal);      // aynı ad ve değerler tek kural olarak saklanır
        var hosts = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var patterns = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var excluded = new Dictionary<int, List<string>>();
        var exceptions = new List<(string Key, List<string> Hosts)>();
        var skipped = 0;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length < 8 || line.Length > MaxLine || line[0] is '!' or '[') continue;
            var at = line.IndexOf("#+js(", StringComparison.Ordinal);
            if (at < 1 || line[^1] != ')') continue;
            var exception = at >= 2 && line[at - 1] == '@' && line[at - 2] == '#';
            if (!exception && line[at - 1] != '#') continue;

            var args = ParseArgs(line[(at + 5)..^1]);
            if (args.Count > 0 && Aliases.TryGetValue(args[0], out var full)) args[0] = full;
            while (args.Count > 1 && args[^1].Length == 0 && !KeepsEmpty(args)) args.RemoveAt(args.Count - 1);
            if (!ParseHosts(line[..(at - (exception ? 2 : 1))], out var include, out var regexes, out var exclude)) { skipped++; continue; }

            if (exception)
            {
                // "site#@#+js()" bütün kuralları, "site#@#+js(ad, ...)" yalnızca o kuralı o sitede kapatır.
                exceptions.Add((args.Count == 0 || args is [""] ? "" : string.Join('\u0001', args), include));
                continue;
            }
            if ((include.Count == 0 && regexes.Count == 0) || !IsUsable(args)) { skipped++; continue; }

            var key = string.Join('\u0001', args);
            if (!index.TryGetValue(key, out var id))
            {
                if (rules.Count >= MaxRules) { skipped++; continue; }
                id = rules.Count;
                rules.Add(args.ToArray());
                index[key] = id;
            }
            foreach (var h in include) Put(hosts, h, id);
            foreach (var r in regexes) Put(patterns, r, id);
            foreach (var h in exclude) Put(excluded, id, h);
        }

        foreach (var (key, where) in exceptions)
            foreach (var id in key.Length == 0 ? Enumerable.Range(0, rules.Count) : index.TryGetValue(key, out var one) ? [one] : [])
                foreach (var h in where) Put(excluded, id, h);

        var script = "";
        if (rules.Count > 0)
        {
            var data = JsonSerializer.Serialize(new { r = rules, h = hosts, x = patterns, n = excluded }, Compact);
            var any = string.Join('|', patterns.Keys.Select(p => "(?:" + p + ")"));
            // Tek geçişte yerleştirilir: listeden gelen bir metnin içinde yer tutucunun adı geçse de betik bozulmaz.
            script = Regex.Replace(Source(), "__DATA__|__ANY__", m => JsonSerializer.Serialize(m.Value == "__DATA__" ? data : any, Compact));
        }
        RuleCount = rules.Count;
        SkippedCount = skipped;
        if (script == _script) return;
        _script = script;
        Changed?.Invoke();
    }

    private static void Put<TKey, T>(Dictionary<TKey, List<T>> map, TKey key, T item) where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new List<T>();
        if (!list.Contains(item)) list.Add(item);
    }

    private static string Source()
    {
        if (_source is not null) return _source;
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Scriptlets.js")!;
        using var r = new StreamReader(s);
        return _source = r.ReadToEnd();
    }

    // ------------------------------------------------------------------ Ayrıştırma

    /// <summary>
    /// Değerler virgülle ayrılır; "\," virgülün kendisidir. Tamamı '...', "..." ya da `...` içinde olan değerin tırnakları atılır.
    /// </summary>
    internal static List<string> ParseArgs(string body)
    {
        var args = new List<string>();
        if (body.Trim().Length == 0) return args;
        var i = 0;
        while (true)
        {
            while (i < body.Length && body[i] == ' ') i++;
            if (i < body.Length && body[i] is '\'' or '"' or '`' && TryQuoted(body, i, out var quoted, out var next))
            {
                args.Add(quoted);
                if (next >= body.Length) return args;
                i = next + 1;
                continue;
            }
            var sb = new StringBuilder();
            for (; i < body.Length && body[i] != ','; i++)
            {
                if (body[i] == '\\' && i + 1 < body.Length)
                {
                    if (body[i + 1] != ',') sb.Append('\\');
                    i++;
                }
                sb.Append(body[i]);
            }
            args.Add(sb.ToString().Trim());
            if (i >= body.Length) return args;
            i++;
        }
    }

    /// <summary>Tırnakla başlayan değer: kapanan tırnağın hemen ardından virgül ya da son gelmiyorsa tırnaklı sayılmaz.</summary>
    private static bool TryQuoted(string body, int start, out string value, out int next)
    {
        value = "";
        next = 0;
        var quote = body[start];
        var sb = new StringBuilder();
        var i = start + 1;
        for (; i < body.Length && body[i] != quote; i++)
        {
            if (body[i] == '\\' && i + 1 < body.Length)
            {
                if (body[i + 1] != quote) sb.Append('\\');
                i++;
            }
            sb.Append(body[i]);
        }
        if (i >= body.Length) return false;
        for (i++; i < body.Length && body[i] == ' '; i++) { }
        if (i < body.Length && body[i] != ',') return false;
        value = sb.ToString();
        next = i;
        return true;
    }

    /// <summary>"a.com,b.*,~c.a.com,/düzenli ifade/" biçimindeki site listesini ayırır; bozuksa false.</summary>
    private static bool ParseHosts(string part, out List<string> include, out List<string> regexes, out List<string> exclude)
    {
        include = new();
        regexes = new();
        exclude = new();
        var i = 0;
        while (i < part.Length)
        {
            if (part[i] == '/')
            {
                var end = i + 1;
                while (end < part.Length && !(part[end] == '/' && part[end - 1] != '\\' && (end + 1 == part.Length || part[end + 1] == ','))) end++;
                if (end >= part.Length) return false;
                // Listeler "|" yerine "\|" yazar; site adında dik çizgi olamayacağı için anlamı hep "ya da"dır.
                var pattern = part[(i + 1)..end].Replace("\\|", "|");
                if (pattern.Length is 0 or > 200) return false;
                // .NET'in kabul edip JavaScript'in etmediği gruplar ("(?i)", adlandırılmış grup...) bütün kuralları durdururdu.
                if (Regex.IsMatch(Regex.Replace(pattern, @"\\.|\[(?:\\.|[^\]\\])*\]", ""), @"\(\?(?![:=!]|<[=!])")) return false;
                try { _ = new Regex(pattern, RegexOptions.ECMAScript); } catch (ArgumentException) { return false; }
                regexes.Add(pattern);
                i = end + 2;
                continue;
            }
            var comma = part.IndexOf(',', i);
            if (comma < 0) comma = part.Length;
            var host = part[i..comma].Trim().ToLower(CultureInfo.InvariantCulture);
            i = comma + 1;
            var negated = host.StartsWith('~');
            if (negated) host = host[1..];
            if (host.Length is 0 or > 253) return false;
            var plain = host.EndsWith(".*", StringComparison.Ordinal) ? host[..^2] : host;
            if (plain.Length == 0 || plain.Any(c => !(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '-' or '_'))) return false;
            (negated ? exclude : include).Add(host);
        }
        return true;
    }

    // ------------------------------------------------------------------ Denetim

    /// <summary>Sondaki boş değerin anlamı olan kurallar ("boş metin yap").</summary>
    private static bool KeepsEmpty(List<string> a) => a.Count == 3 && a[0] is "set-constant" or "set-cookie" or "set-local-storage-item" or "set-session-storage-item";

    private static bool IsNumber(string s) => s.Length is > 0 and <= 5 && s.All(char.IsAsciiDigit) && int.Parse(s, CultureInfo.InvariantCulture) <= 32767;

    private static bool IsUsable(List<string> a)
    {
        if (a.Count == 0 || a.Any(x => x.Length > 600)) return false;
        string Arg(int i) => i < a.Count ? a[i] : "";
        bool Delay(string s) => s is "" or "*" || s.TrimStart('!') is { Length: > 0 and <= 7 } d && d.All(char.IsAsciiDigit);
        switch (a[0])
        {
            case "set-constant":
                return a.Count is 3 && Chain.IsMatch(a[1]) && (Constants.Contains(a[2]) || IsNumber(a[2]));
            case "abort-on-property-read":
            case "abort-on-property-write":
                return a.Count == 2 && Chain.IsMatch(a[1]);
            case "abort-current-script":
                return a.Count is >= 2 and <= 4 && Chain.IsMatch(a[1]);
            case "addEventListener-defuser":
                return a.Count is 2 or 3; // ikisi de boşsa ParseArgs'tan sonra Count 1 kalır: bütün dinleyicileri susturmaz
            case "no-window-open-if":
                return a.Count <= 4;
            case "no-setTimeout-if":
            case "no-setInterval-if":
                return a.Count is 2 or 3 && Delay(Arg(2));
            case "adjust-setTimeout":
            case "adjust-setInterval":
                return a.Count is >= 2 and <= 4 && a[1].Length > 0 && Delay(Arg(2)) &&
                       (Arg(3).Length == 0 || double.TryParse(Arg(3), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var boost) && boost is >= 0.001 and <= 50);
            case "remove-attr":
                return a.Count is >= 2 and <= 4 && AttributeList.IsMatch(a[1]) && !a[1].Split('|').Any(ProtectedAttributes.Contains);
            case "remove-class":
                return a.Count is >= 2 and <= 4 && AttributeList.IsMatch(a[1]);
            case "set-attr":
                return a.Count == 4 && a[1].Length > 0 && Name.IsMatch(a[2]) && !a[2].StartsWith("on", StringComparison.OrdinalIgnoreCase) &&
                       !ProtectedAttributes.Contains(a[2]) && (a[3] is "true" or "false" || IsNumber(a[3]));
            case "prevent-fetch":
            case "no-xhr-if":
                return a.Count is 2 or 3 && a[1].Length > 0;
            case "remove-node-text":
                return a.Count == 3 && Name.IsMatch(a[1]) && a[2].Length > 0;
            case "set-cookie":
            case "set-cookie-reload":
                return a.Count >= 3 && Name.IsMatch(a[1]) && (StoredValues.Contains(a[2]) || IsNumber(a[2])) && Arg(3) is "" or "/" &&
                       (a.Count <= 4 || a.Count == 6 && a[4] == "reload" && a[5] == "1");
            case "remove-cookie":
                return a.Count == 2 && a[1].Length > 0;
            case "set-local-storage-item":
            case "set-session-storage-item":
                return a.Count == 3 && a[1].Length > 0 && (a[2] == "$remove$" || StoredValues.Contains(a[2]) || IsNumber(a[2]));
            case "json-prune":
                return a.Count is 2 or 3 && a[1].Length > 0 && a.Skip(1).SelectMany(p => p.Split(' ', StringSplitOptions.RemoveEmptyEntries)).All(p => JsonPath.IsMatch(p));
            case "noeval-if":
                return a.Count == 2 && a[1].Length > 0;
            default:
                return false;
        }
    }
}
