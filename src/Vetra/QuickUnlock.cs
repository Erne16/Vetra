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

    /// <summary>Hello varsa güçlü yol; yoksa kullanıcıya sınırı açıkça söyleyip onay alınır.</summary>
    public static async Task<bool> EnrollAsync(PasswordVault vault)
    {
        if (await HelloUnlock.IsAvailableAsync()) return await HelloUnlock.EnrollAsync(vault);

        var answer = Msg.Show(Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive),
            Loc.T("Kasa Windows'un giriş penceresiyle (PIN ya da şifre) açılacak. Bu bilgisayarda Windows Hello (güvenlik çipi) olmadığı için bilmeniz gereken bir sınır var: ") +
            "\n\n" +
            Loc.T("• Kasa dosyanız çalınırsa başka bilgisayarda yine açılamaz.\n") +
            Loc.T("• Ancak bu bilgisayarda sizin hesabınızla çalışan bir zararlı yazılım, PIN sormadan kasayı açabilir.\n\n") +
            Loc.T("Daha güçlü koruma için kasaya sonradan ana parola ekleyebilirsiniz. Devam edilsin mi?"),
            Loc.T("Vetra"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        return answer == MessageBoxResult.Yes && await WindowsLogonUnlock.EnrollAsync(vault);
    }
}
