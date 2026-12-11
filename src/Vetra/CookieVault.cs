using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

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
    public string SameSite { get; set; } = "Lax";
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

public sealed record CookieLoadResult(CookieLoadStatus Status, List<StoredCookie>? Cookies);

/// <summary>Açılışta çerezlerle ne yapılacağı: neyin geri yükleneceği, sonra kaydetmeye izin var mı ve kullanıcıya söylenecek not.</summary>
public sealed record CookieRestorePlan(bool AllowSave, List<StoredCookie> ToRestore, string? Notice);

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
    }

    private static byte[] Aad() => Encoding.UTF8.GetBytes($"{FormatName}|{FormatVersion}");

    /// <summary>Çerezleri şifreleyip dosyaya dayanıklı biçimde yazar; yazmadan önce geçerli mevcut dosyayı <c>.bak</c> olarak saklar.</summary>
    public static void Save(string path, byte[] key, IReadOnlyList<StoredCookie> cookies)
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
            try
            {
                var model = JsonSerializer.Deserialize<FileModel>(text);
                if (model is null || model.Format != FormatName || model.Version != FormatVersion) return new(CookieLoadStatus.Corrupt, null);
                nonce = Convert.FromBase64String(model.Nonce);
                cipher = Convert.FromBase64String(model.Ciphertext);
                tag = Convert.FromBase64String(model.Tag);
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
                return list is null ? new(CookieLoadStatus.Corrupt, null) : new(CookieLoadStatus.Ok, list);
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
                return new(true, DropExpired(main.Cookies!, DateTimeOffset.UtcNow), null);

            case CookieLoadStatus.Corrupt:
            {
                var backup = Open(path + ".bak", key);
                Quarantine(path);
                if (backup.Status == CookieLoadStatus.Ok)
                    return new(true, DropExpired(backup.Cookies!, DateTimeOffset.UtcNow),
                               Loc.T("Çerez dosyası bozuktu; önceki yedekten geri yüklendi. Bozuk dosya kenara alındı."));
                return new(true, new List<StoredCookie>(),
                           Loc.T("Çerez dosyası bozuktu ve yedek de okunamadı; çerezler sıfırdan başlıyor. Bozuk dosya kenara alındı."));
            }

            case CookieLoadStatus.WrongKey:
                return new(false, new List<StoredCookie>(),
                           Loc.T("Çerez dosyası bu kasa anahtarıyla açılamadı. Üzerine yazılmayacak; çerezler bu oturumda kaydedilmeyecek."));

            default:
                return new(false, new List<StoredCookie>(),
                           Loc.T("Çerez dosyası şu an okunamadı. Üzerine yazılmayacak; çerezler bu oturumda kaydedilmeyecek."));
        }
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
