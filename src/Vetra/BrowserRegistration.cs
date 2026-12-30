namespace Vetra;

/// <summary>
/// Windows'un bağlantıları hangi Vetra.exe ile açacağına dair saf kararlar. Bir geliştirme ya da taşınabilir kopyada "varsayılan yap" denmişse
/// kayıt o kopyayı gösterir ve Vetra sonradan kurulsa da değişmezdi: bağlantılar aylar önceki sürümü, aynı profille açıyordu.
/// </summary>
public static class BrowserRegistration
{
    /// <summary>Kayıtlı komutun ("C:\...\Vetra.exe" "%1") çalıştırdığı dosya; anlaşılmazsa null.</summary>
    public static string? ExeOf(string? command)
    {
        command = command?.Trim();
        if (string.IsNullOrEmpty(command)) return null;
        if (command[0] == '"')
        {
            var end = command.IndexOf('"', 1);
            return end > 1 ? command[1..end] : null;
        }
        var exe = command.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe < 0 ? null : command[..(exe + 4)];
    }

    /// <summary>Kurulu Vetra açılırken kayıt başka bir kopyayı mı gösteriyor? Kayıt hiç yoksa dokunulmaz: Vetra kendini sormadan tarayıcı yapmaz.</summary>
    public static bool NeedsRepair(string? registeredCommand, string currentExe, string installedExe)
        => Same(currentExe, installedExe) && ExeOf(registeredCommand) is { } registered && !Same(registered, installedExe);

    /// <summary>Kaydedilecek dosya: kurulu bir Vetra varsa her zaman o, yoksa çalışan kopya.</summary>
    public static string TargetExe(string currentExe, string installedExe, bool installedExists) => installedExists ? installedExe : currentExe;

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
