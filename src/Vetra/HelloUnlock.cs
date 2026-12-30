using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;

namespace Vetra;

/// <summary>
/// Kasayı ana parola yerine Windows PIN'i / parmak izi (Windows Hello) ile açmak için.
/// Kasa dosyası eskisi gibi ana parolayla şifreli kalır; bu sınıf yalnızca kasa anahtarını, bilgisayarın güvenlik çipine (TPM)
/// bağlı ve dışarı çıkmayan bir Hello anahtarıyla mühürleyip bu bilgisayarda saklar. Mühürlü kayıt başka bilgisayarda
/// işe yaramaz, bu bilgisayarda da PIN sorulmadan açılamaz.
/// </summary>
public static class HelloUnlock
{
    private const string OldCredentialName = "VetraVault";
    /// <summary>Çipteki anahtarın adı veri klasörüne özeldir. Tek ad kullanılırken ikinci profilde PIN'i açmak birincinin anahtarını silip onu kilitli bırakıyordu.</summary>
    private static string NewCredentialName => "VetraVault-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(AppData.Folder).ToLowerInvariant())))[..16];
    private const string FormatName = "vetra-hello";
    private const int FormatVersion = 1;
    private static readonly byte[] Challenge = Encoding.UTF8.GetBytes("vetra-vault-unlock-challenge-v1");

    private sealed class FileModel
    {
        public string Format { get; set; } = FormatName;
        public int Version { get; set; } = FormatVersion;
        public string Nonce { get; set; } = "";
        public string Ciphertext { get; set; } = "";
        public string Tag { get; set; } = "";
        /// <summary>Çipteki anahtarın adı; eski kayıtlarda yoktur.</summary>
        public string? Credential { get; set; }
    }

    private static string FilePath => Path.Combine(AppData.Folder, "vault.hello");

    public static bool IsEnrolled => File.Exists(FilePath);

    public static async Task<bool> IsAvailableAsync()
    {
        try { return await KeyCredentialManager.IsSupportedAsync(); }
        catch { return false; }
    }

