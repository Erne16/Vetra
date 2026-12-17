using System.IO;

namespace Vetra;

/// <summary>Silme/çalıştırma gibi tehlikeli işlemlerden önce yolların beklenen klasörlerin altında olduğunu denetler.</summary>
public static class SafePaths
{
    /// <summary>
    /// <paramref name="path"/>, <paramref name="root"/> klasörünün KESİN altında mı (kendisi hariç)? ".." ve göreli parçalar
    /// çözülür; benzer adlı kardeş klasörler ("Vetra" ile "VetraEski") ayırt edilir.
    /// </summary>
    public static bool IsStrictlyUnder(string? path, string? root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        try
        {
            var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return full.Length > rootFull.Length && full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Uygulamanın kendi veri klasörü mü? Yalnızca %LOCALAPPDATA%\Vetra, VetraCef (ya da eski adı) kabul edilir; özel (VETRA_DATA) klasörler değil.</summary>
    public static bool IsStandardDataFolder(string folder)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var leaf = Path.GetFileName(folder.TrimEnd('\\', '/'));
        return IsStrictlyUnder(folder, local) &&
               (string.Equals(leaf, "Vetra", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "VetraCef", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(leaf, "Tarayici", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>İndirilen dosyayı açmadan önce uyarılması gereken (çalıştırılabilir / betik / makrolu) türler.</summary>
    public static readonly HashSet<string> RiskyExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".appx", ".bat", ".cmd", ".com", ".scr", ".ps1", ".vbs", ".vbe", ".js", ".jse",
        ".wsf", ".wsh", ".hta", ".jar", ".lnk", ".url", ".reg", ".dll", ".cpl", ".msc", ".msp", ".application",
        ".docm", ".xlsm", ".pptm",
    };

    public static bool IsRisky(string? file) => !string.IsNullOrEmpty(file) && RiskyExtensions.Contains(Path.GetExtension(file));
}
