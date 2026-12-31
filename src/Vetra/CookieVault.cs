using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vetra;

/// <summary>Diske şifreli yazılan tek bir çerez.</summary>
public sealed class StoredCookie
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public string Domain { get; set; } = "";
    public string Path { get; set; } = "/";
    /// <summary>Unix saniyesi; null ise oturum çerezi.</summary>
    public double? Expires { get; set; }
    public bool HttpOnly { get; set; }
    public bool Secure { get; set; }
    /// <summary>"None", "Lax", "Strict" ya da "Unspecified" (site belirtmemiş).</summary>
    public string SameSite { get; set; } = "Lax";

    /// <summary>Sitenin verdiği öncelik (-1 düşük, 0 orta, 1 yüksek): Chromium yer açarken düşük öncelikliyi önce siler.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Priority { get; set; }

    /// <summary>Değerin en son ne zaman değiştiği (Unix milisaniyesi). Eski dosyalarda yoktur (null).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Created { get; set; }

    /// <summary>Cihaza bağlı oturumun çerezi: kapanışta profilden silinmez, motor yeniler. Profilde duruyorsa oradaki değer geçerlidir.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Kept { get; set; }
}

/// <summary>Çerez dosyasını okuma sonucu: "yok" ile "bozuk" ile "anahtar yanlış" farklı şeylerdir ve farklı davranılır.</summary>
public enum CookieLoadStatus
{
    /// <summary>Dosya okundu ve çözüldü.</summary>
    Ok,
    /// <summary>Dosya yok: korunacak bir şey yok, yenisi yazılabilir.</summary>
    Missing,
    /// <summary>Dosya var ama biçimi bozuk (yarım yazılmış, kesilmiş, geçersiz JSON).</summary>
    Corrupt,
    /// <summary>Anahtar yanlış ya da dosya kurcalanmış (şifre çözülemedi / doğrulama etiketi tutmadı).</summary>
    WrongKey,
    /// <summary>Dosya okunamadı (başka süreç kullanıyor, erişim yok): hiçbir şey yapılmaz, tekrar denenir.</summary>
    Unreadable,
}

/// <summary>
/// Okuma sonucu. <paramref name="SavedAt"/>: kaydın alındığı an (Unix ms; bunu yazmayan eski sürümlerin dosyasında dosya tarihi).
/// <paramref name="Closed"/>: Vetra düzgün kapanırken yazılan son kayıt; ondan sonra profil boşaltılmıştır.
/// </summary>
public sealed record CookieLoadResult(CookieLoadStatus Status, List<StoredCookie>? Cookies, long? SavedAt = null, bool Closed = false);

/// <summary>Açılışta çerezlerle ne yapılacağı: neyin geri yükleneceği, sonra kaydetmeye izin var mı ve kullanıcıya söylenecek not.</summary>
public sealed record CookieRestorePlan(bool AllowSave, List<StoredCookie> ToRestore, string? Notice, long? SavedAt = null, bool Closed = false);

/// <summary>Kasadaki kayıt ile profilde kalan çerezlerin birleştirilmiş hali: profile yazılacaklar, silinecekler, profilde daha yeni olduğu için korunanlar.</summary>
public sealed record CookieMerge(List<StoredCookie> ToSet, List<StoredCookie> ToDelete, int KeptNewer);

/// <summary>
/// Çerezleri kasanın alt anahtarıyla AES-256-GCM kullanarak şifreli bir dosyada saklar. Dosya çalınırsa
/// ana parola olmadan açılamaz; kurcalanırsa (ya da yanlış anahtarla) açma başarısız olur.
/// Kayıt dayanıklıdır: önce geçici dosyaya yazılıp diske zorlanır, sonra yerine taşınır; geçerli önceki sürüm
/// <c>.bak</c> olarak saklanır. Okuma "yok / bozuk / yanlış anahtar" ayrımını yapar ki geçerli bir dosya yanlışlıkla ezilmesin.
/// </summary>
public static class CookieVault
{
    public const string KeyPurpose = "cookies-v1";
    private const string FormatName = "vetra-cookies";
    private const int FormatVersion = 1;
    private const int NonceSize = 12, TagSize = 16;
    private const long MaxFileBytes = 64L * 1024 * 1024;

    // Zamanlayıcı, çıkış kaydı ve anahtar döndürme göçü aynı dosyaya yazabilir: yazmalar sıraya girer.
    private static readonly object WriteGate = new();

