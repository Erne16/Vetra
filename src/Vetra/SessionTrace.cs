namespace Vetra;

/// <summary>
/// "Google hesabım neden kapandı?" sorusunun yanıtı: Google oturum çerezlerinin ne zaman ve neden kaybolduğunu tek satırla anlatır.
/// Yalnızca çerez adları, saatler ve silen adres yazılır; çerezlerin değeri ve adresin sorgu bölümü hiçbir yere yazılmaz.
/// Satırlar yerel "cookies.log" dosyasına gider; "çerezleri şifreli sakla" kapalıyken iz tutulmaz (bkz. <see cref="CookieKeeper"/>).
/// </summary>
public sealed class SessionTrace
{
    /// <summary>Oturumun kendisi: bu yoksa hesap kapalıdır.</summary>
    private const string Main = "google.com SID";

    private static readonly HashSet<string> Names = new(StringComparer.Ordinal)
    {
        "SID", "HSID", "SSID", "APISID", "SAPISID", "LSID", "__Host-1PLSID", "__Host-3PLSID", "__Secure-1PSID", "__Secure-3PSID",
        "__Secure-1PAPISID", "__Secure-3PAPISID", "__Secure-1PSIDTS", "__Secure-3PSIDTS",
    };

    private sealed record Seen(int Value, double? Expires);

    private readonly object _gate = new();
    private Dictionary<string, Seen>? _last;
    private bool _first = true;
    private readonly Dictionary<string, (DateTimeOffset At, string Where)> _removedBy = new(StringComparer.Ordinal);
    private (DateTimeOffset At, string Name)? _refused;
    private DateTimeOffset? _renewed, _userDeleted;

    // Aynı ad iki alanda da olabilir; biri diğerini gizlemesin.
    private static string Key(string domain, string name) => domain.TrimStart('.') + " " + name;
    private static bool IsRotating(string key) => key.EndsWith("SIDTS", StringComparison.Ordinal);
    private static string Clock(DateTimeOffset t) => t.LocalDateTime.ToString("dd.MM HH:mm:ss");

    public static bool Watches(string? domain, string? name)
        => name is not null && domain?.TrimStart('.') is "google.com" or "accounts.google.com" && Names.Contains(name!);

    /// <summary>Bir yanıt, izlenen çerezi süresi geçmiş olarak yazdı: silen Google'ın kendisidir. Motorun iş parçacığından çağrılır.</summary>
    public void RemovedBySite(string domain, string name, string? url, DateTimeOffset now)
    {
        lock (_gate) _removedBy[Key(domain, name)] = (now, Where(url));
    }

    /// <summary>Yalnızca hesap sayfasının yolu yazılır; diğer adreslerin yolunda belge kimliği gibi özel bilgiler olabilir.</summary>
    private static string Where(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "?";
        if (u.Host != "accounts.google.com") return u.Host;
        var path = string.Join('/', u.AbsolutePath.Split('/').Take(6).Select(p => p.Length > 24 || p.Contains('@') || p.Contains('%') || p.Contains('.') ? "…" : p));
        return u.Host + path;
    }

    /// <summary>Vetra izlenen çerezi üçüncü taraf sayıp almadı (başka sitelere gömülü Google çerçevelerinde olağandır).</summary>
    public void RefusedByShield(string name, DateTimeOffset now) { lock (_gate) _refused = (now, name); }

    /// <summary>Kullanıcı ana profilde çerez siliyor: birazdan görülecek kayıp bundandır.</summary>
    public void UserDeleting(DateTimeOffset now) { lock (_gate) _userDeleted = now; }

    /// <summary>Kasadan geri konacak çerezler: motor birini almazsa ilk karşılaştırmada görünür.</summary>
    public void Restoring(IEnumerable<StoredCookie> cookies) { lock (_gate) if (_first) _last = Pick(cookies); }

    /// <summary>Kasa kapandı: sonraki açılış baştan başlar.</summary>
    public void Reset()
    {
        lock (_gate) { _last = null; _first = true; _removedBy.Clear(); _refused = null; _renewed = _userDeleted = null; }
    }

