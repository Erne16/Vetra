using System.IO;

namespace Vetra;

/// <summary>
/// Başka tarayıcıdaki şifrelerin nasıl dışa aktarılacağı. Vetra o tarayıcının şifrelerini kendisi okumaz: yeni sürümler onları başka programlara kapalı tutar
/// ve bu korumayı aşmak şifre çalan programların işidir. Dosyayı kişi kendi tarayıcısından kaydeder.
/// Düğme adları Brave, Chrome ve Edge 159'un Türkçe arayüzünden alındı; tarayıcılar değişirse güncellenmelidir.
/// </summary>
public static class PasswordMove
{
    /// <param name="Exe">Windows'un "App Paths" listesindeki adı.</param>
    /// <param name="Address">Adres çubuğuna yazılınca şifre ayarlarını açan adres.</param>
    /// <param name="Export">O sayfada basılacak yer.</param>
    public sealed record Browser(string Name, string Exe, string Address, string Export);

    public static readonly IReadOnlyList<Browser> Browsers = new[]
    {
        new Browser("Brave", "brave.exe", "brave://password-manager/settings", "“Şifreleri dışa aktar” satırında “Dosyayı indir”e basın."),
        new Browser("Chrome", "chrome.exe", "chrome://password-manager/settings", "“Şifreleri dışa aktar” satırında “Dosyayı indir”e basın."),
        new Browser("Edge", "msedge.exe", "edge://settings/autofill/passwords", "“Parolalar”ın yanındaki üç noktaya, sonra “Parolaları dışarı aktar”a basın."),
        new Browser("Firefox", "firefox.exe", "about:logins", "Sağ üstteki üç noktaya, sonra “Parolaları dışa aktar”a basın."),
    };

    private const long MaxBytes = 20L * 1024 * 1024;

    public enum Result { Moved, NothingNew, NotPasswords }

    /// <summary>
    /// Dosyadaki şifreleri kasaya alır. İçinde şifre bulunmayan dosya "NotPasswords" döner: yanlış seçilmiş bir dosyanın silinmesi önerilmemelidir.
    /// </summary>
    public static (Result Result, int Added, int Updated, int Skipped) Import(PasswordVault vault, string path)
    {
        if (new FileInfo(path).Length > MaxBytes) return (Result.NotPasswords, 0, 0, 0);
        var (added, updated, skipped) = vault.ImportCsv(path);
        return (added + updated > 0 ? Result.Moved : skipped > 0 ? Result.NothingNew : Result.NotPasswords, added, updated, skipped);
    }
}
