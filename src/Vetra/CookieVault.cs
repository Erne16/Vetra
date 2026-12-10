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

/// <summary>
/// Çerezleri kasanın alt anahtarıyla AES-256-GCM kullanarak şifreli bir dosyada saklar. Dosya çalınırsa
/// ana parola olmadan açılamaz; kurcalanırsa (ya da yanlış anahtarla) açma başarısız olur.
/// </summary>
public static class CookieVault
{
    public const string KeyPurpose = "cookies-v1";
    private const string FormatName = "vetra-cookies";
    private const int FormatVersion = 1;
    private const int NonceSize = 12, TagSize = 16;
    private const long MaxFileBytes = 64L * 1024 * 1024;

    private sealed class FileModel
    {
        public string Format { get; set; } = FormatName;
        public int Version { get; set; } = FormatVersion;
        public string Nonce { get; set; } = "";
        public string Ciphertext { get; set; } = "";
        public string Tag { get; set; } = "";
    }

    private static byte[] Aad() => Encoding.UTF8.GetBytes($"{FormatName}|{FormatVersion}");

    /// <summary>Çerezleri şifreleyip dosyaya atomik olarak yazar (önce geçici dosya, sonra taşıma).</summary>
    public static void Save(string path, byte[] key, IReadOnlyList<StoredCookie> cookies)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(cookies);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var aes = new AesGcm(key, TagSize)) aes.Encrypt(nonce, plain, cipher, tag, Aad());
        CryptographicOperations.ZeroMemory(plain);

        var model = new FileModel
        {
            Nonce = Convert.ToBase64String(nonce),
            Ciphertext = Convert.ToBase64String(cipher),
            Tag = Convert.ToBase64String(tag),
        };
        var directory = System.IO.Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(model));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Dosya yoksa, bozuksa, kurcalanmışsa ya da anahtar yanlışsa null döner.</summary>
    public static List<StoredCookie>? Load(string path, byte[] key)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileBytes) return null;
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(path));
            if (model is null || model.Format != FormatName || model.Version != FormatVersion) return null;
            var nonce = Convert.FromBase64String(model.Nonce);
            var cipher = Convert.FromBase64String(model.Ciphertext);
            var tag = Convert.FromBase64String(model.Tag);
            if (nonce.Length != NonceSize || tag.Length != TagSize) return null;
            var plain = new byte[cipher.Length];
            using (var aes = new AesGcm(key, TagSize)) aes.Decrypt(nonce, cipher, tag, plain, Aad());
            var list = JsonSerializer.Deserialize<List<StoredCookie>>(plain);
            CryptographicOperations.ZeroMemory(plain);
            return list;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Süresi dolmuş çerezleri ayıklar (kayıt ve geri yüklemede).</summary>
    public static List<StoredCookie> DropExpired(IEnumerable<StoredCookie> cookies, DateTimeOffset now)
        => cookies.Where(c => c.Expires is null || c.Expires.Value > now.ToUnixTimeSeconds()).ToList();
}