    private static Dictionary<string, Seen> Pick(IEnumerable<StoredCookie> cookies)
    {
        var found = new Dictionary<string, Seen>(StringComparer.Ordinal);
        foreach (var c in cookies)
            if (Watches(c.Domain, c.Name)) found[Key(c.Domain, c.Name)] = new(c.Value.GetHashCode(StringComparison.Ordinal), c.Expires);
        return found;
    }

    /// <summary>Çerezlerin şu anki halini öncekiyle karşılaştırır; anlatmaya değer bir değişiklik yoksa null.</summary>
    public string? Update(IEnumerable<StoredCookie> cookies, DateTimeOffset now)
    {
        var current = Pick(cookies);
        lock (_gate)
        {
            // Silinip hemen yeniden konmuş çerezin eski kaydı, sonraki bir kaybı yanlış açıklamasın.
            foreach (var k in _removedBy.Where(kv => current.ContainsKey(kv.Key) && now - kv.Value.At > TimeSpan.FromSeconds(10)).Select(kv => kv.Key).ToList()) _removedBy.Remove(k);
            var before = _last ?? new(StringComparer.Ordinal);
            var first = _first;
            _last = current;
            _first = false;

            if (!first && current.Any(kv => IsRotating(kv.Key) && (!before.TryGetValue(kv.Key, out var old) || old.Value != kv.Value.Value))) _renewed = now;

            var lost = before.Keys.Where(k => !current.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (lost.Count == 0)
            {
                if (first) return current.Count == 0 ? null : "Google oturumu: " + State(current, now);
                return !before.ContainsKey(Main) && current.ContainsKey(Main) ? "Google oturumu: giriş yapıldı, " + State(current, now) : null;
            }

            var reasons = lost.GroupBy(k => Reason(k, before[k], first, now)).Select(g => $"{string.Join(", ", g.Select(Short))}: {g.Key}");
            var line = $"Google oturumu: {(before.ContainsKey(Main) && !current.ContainsKey(Main) ? "KAPANDI" : "çerez kayboldu")}; {string.Join("; ", reasons)}; " +
                       $"son yenileme {(_renewed is { } r ? Clock(r) : "yok")}" + (_refused is { } f ? $"; kalkanın son almadığı {f.Name} {Clock(f.At)}" : "");
            foreach (var k in lost) _removedBy.Remove(k);
            return line;
        }
    }

    private static string Short(string key) => key.StartsWith("google.com ", StringComparison.Ordinal) ? key["google.com ".Length..] : key;

    private string Reason(string key, Seen seen, bool restoring, DateTimeOffset now)
    {
        if (_removedBy.TryGetValue(key, out var by)) return $"Google sildi ({Clock(by.At)} {by.Where})";
        if (_userDeleted is { } at && now - at < TimeSpan.FromMinutes(2)) return "kullanıcı çerez silerken kayboldu";
        if (seen.Expires is { } e && e <= now.ToUnixTimeSeconds()) return "süresi doldu, yenilenmedi";
        return restoring ? "açılışta geri konamadı" : "süresi dolmadan silindi, silen bilinmiyor";
    }

    /// <summary>"açık, 12 çerez, yenilenen anahtar 10 dk": kısa ömür, Google'ın sık yenileme beklediğini gösterir.</summary>
    private static string State(Dictionary<string, Seen> current, DateTimeOffset now)
    {
        var rotating = current.Where(kv => IsRotating(kv.Key) && kv.Value.Expires is not null).Select(kv => kv.Value.Expires!.Value - now.ToUnixTimeSeconds()).ToList();
        return $"{(current.ContainsKey(Main) ? "açık" : "kapalı")}, {current.Count} çerez, yenilenen anahtar {(rotating.Count == 0 ? "yok" : Span(rotating.Min()))}";
    }

    private static string Span(double seconds) => seconds < 7200 ? $"{Math.Max(0, seconds) / 60:0} dk" : seconds < 172800 ? $"{seconds / 3600:0} saat" : $"{seconds / 86400:0} gün";
}
