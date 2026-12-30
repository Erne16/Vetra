using System.Windows;

namespace Vetra;

/// <summary>
/// Kasayı ana parola yerine Windows ile açma: Windows Hello (TPM) varsa o, yoksa Windows'un kendi giriş penceresi (PIN/şifre).
/// Kasa dosyası her iki durumda da ana parolayla şifreli kalır.
/// </summary>
public static class QuickUnlock
{
    public static bool IsEnrolled => HelloUnlock.IsEnrolled || WindowsLogonUnlock.IsEnrolled;

    /// <summary>Son başarısızlığın kısa açıklaması ("iptal edildi", "Windows doğrulamadı (1326)" …).</summary>
    public static string LastError => HelloUnlock.IsEnrolled ? "" : WindowsLogonUnlock.LastError;

    /// <summary>Yalnızca kimlik doğrulama (ör. düz metin dışa aktarmadan önce): Windows PIN'i / Hello sorulur.</summary>
    public static Task<bool> VerifyUserAsync(string message) => WindowsLogonUnlock.VerifyAsync(message);

    /// <summary>Kasa anahtarı değişti: Windows hesabı kaydı yeniden mühürlenir; Hello kaydı PIN gerektirdiği için kapatılır.</summary>
    public static void OnKeyRotated(byte[] newKey)
    {
        WindowsLogonUnlock.Reseal(newKey);
        if (HelloUnlock.IsEnrolled) HelloUnlock.Disable();
    }

    public static void Disable()
    {
        HelloUnlock.Disable();
        WindowsLogonUnlock.Disable();
    }

    public static async Task<bool> UnlockAsync(PasswordVault vault)
        => HelloUnlock.IsEnrolled ? await HelloUnlock.UnlockAsync(vault) : await WindowsLogonUnlock.UnlockAsync(vault);

    /// <summary>Şifreler hâlâ zayıf yolla (Windows hesabı) açılıyor, ama bu bilgisayarda artık çipe bağlı PIN var mı?</summary>
    public static async Task<bool> CanUpgradeAsync()
        => WindowsLogonUnlock.IsEnrolled && (HelloUnlock.IsEnrolled || await HelloUnlock.IsAvailableAsync());

    /// <summary>
    /// Zayıf yoldan çipe bağlı PIN'e geçer. Eski kayıt ancak yeni yolun gerçekten açtığı görüldükten sonra silinir; bir şey olmazsa her şey eskisi gibi kalır.
    /// </summary>
    public static async Task<bool> UpgradeAsync(PasswordVault vault)
    {
        if (!vault.IsUnlocked || !WindowsLogonUnlock.IsEnrolled) return false;
        if (!await HelloUnlock.EnrollAsync(vault)) return false;
        if (!await HelloUnlock.ProveAsync(vault)) { HelloUnlock.Disable(); return false; }
        WindowsLogonUnlock.Disable();
        return true;
    }

    /// <summary>Hello varsa güçlü yol; yoksa kullanıcıya sınırı açıkça söyleyip onay alınır.</summary>
    public static async Task<bool> EnrollAsync(PasswordVault vault)
    {
        if (await HelloUnlock.IsAvailableAsync()) return await HelloUnlock.EnrollAsync(vault);

        var answer = Msg.Show(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive),
            Loc.T("Şifreleriniz Windows'un giriş penceresiyle açılacak. Bu bilgisayarda PIN'i koruyan güvenlik parçası olmadığı için bilmeniz gereken bir sınır var: ") +
            "\n\n" +
            Loc.T("• Şifre dosyanız çalınırsa başka bilgisayarda açılamaz.\n") +
            Loc.T("• Ancak bu bilgisayara giren zararlı bir program, PIN sormadan şifrelerinizi okuyabilir.\n\n") +
            Loc.T("Daha güçlü koruma için sonradan ana parola ekleyebilirsiniz. Devam edilsin mi?"),
            Loc.T("Vetra"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return answer == MessageBoxResult.Yes && await WindowsLogonUnlock.EnrollAsync(vault);
    }
}
