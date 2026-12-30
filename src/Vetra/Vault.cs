using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Konscious.Security.Cryptography;

namespace Vetra;

/// <summary>Kasadaki bir kayıt: bir sitenin kullanıcı adı ve şifresi.</summary>
public sealed class VaultEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>"https://ornek.com" gibi kaynak (şema + alan adı + varsayılan olmayan port). Doldurma yalnızca birebir aynı kaynakta yapılır.</summary>
    public string Origin { get; set; } = "";

    /// <summary>Kullanıcıya gösterilen ad (genelde site adı).</summary>
    public string Title { get; set; } = "";

    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Notes { get; set; } = "";

    /// <summary>İsteğe bağlı TOTP sırrı (base32) ya da otpauth:// bağlantısı. Kasanın şifreli yükünde durur.</summary>
    public string TotpSecret { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public DateTime Modified { get; set; } = DateTime.UtcNow;

    /// <summary>Bu hesapla en son ne zaman giriş yapıldı ya da dolduruldu; hiç kullanılmadıysa null. Doldurma listesinin sırası bundan gelir.</summary>
    public DateTime? LastUsed { get; set; }

    /// <summary>Bir adresten kaynak (origin) üretir; http/https olmayan ya da bozuk adreslerde boş döner.</summary>
    public static string OriginOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return "";
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return "";
        if (string.IsNullOrEmpty(uri.Host)) return "";
        // Kullanıcı adı/parola içeren adreslerde (https://kullanici:parola@site) o bölüm kaynağa asla girmemeli.
        var origin = $"{uri.Scheme}://{uri.Host}" + (uri.IsDefaultPort ? "" : ":" + uri.Port);
        return origin.ToLowerInvariant();
    }

    public VaultEntry Clone() => (VaultEntry)MemberwiseClone();
}

/// <summary>Anahtar türetme (Argon2id) ayarları. Değerler dosyanın başlığında saklanır, böylece ileride artırılabilir.</summary>
public sealed record KdfParams(int MemoryKiB, int Iterations, int Parallelism)
{
    /// <summary>128 MiB bellek, 3 tur, 2 iş parçacığı: bir parola denemesi bu bilgisayarda çeyrek saniye kadar sürer, ama
    /// saldırganın her denemesi 128 MiB bellek ister; bu da ekran kartlarıyla toplu denemeyi çok pahalı yapar.</summary>
    public static KdfParams Default { get; } = new(131072, 3, 2);
}

/// <summary>
/// Şifre kasası: tüm kayıtlar tek bir dosyada, ana paroladan Argon2id ile türetilen anahtarla AES-256-GCM kullanılarak şifrelenir.
/// Ana parola hiçbir yere yazılmaz. Sunucu, hesap ya da senkronizasyon yoktur. Dosya çalınsa bile ana parola olmadan açılamaz.
/// </summary>
public sealed class PasswordVault
{
    private const string FormatName = "vetra-vault";
    private const int FormatVersion = 2;
    private const int KeySize = 32;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>
    /// Dosya biçimi (sürüm 2): kayıtlar rastgele bir kasa anahtarıyla (K) AES-256-GCM ile şifrelenir. K ya Windows ile
    /// (Hello/TPM ya da Windows hesabı) bu bilgisayarda mühürlenir, ya da isteğe bağlı ana paroladan Argon2id ile türetilen
    /// anahtarla sarılıp dosyada saklanır. Sürüm 1 dosyalar (K = Argon2id(ana parola)) okunur ve ilk açılışta sürüm 2'ye taşınır.
    /// </summary>
    private sealed class FileModel
    {
        public string Format { get; set; } = FormatName;
        public int Version { get; set; } = FormatVersion;
        public string Nonce { get; set; } = "";
        public string Ciphertext { get; set; } = "";
        public string Tag { get; set; } = "";
        public PasswordWrap? Password { get; set; }

        // Yalnızca sürüm 1 dosyalarda (kök düzeyinde KDF ayarları)
        public string? Kdf { get; set; }
        public int? MemoryKiB { get; set; }
        public int? Iterations { get; set; }
        public int? Parallelism { get; set; }
        public string? Salt { get; set; }
    }

    /// <summary>Ana paroladan türetilen anahtarla sarılmış kasa anahtarı.</summary>
    private sealed class PasswordWrap
    {
        public string Kdf { get; set; } = "argon2id";
        public int MemoryKiB { get; set; }
        public int Iterations { get; set; }
        public int Parallelism { get; set; }
        public string Salt { get; set; } = "";
        public string Nonce { get; set; } = "";
        public string Ciphertext { get; set; } = "";
        public string Tag { get; set; } = "";
    }

    private sealed class Payload
    {
        public List<VaultEntry> Entries { get; set; } = new();
    }