    private sealed class FileModel
    {
        public string Format { get; set; } = FormatName;
        public int Version { get; set; } = FormatVersion;
        public string Nonce { get; set; } = "";
        public string Ciphertext { get; set; } = "";
        public string Tag { get; set; } = "";

        // Yalnızca "hangi kayıt daha yeni" sorusu için; gizli bilgi değildir. Eski sürümler bu alanları yok sayar.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public long? SavedAt { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Closed { get; set; }
    }

    private static byte[] Aad() => Encoding.UTF8.GetBytes($"{FormatName}|{FormatVersion}");

    /// <summary>Çerezleri şifreleyip dosyaya dayanıklı biçimde yazar; yazmadan önce geçerli mevcut dosyayı <c>.bak</c> olarak saklar.</summary>
    /// <param name="savedAt">Çerezlerin motordan okunmaya başlandığı an (Unix ms).</param>
    /// <param name="closed">Düzgün kapanışın son kaydı mı (ardından profil boşaltılır)?</param>
    public static void Save(string path, byte[] key, IReadOnlyList<StoredCookie> cookies, long? savedAt = null, bool closed = false)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(cookies);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize)) aes.Encrypt(nonce, plain, cipher, tag, Aad());
        CryptographicOperations.ZeroMemory(plain);

        var json = JsonSerializer.SerializeToUtf8Bytes(new FileModel
        {
            Nonce = Convert.ToBase64String(nonce),
            Ciphertext = Convert.ToBase64String(cipher),
            Tag = Convert.ToBase64String(tag),
            SavedAt = savedAt,
            Closed = closed,
        });

        lock (WriteGate)
        {
            var directory = System.IO.Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var temp = path + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(json, 0, json.Length);
                stream.Flush(flushToDisk: true); // elektrik kesilirse yarım dosya kalmasın
            }

            if (File.Exists(path))
            {
                // Yedek yalnızca mevcut dosya bu anahtarla gerçekten çözülüyorsa güncellenir: bozuk bir dosya iyi yedeğin yerine geçmez.
                try { if (Open(path, key).Status == CookieLoadStatus.Ok) File.Copy(path, path + ".bak", overwrite: true); } catch { }
                File.Move(temp, path, overwrite: true);
            }
            else
            {
                File.Move(temp, path);
            }
        }
    }

    /// <summary>Dosyayı okur ve durumu ayırt eder (yok / bozuk / anahtar yanlış / okunamadı / tamam).</summary>
    public static CookieLoadResult Open(string path, byte[] key)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return new(CookieLoadStatus.Missing, null);
            if (info.Length == 0 || info.Length > MaxFileBytes) return new(CookieLoadStatus.Corrupt, null);

            string text;
            try { text = File.ReadAllText(path); }
            catch (IOException) { return new(CookieLoadStatus.Unreadable, null); }
            catch (UnauthorizedAccessException) { return new(CookieLoadStatus.Unreadable, null); }

            byte[] nonce, cipher, tag;
            long? savedAt;
            bool closed;
            try
            {
                var model = JsonSerializer.Deserialize<FileModel>(text);
                if (model is null || model.Format != FormatName || model.Version != FormatVersion) return new(CookieLoadStatus.Corrupt, null);
                nonce = Convert.FromBase64String(model.Nonce);
                cipher = Convert.FromBase64String(model.Ciphertext);
                tag = Convert.FromBase64String(model.Tag);
                savedAt = model.SavedAt ?? new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeMilliseconds();
                closed = model.Closed;
            }
            catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException)
            {
                return new(CookieLoadStatus.Corrupt, null);
            }
            if (nonce.Length != NonceSize || tag.Length != TagSize) return new(CookieLoadStatus.Corrupt, null);

            var plain = new byte[cipher.Length];
            try
            {
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(nonce, cipher, tag, plain, Aad());
            }
            catch (CryptographicException)
            {
                return new(CookieLoadStatus.WrongKey, null);
            }

            try
            {
                var list = JsonSerializer.Deserialize<List<StoredCookie>>(plain);
                return list is null ? new(CookieLoadStatus.Corrupt, null) : new(CookieLoadStatus.Ok, list, savedAt, closed);
            }
            catch (JsonException)
            {
                return new(CookieLoadStatus.Corrupt, null);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plain);
            }
        }
        catch
        {
            return new(CookieLoadStatus.Unreadable, null);
        }
    }

    /// <summary>Geriye dönük uyumluluk: yalnızca başarıyla okunan listeyi verir, başka her durumda null.</summary>
    public static List<StoredCookie>? Load(string path, byte[] key) => Open(path, key).Cookies;

    /// <summary>Bozuk dosyayı silmeden kenara alır (<c>.bozuk-yyyyMMddHHmmss</c>), böylece sonradan incelenebilir.</summary>
    public static void Quarantine(string path)
    {
        try
        {
            if (File.Exists(path)) File.Move(path, path + ".bozuk-" + DateTime.Now.ToString("yyyyMMddHHmmss"), overwrite: true);
        }
        catch { }
    }

    /// <summary>
    /// Açılışta ne yapılacağını belirler: dosya yoksa ya da tamamsa kaydetmeye izin verilir; bozuksa yedeğe bakılır;
    /// anahtar yanlışsa ya da dosya okunamıyorsa kaydetmeye İZİN VERİLMEZ (geçerli çerezlerin üzerine yazılmasın).
    /// </summary>
    public static CookieRestorePlan PlanRestore(string path, byte[] key)
    {
        var main = Open(path, key);
        switch (main.Status)
        {
            case CookieLoadStatus.Missing:
                return new(true, new List<StoredCookie>(), null);

            case CookieLoadStatus.Ok:
                return new(true, DropExpired(main.Cookies!, DateTimeOffset.UtcNow), null, main.SavedAt, main.Closed);

            case CookieLoadStatus.Corrupt:
            {
                var backup = Open(path + ".bak", key);
                Quarantine(path);
                if (backup.Status == CookieLoadStatus.Ok)
                    return new(true, DropExpired(backup.Cookies!, DateTimeOffset.UtcNow),
                               Loc.T("Giriş bilgilerinizin dosyası bozulmuştu, yedeğinden geri getirildi. Bazı sitelere yeniden giriş yapmanız gerekebilir."),
                               backup.SavedAt); // yedek bir önceki kayıttır: profilde daha yenisi varsa o geçerlidir (Closed taşınmaz)
                return new(true, new List<StoredCookie>(),
                           Loc.T("Giriş bilgilerinizin dosyası bozulmuş, yedeği de okunamadı. Sitelere yeniden giriş yapmanız gerekecek."));
            }

            case CookieLoadStatus.WrongKey:
                return new(false, new List<StoredCookie>(),
                           Loc.T("Giriş bilgilerinizin dosyası açılamadı, dosyaya dokunulmadı. Vetra kapanınca bu sefer yaptığınız girişler unutulur."));

            default:
                return new(false, new List<StoredCookie>(),
                           Loc.T("Giriş bilgilerinizin dosyası şu an okunamadı, dosyaya dokunulmayacak. Vetra kapanınca bu sefer yaptığınız girişler unutulur."));
        }
    }

    /// <summary>Çerezin kimliği. Noktalı (.site.com) ve noktasız (site.com) alan, Chromium'da iki ayrı çerezdir.</summary>
    private static string Identity(StoredCookie c) => c.Domain.ToLowerInvariant() + "|" + c.Path + "|" + c.Name;

    /// <summary>
    /// Kasadaki kaydı profilde kalan çerezlerle birleştirir. Vetra düzgün kapandıysa profil boşaltılmıştır ve kasa geçerlidir. Düzgün
    /// kapanmadıysa (çökme, donma, bilgisayarın zorla kapanması) profilde kasadan daha yeni çerezler olabilir: her çerezin en yeni değeri
    /// seçilir. Eski değeri geri yazmak, oturum anahtarını sürekli yenileyen siteleri (Google) hesabı kapatmaya zorluyordu.
    /// </summary>
    /// <param name="live">Profilde şu an duran çerezler.</param>
    /// <param name="sessionStart">Bu açılışın başladığı an (Unix ms): daha sonra oluşanlar, geri yüklemeden önceki çerezsiz isteklerden kalmadır.</param>
    /// <param name="late">Sayfalar zaten açıkken yapılan geç geri yükleme: profildekilere dokunulmaz, yalnızca eksikler eklenir.</param>
    public static CookieMerge Merge(CookieRestorePlan plan, IReadOnlyList<StoredCookie> live, long sessionStart, bool late = false)
    {
        if (plan.SavedAt is not { } savedAt) return new(new(), new(), 0); // dosya yok ya da okunamadı: profil olduğu gibi kalır
        var vault = new Dictionary<string, StoredCookie>(StringComparer.Ordinal);
        foreach (var c in plan.ToRestore) vault[Identity(c)] = c;
        var present = live.Select(Identity).ToHashSet(StringComparer.Ordinal);
        var missing = vault.Where(kv => !present.Contains(kv.Key)).Select(kv => kv.Value).ToList();
        if (late) return new(missing, new(), 0);

        // Çerezlerin yarısından fazlası profilde yoksa profil boşaltılmış (eski sürümün düzgün kapanışı) ya da veritabanı bozulup yeniden
        // kurulmuş demektir: bu durumda da kasa geçerlidir.
        if (plan.Closed || missing.Count * 2 > vault.Count)
        {
            // Cihaza bağlı oturumun çerezleri kapanışta profilde kalır ve motor onları açılır açılmaz yeniler: üzerlerine eskisi yazılmaz.
            var keptSites = vault.Values.Where(c => c.Kept).Select(c => ThirdParties.Registrable(c.Domain.TrimStart('.'))).ToHashSet(StringComparer.Ordinal);
            var inProfile = vault.Where(kv => kv.Value.Kept && present.Contains(kv.Key)).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
            return new(vault.Where(kv => !inProfile.Contains(kv.Key)).Select(kv => kv.Value).ToList(),
                       live.Where(c => !vault.ContainsKey(Identity(c)) && (plan.Closed || !(c.Created > savedAt)) &&
                                       !keptSites.Contains(ThirdParties.Registrable(c.Domain.TrimStart('.')))).ToList(), inProfile.Count);
        }

        var toSet = new List<StoredCookie>();
        var toDelete = new List<StoredCookie>();
        var kept = 0;
        foreach (var c in live)
        {
            if (vault.TryGetValue(Identity(c), out var saved))
            {
                if (c.Value == saved.Value) continue;
                if (saved.Kept) { kept++; continue; } // motor açılır açılmaz yenilemiş olabilir
                if (c.Created < sessionStart && c.Created > (saved.Created ?? savedAt)) kept++;
                else toSet.Add(saved);
            }
            else if (c.Created > savedAt) kept++;            // son kayıttan sonra oluşmuş
            else if (c.Created is not null) toDelete.Add(c); // kayıt alınırken artık yoktu: silinmiş ama profil dosyasına yazılamamış
        }
        // Yalnızca kasada olanlar: profilde kayıttan sonra oluşmuş bir çerez varsa profil dosyası daha sonra yazılmıştır, yani bunlar o arada
        // silinmiştir (ör. siteden çıkış yapıldı). Yoksa profil dosyası geride kalmıştır ve bunlar geri konur.
        if (!live.Any(c => c.Created > savedAt && c.Created < sessionStart)) toSet.AddRange(missing);
        return new(toSet, toDelete, kept);
    }

    /// <summary>Süresi dolmuş çerezleri ayıklar (kayıt ve geri yüklemede).</summary>
    public static List<StoredCookie> DropExpired(IEnumerable<StoredCookie> cookies, DateTimeOffset now)
        => cookies.Where(c => c.Expires is null || c.Expires.Value > now.ToUnixTimeSeconds()).ToList();
}

/// <summary>
/// Çerez kasası anahtarını Windows hesabına bağlı (DPAPI) olarak <c>cookies.key</c> dosyasında saklar;
/// böylece açılışta parola/PIN sormadan çerezler şifreli kalır ve otomatik geri yüklenir.
/// </summary>
public static class CookieKeyStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("vetra-cookie-key-v1");
    private const int KeySize = 32;

    public static string KeyFile => Path.Combine(AppData.Folder, "cookies.key");
    public static bool Exists => File.Exists(KeyFile);

    public static byte[]? Load()
    {
        try
        {
            var path = KeyFile;
            if (!File.Exists(path)) return null;
            var data = File.ReadAllBytes(path);
            var key = Dpapi.Unprotect(data, Entropy);
            if (key.Length == KeySize) return key;
            CryptographicOperations.ZeroMemory(key);
            return null;
        }
        catch
        {
            return null;
        }
    }

    public static byte[] GetOrCreate()
    {
        if (Load() is { } existing) return existing;
        var key = RandomNumberGenerator.GetBytes(KeySize);
        var sealedKey = Dpapi.Protect(key, Entropy);
        var path = KeyFile;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, sealedKey);
        File.Move(temp, path, overwrite: true);
        return key;
    }
}
