using System.IO;

namespace Vetra;

/// <summary>
/// Kurulu klasörü yenisiyle bir anda değiştirir. Dosyalar tek tek üzerine yazılırken Vetra açılırsa yarısı eski, yarısı yeni bir kurulum kalabiliyordu.
/// Yeni sürüm yanda ("Vetra.yeni") tamamlanır, sonra iki klasörün adı değişir: ya tamamı eski kalır ya tamamı yeni olur.
/// </summary>
public static class FolderSwap
{
    public static string FreshOf(string target) => target.TrimEnd('\\', '/') + ".yeni";
    public static string OldOf(string target) => target.TrimEnd('\\', '/') + ".eski";

    /// <param name="fill">Yeni sürümün dosyalarını verilen boş klasöre koyar.</param>
    /// <returns>false: klasör kullanımda, değiştirilemedi; eski kurulum olduğu gibi duruyor.</returns>
    public static bool Replace(string target, Action<string> fill, int attempts = 15, int waitMs = 200)
    {
        string fresh = FreshOf(target), old = OldOf(target);
        Recover(target);
        Delete(fresh);
        try
        {
            Directory.CreateDirectory(fresh);
            fill(fresh);
            for (var i = 0; ; i++)
            {
                if (TrySwap(target, fresh, old)) break;
                if (i + 1 >= attempts) return false;
                Thread.Sleep(waitMs); // virüs taraması yeni kopyalanan dosyayı bir an tutuyor olabilir
            }
        }
        finally { Delete(fresh); }
        Delete(old);
        return true;
    }

    /// <summary>Tam ad değişirken bilgisayar kapandıysa eski kurulum geri konur.</summary>
    public static void Recover(string target)
    {
        var old = OldOf(target);
        if (!Directory.Exists(old)) return;
        if (Directory.Exists(target)) Delete(old);
        else Directory.Move(old, target);
    }

    private static bool TrySwap(string target, string fresh, string old)
    {
        var moved = false;
        try
        {
            if (Directory.Exists(target))
            {
                Directory.Move(target, old);
                moved = true;
                // Windows, içinden program çalışan klasörün de adını değiştirir. Bu andan sonra eski yerden yeni bir şey başlatılamaz;
                // daha önce başlamış olan varsa klasör hemen geri konur, yoksa dosyaları altından silinirdi.
                if (Running(old)) throw new IOException("klasör kullanımda");
            }
            Directory.Move(fresh, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (moved && !Directory.Exists(target)) Directory.Move(old, target);
            return false;
        }
    }

    /// <summary>Klasördeki programlardan biri çalışıyor mu? Çalışan programın dosyası yazmak için açılamaz.</summary>
    private static bool Running(string folder)
    {
        foreach (var exe in Directory.EnumerateFiles(folder, "*.exe"))
        {
            try { using var _ = new FileStream(exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }
        return false;
    }

    private static void Delete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { /* bir sonraki kurulumda yeniden denenir */ }
    }
}