    private readonly string _path;
    private readonly KdfParams _newVaultKdf;
    private byte[]? _key;
    private byte[]? _memKey;
    private readonly Dictionary<string, (byte[] Pass, byte[] Totp)> _memSecrets = new(StringComparer.Ordinal);
    private PasswordWrap? _wrap;
    private bool _pendingCreate;
    private List<VaultEntry> _entries = new();

    public PasswordVault(string path, KdfParams? kdfForNewVault = null)
    {
        _path = path;
        _newVaultKdf = kdfForNewVault ?? KdfParams.Default;
    }

    public bool Exists => File.Exists(_path);
    public bool IsUnlocked => _key is not null;

    /// <summary>Kasanın ana parolası var mı (kilitliyken dosyadan okunur).</summary>
    public bool HasPassword
    {
        get
        {
            if (IsUnlocked) return _wrap is not null;
            try
            {
                if (!Exists) return false;
                var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path));
                return model is not null && (model.Version == 1 || model.Password is not null);
            }
            catch { return false; }
        }
    }

    /// <summary>Kasa kilitlendiğinde (elle, süre dolunca ya da Windows kilitlenince) tetiklenir.</summary>
    public event Action? Locked;

    /// <summary>Kasa başarıyla açıldığında (ana parola, Windows ile açma ya da eski biçimden taşıma) tetiklenir. Arka plan iş parçacığından gelebilir.</summary>
    public event Action? Unlocked;

    /// <summary>
    /// Kasa anahtarı değişti (eski biçimden taşınırken veya ana parola değiştirilirken): (eski anahtar, yeni anahtar).
    /// Çerez kasası ve Windows ile açma kayıtları bununla yeni anahtara aktarılır.
    /// </summary>
    public event Action<byte[], byte[]>? KeyRotated;

    public IReadOnlyList<VaultEntry> Entries
    {
        get
        {
            EnsureUnlocked();
            return _entries;
        }
    }

    // ------------------------------------------------------------------ Oluşturma, açma, kilitleme

    /// <summary>
    /// Yeni, boş bir kasa oluşturur ve açık bırakır. Ana parola verilirse kasa onunla da açılabilir; verilmezse kasa
    /// yalnızca Windows ile açılır (çağıran önce <see cref="BeginCreate"/> ile Windows kaydını yapmalıdır).
    /// </summary>
    public void Create(string? masterPassword)
    {
        if (Exists) throw new InvalidOperationException("Kasa zaten var.");
        if (masterPassword is not null && masterPassword.Length == 0) throw new ArgumentException("Ana parola boş olamaz.", nameof(masterPassword));
        _key = RandomNumberGenerator.GetBytes(KeySize);
        _wrap = masterPassword is null ? null : MakeWrap(masterPassword, _key, _newVaultKdf);
        _entries = new List<VaultEntry>();
        _pendingCreate = false;
        Save();
    }

    /// <summary>
    /// Ana parolasız kasa: anahtar bellekte üretilir ama dosya henüz yazılmaz. Windows ile açma kaydı başarılı olunca
    /// <see cref="FinishCreate"/> çağrılır; başarısız olursa <see cref="Lock"/> ile vazgeçilir (erişilemeyen kasa oluşmaz).
    /// </summary>
    public void BeginCreate()
    {
        if (Exists) throw new InvalidOperationException("Kasa zaten var.");
        _key = RandomNumberGenerator.GetBytes(KeySize);
        _wrap = null;
        _entries = new List<VaultEntry>();
        _pendingCreate = true;
    }

    public void FinishCreate()
    {
        EnsureUnlocked();
        if (!_pendingCreate) return;
        _pendingCreate = false;
        Save();
    }

    /// <summary>Ana parolayla kasayı açar. Yanlış parola, parolasız kasa, bozuk ya da kurcalanmış dosyada false döner.</summary>
    public bool TryUnlock(string masterPassword)
    {
        if (string.IsNullOrEmpty(masterPassword)) return false;
        return Unlock(masterPassword, null);
    }

    /// <summary>Windows ile açılan mühürlü kayıttan gelen kasa anahtarıyla açar; Argon2 hesabı yapılmaz.</summary>
    public bool TryUnlockWithKey(byte[] vaultKey)
    {
        if (vaultKey is null || vaultKey.Length != KeySize) return false;
        return Unlock(null, vaultKey);
    }

    /// <summary>Kasa açıkken anahtarın bir kopyası (Windows ile mühürlemek için). Çağıran işi bitince sıfırlamalıdır.</summary>
    public byte[] CopyKeyForSealing()
    {
        EnsureUnlocked();
        return (byte[])_key!.Clone();
    }

    private bool Unlock(string? masterPassword, byte[]? givenKey)
    {
        if (IsUnlocked) return true;
        if (!Exists) return false;

        byte[]? key = null;
        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(_path));
            if (model is null || model.Format != FormatName) return false;

            if (model.Version == 1)
            {
                // Eski biçim: anahtar doğrudan ana paroladan türetilir. Yalnızca parolayla açılır, sonra yeni biçime taşınır.
                if (masterPassword is null || model.Kdf != "argon2id" || model.Salt is null) return false;
                var kdf1 = new KdfParams(model.MemoryKiB ?? 0, model.Iterations ?? 0, model.Parallelism ?? 0);
                if (!Sane(kdf1)) return false;
                var salt1 = Convert.FromBase64String(model.Salt);
                if (salt1.Length != SaltSize) return false;
                key = DeriveKey(masterPassword, salt1, kdf1);
                var legacy = Decrypt(model, key, LegacyAad(kdf1, model.Salt));
                if (legacy is null) return false;

                // Taşıma: yeni rastgele anahtar, aynı parolayla sarılır.
                var newKey = RandomNumberGenerator.GetBytes(KeySize);
                _wrap = MakeWrap(masterPassword, newKey, _newVaultKdf);
                _key = newKey;
                _entries = legacy.Entries;
                Save();
                KeyRotated?.Invoke(key, newKey);
                Unlocked?.Invoke();
                return true;
            }

            if (model.Version != FormatVersion) return false;
            if (givenKey is not null)
            {
                key = (byte[])givenKey.Clone();
            }
            else
            {
                if (model.Password is not { } wrap) return false; // parolasız kasa: yalnızca Windows ile açılır
                key = Unwrap(wrap, masterPassword!);
                if (key is null) return false;
            }

            var payload = Decrypt(model, key, DataAad());
            if (payload is null) return false;
            _wrap = model.Password;
            _key = key;
            key = null; // artık nesnenin sahibi
            _entries = payload.Entries;
            _pendingCreate = false;
            RefreshMemorySecrets();
            Unlocked?.Invoke();
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException or IOException or ArgumentException)
        {
            return false;
        }
        finally
        {
            if (key is not null) CryptographicOperations.ZeroMemory(key);
        }
    }

    /// <summary>Anahtarı ve geçici bellek şifreleme anahtarını siler, kayıtların gizli alanlarını temizler.</summary>
    public void Lock()
    {
        var wasUnlocked = IsUnlocked;
        if (_key is not null) CryptographicOperations.ZeroMemory(_key);
        if (_memKey is not null) CryptographicOperations.ZeroMemory(_memKey);
        _key = null;
        _memKey = null;
        _wrap = null;
        _pendingCreate = false;
        ScrubEntryStrings();
        _memSecrets.Clear();
        _entries = new List<VaultEntry>();
        if (wasUnlocked) Locked?.Invoke();
    }

    /// <summary>Kasa kilitlenirken bellekteki entry nesnelerinin gizli metin alanlarını temizler.</summary>
    public void ScrubEntryStrings()
    {
        foreach (var e in _entries)
        {
            e.Password = "";
            e.TotpSecret = "";
            e.Notes = "";
        }
    }

    private void RefreshMemorySecrets()
    {
        _memKey ??= RandomNumberGenerator.GetBytes(KeySize);
        _memSecrets.Clear();
        foreach (var e in _entries)
            _memSecrets[e.Id] = (ProtectInMemory(_memKey, e.Password), ProtectInMemory(_memKey, e.TotpSecret));
    }

    public string GetPassword(string entryId)
    {
        EnsureUnlocked();
        if (_memKey is not null && _memSecrets.TryGetValue(entryId, out var pair))
            return UnprotectInMemory(_memKey, pair.Pass);
        return _entries.FirstOrDefault(e => e.Id == entryId)?.Password ?? "";
    }

    public string GetTotpSecret(string entryId)
    {
        EnsureUnlocked();
        if (_memKey is not null && _memSecrets.TryGetValue(entryId, out var pair))
            return UnprotectInMemory(_memKey, pair.Totp);
        return _entries.FirstOrDefault(e => e.Id == entryId)?.TotpSecret ?? "";
    }

    /// <summary>Oturumluk bellek anahtarıyla tek bir gizli metni AES-256-GCM ile sarar (nonce + tag + cipher).</summary>
    public static byte[] ProtectInMemory(byte[] memKey, string plain)
    {
        var data = Encoding.UTF8.GetBytes(plain ?? "");
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[data.Length];
        var tag = new byte[TagSize];
        try
        {
            using var aes = new AesGcm(memKey, TagSize);
            aes.Encrypt(nonce, data, cipher, tag);
            var blob = new byte[NonceSize + TagSize + cipher.Length];
            Buffer.BlockCopy(nonce, 0, blob, 0, NonceSize);
            Buffer.BlockCopy(tag, 0, blob, NonceSize, TagSize);
            Buffer.BlockCopy(cipher, 0, blob, NonceSize + TagSize, cipher.Length);
            return blob;
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    public static string UnprotectInMemory(byte[] memKey, byte[] blob)
    {
        if (blob.Length < NonceSize + TagSize) throw new CryptographicException("Geçersiz bellek verisi.");
        var nonce = new ReadOnlySpan<byte>(blob, 0, NonceSize);
        var tag = new ReadOnlySpan<byte>(blob, NonceSize, TagSize);
        var cipher = new ReadOnlySpan<byte>(blob, NonceSize + TagSize, blob.Length - NonceSize - TagSize);
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(memKey, TagSize);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.UTF8.GetString(plain);
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    // ------------------------------------------------------------------ Kayıt işlemleri

    public VaultEntry Add(VaultEntry entry)
    {
        EnsureUnlocked();
        entry.Origin = string.IsNullOrEmpty(entry.Origin) ? "" : entry.Origin.Trim().ToLowerInvariant();
        entry.Created = entry.Modified = DateTime.UtcNow;
        _entries.Add(entry);
        RefreshMemorySecrets();
        Save();
        return entry;
    }

    /// <summary>Aynı kaynak + kullanıcı adı varsa şifresini günceller, yoksa ekler. Eklendiyse true döner.</summary>
    public bool AddOrUpdate(string origin, string username, string password, string title = "")
    {
        EnsureUnlocked();
        origin = (origin ?? "").Trim().ToLowerInvariant();
        var existing = _entries.FirstOrDefault(e => e.Origin == origin && e.Username == username);
        if (existing is not null)
        {
            if (existing.Password != password)
            {
                existing.Password = password;
                existing.Modified = DateTime.UtcNow;
                RefreshMemorySecrets();
                Save();
            }
            return false;
        }
        Add(new VaultEntry { Origin = origin, Username = username, Password = password, Title = string.IsNullOrWhiteSpace(title) ? HostOf(origin) : title });
        return true;
    }

    /// <summary>Var olan kaydın yalnızca şifresini değiştirir; not, doğrulama kodu ve ad kalır.</summary>
    public bool ChangePassword(string id, string password)
    {
        EnsureUnlocked();
        if (_entries.FirstOrDefault(e => e.Id == id) is not { } entry) return false;
        entry.Password = password;
        entry.Modified = DateTime.UtcNow;
        RefreshMemorySecrets();
        Save();
        return true;
    }

    /// <summary>Hesap kullanıldı. "Değiştirildi" tarihi oynamaz: eşitlemede eski şifre yeni sayılmasın.</summary>
    public void MarkUsed(string id)
    {
        EnsureUnlocked();
        if (_entries.FirstOrDefault(e => e.Id == id) is not { } entry) return;
        if (entry.LastUsed is { } last && DateTime.UtcNow - last < TimeSpan.FromMinutes(1) && _entries.All(e => e == entry || e.LastUsed is not { } o || o <= last)) return;
        entry.LastUsed = DateTime.UtcNow;
        Save();
    }

    public void Update(VaultEntry entry)
    {
        EnsureUnlocked();
        var index = _entries.FindIndex(e => e.Id == entry.Id);
        if (index < 0) throw new KeyNotFoundException("Kayıt bulunamadı.");
        entry.Origin = (entry.Origin ?? "").Trim().ToLowerInvariant();
        entry.Modified = DateTime.UtcNow;
        _entries[index] = entry;
        RefreshMemorySecrets();
        Save();
    }

    /// <param name="record">false: silme zaten eşitlemeden geldi, yeniden kaydedilmez.</param>
    public bool Remove(string id, bool record = true)
    {
        EnsureUnlocked();
        var removed = _entries.RemoveAll(e => e.Id == id) > 0;
        if (removed) { RefreshMemorySecrets(); Save(); if (record) SyncDeletes.Record(new[] { SyncDeletes.Password(id) }); }
        return removed;
    }

    /// <summary>Dışarıdan gelen kayıtları kimlik veya kaynak+kullanıcı adına göre birleştirir (daha yeni tarih kazanır).</summary>
    public (int Added, int Updated) MergeEntries(IEnumerable<VaultEntry> incoming)
    {
        EnsureUnlocked();
        int added = 0, updated = 0;
        foreach (var inc in incoming)
        {
            var normOrigin = (inc.Origin ?? "").Trim().ToLowerInvariant();
            var existing = _entries.FirstOrDefault(e => e.Id == inc.Id)
                        ?? (normOrigin.Length > 0 ? _entries.FirstOrDefault(e => e.Origin == normOrigin && e.Username == inc.Username) : null);
            if (existing is null)
            {
                var copy = inc.Clone();
                copy.Origin = normOrigin;
                _entries.Add(copy);
                added++;
            }
            else if (inc.Modified > existing.Modified && (inc.Password != existing.Password || inc.TotpSecret != existing.TotpSecret || inc.Title != existing.Title || inc.Notes != existing.Notes))
            {
                existing.Title = inc.Title;
                existing.Password = inc.Password;
                existing.TotpSecret = inc.TotpSecret;
                existing.Notes = inc.Notes;
                existing.Modified = inc.Modified;
                updated++;
            }
        }
        if (added + updated > 0)
        {
            RefreshMemorySecrets();
            Save();
        }
        return (added, updated);
    }

    /// <summary>Doldurma için: kaynağı aynı olan kayıtlar (şema, alan adı ve port; https'te yalnızca "www." farkı kabul edilir).</summary>
    public IReadOnlyList<VaultEntry> FindForOrigin(string origin)
    {
        EnsureUnlocked();
        origin = (origin ?? "").Trim().ToLowerInvariant();
        if (origin.Length == 0) return Array.Empty<VaultEntry>();
        return _entries.Where(e => PasswordMatch.CanFill(e.Origin, origin)).OrderBy(e => e.Origin == origin ? 0 : 1).ThenBy(e => e.Username, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Kasa açıkken, verilen parolanın ana parola olup olmadığını denetler. Ana parola yoksa false.</summary>
    public bool VerifyMasterPassword(string password)
    {
        EnsureUnlocked();
        if (string.IsNullOrEmpty(password) || _wrap is null) return false;
        var unwrapped = Unwrap(_wrap, password);
        if (unwrapped is null) return false;
        var matches = CryptographicOperations.FixedTimeEquals(unwrapped, _key!);
        CryptographicOperations.ZeroMemory(unwrapped);
        return matches;
    }

    // ------------------------------------------------------------------ Ana parola: ekle, değiştir, kaldır

    /// <summary>Ana parola ekler ya da (eskisi doğrulandıktan sonra çağrılırsa) değiştirir; eski .bak dosyasını temizler.</summary>
    public void SetPassword(string newPassword)
    {
        EnsureUnlocked();
        if (string.IsNullOrEmpty(newPassword)) throw new ArgumentException("Ana parola boş olamaz.", nameof(newPassword));
        var old = _wrap;
        _wrap = MakeWrap(newPassword, _key!, _newVaultKdf);
        try { Save(createBackup: false); }
        catch { _wrap = old; throw; }
    }

    /// <summary>
    /// Eski ana parolayı doğrulayıp yenisini koyar. Mevcut ana parola değiştiriliyorsa kasa anahtarı da döndürülür
    /// ve eski yedek (.bak) silinir; böylece sızmış bir eski parola ne eski yedekten ne yeni dosyadan kasayı açamaz.
    /// </summary>
    public bool ChangeMasterPassword(string oldPassword, string newPassword)
    {
        EnsureUnlocked();
        if (string.IsNullOrEmpty(newPassword)) throw new ArgumentException("Yeni ana parola boş olamaz.", nameof(newPassword));
        if (_wrap is null)
        {
            SetPassword(newPassword);
            return true;
        }
        if (!VerifyMasterPassword(oldPassword ?? "")) return false;

        var oldKey = _key!;
        var oldWrap = _wrap;
        var newKey = RandomNumberGenerator.GetBytes(KeySize);
        var newWrap = MakeWrap(newPassword, newKey, _newVaultKdf);
        _key = newKey;
        _wrap = newWrap;
        try
        {
            Save(createBackup: false);
        }
        catch
        {
            _key = oldKey;
            _wrap = oldWrap;
            CryptographicOperations.ZeroMemory(newKey);
            throw;
        }

        try
        {
            KeyRotated?.Invoke(oldKey, newKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(oldKey);
        }
        return true;
    }

    /// <summary>Ana parolayı kaldırır: kasa bundan sonra yalnızca Windows ile açılır (çağıran bunun kurulu olduğunu denetlemelidir).</summary>
    public void RemovePassword()
    {
        EnsureUnlocked();
        var old = _wrap;
        _wrap = null;
        try { Save(createBackup: false); }
        catch { _wrap = old; throw; }
    }

    // ------------------------------------------------------------------ Dışa / içe aktarma

    /// <summary>
    /// Şifreli yedek. İçinde düz metin yoktur. Kasanın ana parolası varsa yedek onunla açılır; yoksa yedeğe özel bir parola
    /// verilmelidir (Windows ile açma başka bilgisayarda çalışmaz).
    /// </summary>
    public void ExportEncrypted(string destinationPath, string? backupPassword = null)
    {
        EnsureUnlocked();
        var wrap = backupPassword is not null ? MakeWrap(backupPassword, _key!, _newVaultKdf) : _wrap
                   ?? throw new InvalidOperationException("Yedek için bir parola belirlemelisiniz.");
        File.WriteAllText(destinationPath, JsonSerializer.Serialize(BuildModel(wrap), new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Düz metin CSV (Chrome/Edge/Brave biçimi). Okuyan herkes tüm şifreleri görür: çağıran taraf uyarmalıdır.</summary>
    public void ExportCsv(string destinationPath)
    {
        EnsureUnlocked();
        File.WriteAllText(destinationPath, VaultCsv.Write(_entries), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>CSV'den kayıt alır. Aynı kaynak + kullanıcı adı olanlar güncellenir. (eklenen, güncellenen, atlanan) döner.</summary>
    public (int Added, int Updated, int Skipped) ImportCsv(string sourcePath)
    {
        EnsureUnlocked();
        var rows = VaultCsv.Parse(File.ReadAllText(sourcePath));
        int added = 0, updated = 0, skipped = 0;
        foreach (var row in rows)
        {
            if (row.Password.Length == 0 || (row.Url.Length == 0 && row.Username.Length == 0)) { skipped++; continue; }
            var origin = VaultEntry.OriginOf(row.Url);
            var existing = _entries.FirstOrDefault(e => e.Origin == origin && e.Username == row.Username && (origin.Length > 0 || e.Title == TitleOf(row, origin))); // adresi olmayan (ör. telefon uygulaması) kayıt ikinci alışta çoğalmasın
            if (existing is not null)
            {
                if (existing.Password != row.Password) { existing.Password = row.Password; existing.Modified = DateTime.UtcNow; updated++; }
                else skipped++;
                continue;
            }
            _entries.Add(new VaultEntry
            {
                Origin = origin,
                Title = TitleOf(row, origin),
                Username = row.Username,
                Password = row.Password,
                Notes = row.Note,
            });
            added++;
        }
        if (added + updated > 0) { RefreshMemorySecrets(); Save(); }
        return (added, updated, skipped);
    }

    private static string TitleOf(VaultCsv.Row row, string origin)
        => string.IsNullOrWhiteSpace(row.Name) ? (origin.Length > 0 ? HostOf(origin) : row.Url) : row.Name;

    /// <summary>Kasa açıkken, ana anahtardan amaca özel bir alt anahtar türetir (ör. çerez kasası için).</summary>
    public byte[] DeriveSubKey(string purpose)
    {
        EnsureUnlocked();
        return SubKey(_key!, purpose);
    }

    public static byte[] SubKey(byte[] vaultKey, string purpose)
        => HMACSHA256.HashData(vaultKey, Encoding.UTF8.GetBytes("vetra-subkey|" + purpose));

    // ------------------------------------------------------------------ İç işler

    private void EnsureUnlocked()
    {
        if (_key is null) throw new InvalidOperationException("Kilitli.");
    }

    private static string HostOf(string origin)
        => Uri.TryCreate(origin, UriKind.Absolute, out var uri) ? uri.Host : origin;

    private static bool Sane(KdfParams kdf)
        => kdf.MemoryKiB >= 8 * Math.Max(1, kdf.Parallelism) && kdf.Iterations >= 1 && kdf.Parallelism >= 1 &&
           kdf.MemoryKiB <= 1 << 21 && kdf.Iterations <= 100 && kdf.Parallelism <= 16; // saçma/zararlı değerler reddedilir

    private static byte[] LegacyAad(KdfParams kdf, string saltBase64)
        => Encoding.UTF8.GetBytes($"{FormatName}|1|argon2id|{kdf.MemoryKiB}|{kdf.Iterations}|{kdf.Parallelism}|{saltBase64}");

    private static byte[] DataAad() => Encoding.UTF8.GetBytes($"{FormatName}|{FormatVersion}|data");

    private static byte[] WrapAad(PasswordWrap w)
        => Encoding.UTF8.GetBytes($"{FormatName}|{FormatVersion}|pw|argon2id|{w.MemoryKiB}|{w.Iterations}|{w.Parallelism}|{w.Salt}");

    private static PasswordWrap MakeWrap(string password, byte[] vaultKey, KdfParams kdf)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var wrap = new PasswordWrap { MemoryKiB = kdf.MemoryKiB, Iterations = kdf.Iterations, Parallelism = kdf.Parallelism, Salt = Convert.ToBase64String(salt) };
        var wrapKey = DeriveKey(password, salt, kdf);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var cipher = new byte[vaultKey.Length];
            var tag = new byte[TagSize];
            using (var aes = new AesGcm(wrapKey, TagSize)) aes.Encrypt(nonce, vaultKey, cipher, tag, WrapAad(wrap));
            wrap.Nonce = Convert.ToBase64String(nonce);
            wrap.Ciphertext = Convert.ToBase64String(cipher);
            wrap.Tag = Convert.ToBase64String(tag);
            return wrap;
        }
        finally { CryptographicOperations.ZeroMemory(wrapKey); }
    }

    /// <summary>Parola doğruysa kasa anahtarı, değilse (ya da kayıt bozuksa) null.</summary>
    private static byte[]? Unwrap(PasswordWrap wrap, string password)
    {
        if (wrap.Kdf != "argon2id") return null;
        var kdf = new KdfParams(wrap.MemoryKiB, wrap.Iterations, wrap.Parallelism);
        if (!Sane(kdf)) return null;
        var salt = Convert.FromBase64String(wrap.Salt);
        var nonce = Convert.FromBase64String(wrap.Nonce);
        var cipher = Convert.FromBase64String(wrap.Ciphertext);
        var tag = Convert.FromBase64String(wrap.Tag);
        if (salt.Length != SaltSize || nonce.Length != NonceSize || tag.Length != TagSize || cipher.Length != KeySize) return null;
        var wrapKey = DeriveKey(password, salt, kdf);
        try
        {
            var key = new byte[KeySize];
            using (var aes = new AesGcm(wrapKey, TagSize)) aes.Decrypt(nonce, cipher, tag, key, WrapAad(wrap));
            return key;
        }
        catch (CryptographicException) { return null; }
        finally { CryptographicOperations.ZeroMemory(wrapKey); }
    }

    private static Payload? Decrypt(FileModel model, byte[] key, byte[] aad)
    {
        var nonce = Convert.FromBase64String(model.Nonce);
        var cipher = Convert.FromBase64String(model.Ciphertext);
        var tag = Convert.FromBase64String(model.Tag);
        if (nonce.Length != NonceSize || tag.Length != TagSize) return null;
        var plain = new byte[cipher.Length];
        try
        {
            using (var aes = new AesGcm(key, TagSize)) aes.Decrypt(nonce, cipher, tag, plain, aad); // etiket tutmazsa CryptographicException
            return JsonSerializer.Deserialize<Payload>(plain) ?? new Payload();
        }
        catch (CryptographicException) { return null; }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static byte[] DeriveKey(string password, byte[] salt, KdfParams kdf)
    {
        // Aynı parolanın farklı Unicode yazımları (ör. birleşik/ayrık harfler) aynı anahtarı üretsin.
        var normalized = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormKC));
        try
        {
            using var argon = new Argon2id(normalized)
            {
                Salt = salt,
                MemorySize = kdf.MemoryKiB,
                Iterations = kdf.Iterations,
                DegreeOfParallelism = kdf.Parallelism,
            };
            return argon.GetBytes(KeySize);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(normalized);
        }
    }

    private FileModel BuildModel(PasswordWrap? wrap)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(new Payload { Entries = _entries });
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceSize);
            var cipher = new byte[plain.Length];
            var tag = new byte[TagSize];
            using (var aes = new AesGcm(_key!, TagSize)) aes.Encrypt(nonce, plain, cipher, tag, DataAad());
            return new FileModel
            {
                Nonce = Convert.ToBase64String(nonce),
                Ciphertext = Convert.ToBase64String(cipher),
                Tag = Convert.ToBase64String(tag),
                Password = wrap,
            };
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Her kayıtta yeni rastgele nonce ile şifreler; dosyayı önce geçici dosyaya yazıp yerine taşır (yarım yazılmış dosya kalmaz).</summary>
    private void Save(bool createBackup = true)
    {
        if (_pendingCreate) return; // ana parolasız kasa, Windows kaydı bitmeden diske yazılmaz
        var model = BuildModel(_wrap);
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(model, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        }));
        if (createBackup && File.Exists(_path))
        {
            File.Copy(_path, _path + ".bak", overwrite: true); // bir önceki geçerli sürüm yedekte kalsın
            File.Move(temp, _path, overwrite: true);
        }
        else
        {
            File.Move(temp, _path, overwrite: true);
            if (!createBackup)
            {
                try { File.Delete(_path + ".bak"); } catch { }
            }
        }
    }
}

/// <summary>CSV okuma/yazma (RFC 4180). Chrome, Edge, Brave ve Firefox dışa aktarmalarını okur.</summary>
public static class VaultCsv
{
    public sealed record Row(string Name, string Url, string Username, string Password, string Note);

    public static List<Row> Parse(string text)
    {
        if (text.Length > 0 && text[0] == '﻿') text = text[1..]; // BOM

        var records = ReadRecords(text);
        var result = new List<Row>();
        if (records.Count == 0) return result;

        var header = records[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        int Find(params string[] names) => header.FindIndex(h => names.Contains(h));
        var iName = Find("name", "title");
        var iUrl = Find("url", "origin", "login_uri", "website");
        var iUser = Find("username", "login", "login_username", "user");
        var iPass = Find("password", "login_password", "pass");
        var iNote = Find("note", "notes");
        if (iPass < 0 || (iUrl < 0 && iUser < 0)) return result; // tanıdık bir parola dışa aktarması değil

        string Cell(List<string> row, int index) => index >= 0 && index < row.Count ? row[index] : "";
        foreach (var row in records.Skip(1))
        {
            if (row.Count == 0 || (row.Count == 1 && row[0].Length == 0)) continue;
            result.Add(new Row(Cell(row, iName).Trim(), Cell(row, iUrl).Trim(), Cell(row, iUser), Cell(row, iPass), Cell(row, iNote)));
        }
        return result;
    }

    public static string Write(IEnumerable<VaultEntry> entries)
    {
        var sb = new StringBuilder();
        sb.Append("name,url,username,password,note\r\n");
        foreach (var e in entries)
        {
            sb.Append(Quote(e.Title)).Append(',')
              .Append(Quote(e.Origin)).Append(',')
              .Append(Quote(e.Username)).Append(',')
              .Append(Quote(e.Password)).Append(',')
              .Append(Quote(e.Notes)).Append("\r\n");
        }
        return sb.ToString();
    }

    private static string Quote(string value)
        => value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

    private static List<List<string>> ReadRecords(string text)
    {
        var records = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i += 2; continue; }
                    inQuotes = false; i++; continue;
                }
                field.Append(c); i++; continue;
            }
            switch (c)
            {
                case '"' when field.Length == 0: inQuotes = true; i++; break;
                case ',': row.Add(field.ToString()); field.Clear(); i++; break;
                case '\r':
                case '\n':
                    row.Add(field.ToString()); field.Clear();
                    records.Add(row); row = new List<string>();
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    i++;
                    break;
                default: field.Append(c); i++; break;
            }
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            records.Add(row);
        }
        return records;
    }
}

/// <summary>Kriptografik olarak güvenli rastgele parola üretici ve basit parola analizi.</summary>
public static class PasswordTools
{
    private const string Lower = "abcdefghijkmnopqrstuvwxyz";   // karışabilen l harfi yok
    private const string Upper = "ABCDEFGHJKLMNPQRSTUVWXYZ";     // karışabilen I, O yok
    private const string Digits = "23456789";                     // karışabilen 0, 1 yok
    private const string Symbols = "!@#$%^&*-_=+?";

    public static string Generate(int length = 20, bool lower = true, bool upper = true, bool digits = true, bool symbols = true)
    {
        var sets = new List<string>();
        if (lower) sets.Add(Lower);
        if (upper) sets.Add(Upper);
        if (digits) sets.Add(Digits);
        if (symbols) sets.Add(Symbols);
        if (sets.Count == 0) sets.Add(Lower);
        length = Math.Clamp(length, Math.Max(4, sets.Count), 128);

        var all = string.Concat(sets);
        var chars = new List<char>(length);
        foreach (var set in sets) chars.Add(set[RandomNumberGenerator.GetInt32(set.Length)]); // her seçilen türden en az bir tane
        while (chars.Count < length) chars.Add(all[RandomNumberGenerator.GetInt32(all.Length)]);

        for (var i = chars.Count - 1; i > 0; i--) // Fisher-Yates karıştırma
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }
        return new string(chars.ToArray());
    }

    /// <summary>0 (çok zayıf) .. 4 (güçlü). Uzunluk ve karakter çeşitliliğine bakan, kaba bir tahmin.</summary>
    public static int Strength(string password)
    {
        if (string.IsNullOrEmpty(password)) return 0;
        var kinds = 0;
        if (password.Any(char.IsLower)) kinds++;
        if (password.Any(char.IsUpper)) kinds++;
        if (password.Any(char.IsDigit)) kinds++;
        if (password.Any(c => !char.IsLetterOrDigit(c))) kinds++;
        if (password.Distinct().Count() <= 2) return 0; // "aaaaaaaa" gibi
        var score = password.Length switch { < 8 => 0, < 12 => 1, < 16 => 2, < 20 => 3, _ => 4 };
        if (kinds <= 1 && score > 1) score--;
        if (kinds >= 3 && score < 4 && password.Length >= 12) score++;
        return Math.Clamp(score, 0, 4);
    }

    /// <summary>Başka bir kayıtla aynı şifreyi kullanan kayıtların kimlikleri.</summary>
    public static HashSet<string> FindReused(IEnumerable<VaultEntry> entries)
        => entries.Where(e => e.Password.Length > 0)
                  .GroupBy(e => e.Password)
                  .Where(g => g.Count() > 1)
                  .SelectMany(g => g.Select(e => e.Id))
                  .ToHashSet();
}

/// <summary>Yanlış ana parola denemelerine karşı merkezî bekleme sayacı (pencere/panel kapanınca sıfırlanmaz).</summary>
public sealed class UnlockThrottle
{
    private readonly object _gate = new();
    private int _failedAttempts;
    private DateTime _nextAllowedUtc = DateTime.MinValue;

    public TimeSpan RetryRemaining(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        lock (_gate)
        {
            var remaining = _nextAllowedUtc - now;
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    public void RecordFailure(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        lock (_gate)
        {
            _failedAttempts++;
            if (_failedAttempts >= 3)
                _nextAllowedUtc = now.AddSeconds(Math.Min(30, 1 << Math.Min(_failedAttempts - 3, 5)));
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _failedAttempts = 0;
            _nextAllowedUtc = DateTime.MinValue;
        }
    }
}
