using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Vetra;

/// <summary>
/// Sunucusuz, uçtan uca şifreli klasör eşitlemesi (OneDrive, Google Drive, Syncthing veya USB klasörü).
/// Klasöre yalnızca şifreli kasa (vetra-sync-vault.vetra) ve alt anahtarla şifreli yer imleri (vetra-sync-bookmarks.vetra) yazılır;
/// düz metin asla yazılmaz.
/// </summary>
public static class FolderSync
{
    public const string VaultFileName = "vetra-sync-vault.vetra";
    public const string BookmarksFileName = "vetra-sync-bookmarks.vetra";
    public const string DeletedFileName = "vetra-sync-deleted.vetra";
    public const string BookmarksKeyPurpose = "sync-bookmarks-v1";
    private const string BookmarksFormat = "vetra-sync-bookmarks";
    private const int BookmarksVersion = 1;

    private sealed class EncryptedBookmarksModel
    {
        public string Format { get; set; } = BookmarksFormat;
        public int Version { get; set; } = BookmarksVersion;
        public string Nonce { get; set; } = "";
        public string Ciphertext { get; set; } = "";
        public string Tag { get; set; } = "";
    }

    private static byte[] BookmarksAad() => Encoding.UTF8.GetBytes($"{BookmarksFormat}|{BookmarksVersion}");

    public static string SyncNow(PasswordVault vault, BookmarkStore bookmarks, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            throw new InvalidOperationException(Loc.T("Önce eşitleme klasörünü seçin."));
        if (!vault.IsUnlocked)
            throw new InvalidOperationException(Loc.T("Eşitlemek için önce şifrelerin kilidini açın."));
        if (!vault.HasPassword)
            throw new InvalidOperationException(Loc.T("Öbür bilgisayarda da açılabilmesi için önce bir ana parola ekleyin."));

        Directory.CreateDirectory(folder);
        var syncVaultPath = Path.Combine(folder, VaultFileName);
        var syncBookmarksPath = Path.Combine(folder, BookmarksFileName);
        var syncDeletedPath = Path.Combine(folder, DeletedFileName);

        int addedPass = 0, updatedPass = 0;
        var key = vault.CopyKeyForSealing();
        var bmKey = vault.DeriveSubKey(BookmarksKeyPurpose);
        try
        {
            // İki bilgisayarda silinenler önce uygulanır; yoksa klasörde duran eski kayıt "yeni" sanılıp geri gelirdi.
            var deleted = SyncDeletes.Merge(SyncDeletes.Load(), File.Exists(syncDeletedPath) ? Read<Dictionary<string, DateTime>>(syncDeletedPath, bmKey) : new());
            void DropDeleted(PasswordVault v)
            {
                foreach (var e in v.Entries.Where(e => SyncDeletes.IsDeleted(deleted, SyncDeletes.Password(e.Id), e.Modified)).ToList()) v.Remove(e.Id, record: false);
            }
            if (File.Exists(syncVaultPath))
            {
                var remoteVault = new PasswordVault(syncVaultPath);
                if (!remoteVault.TryUnlockWithKey(key))
                    throw new InvalidOperationException(Loc.T("Bu klasördeki şifreler başka bir ana parolayla kaydedilmiş. İki bilgisayarda aynı şifreleri kullanmak için birinde yedek alıp öbüründe açın."));
                DropDeleted(vault);
                DropDeleted(remoteVault);
                (addedPass, updatedPass) = vault.MergeEntries(remoteVault.Entries);
                var (rAdded, rUpdated) = remoteVault.MergeEntries(vault.Entries);
                if (rAdded + rUpdated == 0 && addedPass + updatedPass > 0)
                    vault.ExportEncrypted(syncVaultPath);
            }
            else
            {
                vault.ExportEncrypted(syncVaultPath);
            }

            var incomingBm = File.Exists(syncBookmarksPath)
                ? Read<List<BookmarkHtml.Item>>(syncBookmarksPath, bmKey)
                : new List<BookmarkHtml.Item>();
            incomingBm.RemoveAll(i => SyncDeletes.IsDeleted(deleted, SyncDeletes.Bookmark(i.Url), i.Added));
            bookmarks.RemoveDeleted(deleted);
            var (addedBm, _) = bookmarks.Import(incomingBm);

            var merged = bookmarks.Items.Select(i => new BookmarkHtml.Item(i.Folder, i.Title, i.Url, i.Time)).ToList();
            Write(syncBookmarksPath, bmKey, merged);
            Write(syncDeletedPath, bmKey, deleted);
            SyncDeletes.Save(deleted);

            return Loc.Fmt("Eşitleme tamamlandı: +{0} şifre, {1} güncellendi, +{2} yer imi.", addedPass, updatedPass, addedBm);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(bmKey);
        }
    }

    private static T Read<T>(string path, byte[] key) where T : new()
    {
        var model = JsonSerializer.Deserialize<EncryptedBookmarksModel>(File.ReadAllText(path))
            ?? throw new InvalidDataException("Eşitleme yer imi dosyası okunamadı.");
        if (model.Format != BookmarksFormat || model.Version != BookmarksVersion)
            throw new InvalidDataException("Bilinmeyen eşitleme yer imi biçimi.");
        var nonce = Convert.FromBase64String(model.Nonce);
        var cipher = Convert.FromBase64String(model.Ciphertext);
        var tag = Convert.FromBase64String(model.Tag);
        if (nonce.Length != 12 || tag.Length != 16) throw new CryptographicException("Geçersiz başlık.");
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain, BookmarksAad());
            return JsonSerializer.Deserialize<T>(plain) ?? new T();
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static void Write<T>(string path, byte[] key, T items)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(items);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        try
        {
            using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag, BookmarksAad());
        }
        finally { CryptographicOperations.ZeroMemory(plain); }

        var model = new EncryptedBookmarksModel
        {
            Nonce = Convert.ToBase64String(nonce),
            Ciphertext = Convert.ToBase64String(cipher),
            Tag = Convert.ToBase64String(tag),
        };
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(model));
        File.Move(temp, path, overwrite: true);
    }
}
