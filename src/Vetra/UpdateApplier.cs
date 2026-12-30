using System.Diagnostics;
using System.IO;

namespace Vetra;

/// <summary>
/// "Vetra.exe --apply-update --wait-pid=N [--relaunch]": hazırlanmış yeni paketin kendi Vetra.exe'si çalıştırır. Pencere ve Chromium açılmaz.
/// Eski Vetra (ve Chromium yardımcıları) kapanana kadar bekler, dosyaları kurulu klasöre kopyalar (kilit için birkaç deneme),
/// istenirse yeni sürümü başlatır ve hazırlık klasörünü siler. Yalnızca "Updates\&lt;sürüm&gt;\pkg" içinden ve kurulu bir Vetra varken çalışır.
/// </summary>
internal static class UpdateApplier
{
    public static bool IsApplyMode(string[] args) => args.Any(a => a.Equals("--apply-update", StringComparison.OrdinalIgnoreCase));

    public static int Run(string[] args)
    {
        try
        {
            var self = Environment.ProcessPath;
            // Güvenlik: yalnızca hazırlık klasöründeki kopya çalışır; kurulu kopyanın kendini güncellemesi anlamsızdır.
            if (self is null || Updater.IsInstalledCopy(self, Installer.InstalledExe) || !File.Exists(Installer.InstalledExe)) return 2;
            var pkgDir = Path.GetDirectoryName(Path.GetFullPath(self));
            var verDir = pkgDir is null ? null : Path.GetDirectoryName(pkgDir);
            if (pkgDir is null || verDir is null || !Path.GetFileName(pkgDir).Equals("pkg", StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(Path.GetDirectoryName(verDir) ?? "").Equals("Updates", StringComparison.OrdinalIgnoreCase)) return 2;

            var relaunch = args.Any(a => a.Equals("--relaunch", StringComparison.OrdinalIgnoreCase));
            var pidArg = args.FirstOrDefault(a => a.StartsWith("--wait-pid=", StringComparison.OrdinalIgnoreCase));
            if (pidArg is not null && int.TryParse(pidArg["--wait-pid=".Length..], out var pid) && pid > 0)
            {
                try { using var old = Process.GetProcessById(pid); old.WaitForExit(15000); } catch { /* zaten kapanmış */ }
            }

            // Chromium yardımcıları da Vetra.exe adını taşır; dosyalar kilitli kalmasın diye hepsinin kapanması beklenir.
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (Installer.IsInstalledCopyRunning() && DateTime.UtcNow < deadline) Thread.Sleep(300);
            if (Installer.IsInstalledCopyRunning()) return 3; // hâlâ açık: dosyalara dokunma, sonraki açılışta yeniden sorulur

            var ok = false;
            for (var attempt = 0; attempt < 5 && !ok; attempt++)
            {
                try { Installer.InstallSilent(); ok = true; }
                catch { Thread.Sleep(1000); }
            }

            // Kurulamasa da Vetra yeniden açılır: "yeniden başlat" diyen kullanıcı tarayıcısız kalmasın, hazır güncelleme orada yeniden sorulur.
            if (relaunch)
            {
                try { Process.Start(new ProcessStartInfo(Installer.InstalledExe) { UseShellExecute = true }); } catch { }
            }
            if (ok) ScheduleCleanup(verDir);
            return ok ? 0 : 1;
        }
        catch { return 1; }
    }

    /// <summary>Bu işlem hazırlık klasöründen çalıştığı için klasörü kendisi silemez; kapandıktan sonra silinmesi için gecikmeli bir komut başlatır.</summary>
    private static void ScheduleCleanup(string verDir)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c ping -n 6 127.0.0.1 >nul & rmdir /s /q \"{verDir}\"") { CreateNoWindow = true, UseShellExecute = false };
            Process.Start(psi);
        }
        catch { }
    }
}