    /// <summary>Sızdırma kaydını siler (Hello ile açmayı kapatır, ya da ana parola değişince eski kayıt geçersiz olur).</summary>
    public static void Disable()
    {
        var name = OldCredentialName;
        try { name = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(FilePath))?.Credential ?? OldCredentialName; } catch { name = NewCredentialName; }
        try { File.Delete(FilePath); } catch { }
        try { _ = KeyCredentialManager.DeleteAsync(name); } catch { }
    }

    /// <summary>Kasa açıkken çağrılır: Windows PIN'i sorulur, kasa anahtarı mühürlenip kaydedilir.</summary>
    public static async Task<bool> EnrollAsync(PasswordVault vault)
    {
        if (!vault.IsUnlocked) return false;
        byte[]? vaultKey = null;
        byte[]? wrapKey = null;
        try
        {
            var created = await KeyCredentialManager.RequestCreateAsync(NewCredentialName, KeyCredentialCreationOption.ReplaceExisting);
            if (created.Status != KeyCredentialStatus.Success) return false;

            wrapKey = await DeriveWrapKeyAsync(created.Credential);
            if (wrapKey is null) { Disable(); return false; }

            vaultKey = vault.CopyKeyForSealing();
            var nonce = RandomNumberGenerator.GetBytes(12);
            var cipher = new byte[vaultKey.Length];
            var tag = new byte[16];
            using (var aes = new AesGcm(wrapKey, 16)) aes.Encrypt(nonce, vaultKey, cipher, tag, Aad());

            Directory.CreateDirectory(AppData.Folder);
            var model = new FileModel { Nonce = Convert.ToBase64String(nonce), Ciphertext = Convert.ToBase64String(cipher), Tag = Convert.ToBase64String(tag), Credential = NewCredentialName };
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(model));
            File.Move(temp, FilePath, overwrite: true);
            return true;
        }
        catch
        {
            Disable();
            return false;
        }
        finally
        {
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
            if (wrapKey is not null) CryptographicOperations.ZeroMemory(wrapKey);
        }
    }

    /// <summary>
    /// Yeni kayıt gerçekten açılıyor mu? PIN bir kez daha sorulur ve çıkan anahtar kasanınkiyle karşılaştırılır. Başka giriş yolu silinmeden önce denenir.
    /// </summary>
    public static async Task<bool> ProveAsync(PasswordVault vault)
    {
        byte[]? sealedKey = null, own = null;
        try
        {
            sealedKey = await UnsealAsync();
            own = vault.CopyKeyForSealing();
            return sealedKey is not null && CryptographicOperations.FixedTimeEquals(sealedKey, own);
        }
        catch { return false; }
        finally
        {
            if (sealedKey is not null) CryptographicOperations.ZeroMemory(sealedKey);
            if (own is not null) CryptographicOperations.ZeroMemory(own);
        }
    }

    /// <summary>Windows PIN'i / parmak izi sorulur; doğrulanırsa kasa açılır. Başarısız ya da iptalde false (ana parola hep kullanılabilir).</summary>
    public static async Task<bool> UnlockAsync(PasswordVault vault)
    {
        if (vault.IsUnlocked) return true;
        if (!IsEnrolled || !vault.Exists) return false;
        byte[]? vaultKey = null;
        try
        {
            vaultKey = await UnsealAsync();
            return vaultKey is not null && vault.TryUnlockWithKey(vaultKey);
        }
        catch { return false; }
        finally
        {
            if (vaultKey is not null) CryptographicOperations.ZeroMemory(vaultKey);
        }
    }

    /// <summary>Mühürlü kasa anahtarını çözer; PIN / parmak izi sorulur. İptalde ya da hatada null.</summary>
    private static async Task<byte[]?> UnsealAsync()
    {
        byte[]? wrapKey = null;
        try
        {
            var model = JsonSerializer.Deserialize<FileModel>(File.ReadAllText(FilePath));
            if (model is null || model.Format != FormatName || model.Version != FormatVersion) return null;
            var nonce = Convert.FromBase64String(model.Nonce);
            var cipher = Convert.FromBase64String(model.Ciphertext);
            var tag = Convert.FromBase64String(model.Tag);
            if (nonce.Length != 12 || tag.Length != 16 || cipher.Length != 32) return null;

            var opened = await KeyCredentialManager.OpenAsync(model.Credential ?? OldCredentialName);
            if (opened.Status != KeyCredentialStatus.Success) return null;

            wrapKey = await DeriveWrapKeyAsync(opened.Credential); // PIN / parmak izi burada sorulur
            if (wrapKey is null) return null;

            var vaultKey = new byte[32];
            using (var aes = new AesGcm(wrapKey, 16)) aes.Decrypt(nonce, cipher, tag, vaultKey, Aad());
            return vaultKey;
        }
        catch { return null; }
        finally
        {
            if (wrapKey is not null) CryptographicOperations.ZeroMemory(wrapKey);
        }
    }

    /// <summary>Hello anahtarı sabit bir meydan okumayı imzalar (RSA PKCS#1 imzası her seferinde aynıdır); imzadan sarma anahtarı türetilir.</summary>
    private static async Task<byte[]?> DeriveWrapKeyAsync(KeyCredential credential)
    {
        var result = await credential.RequestSignAsync(CryptographicBuffer.CreateFromByteArray(Challenge));
        if (result.Status != KeyCredentialStatus.Success) return null;
        CryptographicBuffer.CopyToByteArray(result.Result, out var signature);
        try
        {
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, signature, 32, salt: Encoding.UTF8.GetBytes("vetra-hello-salt"), info: Aad());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(signature);
        }
    }

    private static byte[] Aad() => Encoding.UTF8.GetBytes($"{FormatName}|{FormatVersion}");
}
