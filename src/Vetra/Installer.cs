using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Vetra;

/// <summary>
/// Kurulum ve kaldırma. Kurulum dosyası, Vetra'nın kendisidir: adı "Vetra Kurulum.exe" (ya da "--install" ile açılırsa)
/// kendini bu kullanıcı için %LOCALAPPDATA%\Programs\Vetra klasörüne kopyalar, Başlat menüsü (isteğe bağlı masaüstü)
/// kısayolu ve "Uygulamalar ve özellikler" kaydını ekler. Yönetici izni gerekmez. "--uninstall" ile kaldırır.
/// </summary>
public static class Installer
{
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Vetra";

    public static string InstallDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Vetra");
    public static string InstalledExe => Path.Combine(InstallDir, "Vetra.exe");
    private static string StartMenuLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Vetra.lnk");
    private static string DesktopLink => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Vetra.lnk");

    /// <summary>"install", "uninstall" ya da null (normal tarayıcı açılışı).</summary>
    public static string? ModeFor(string[] args)
    {
        if (args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase))) return "uninstall";
        if (args.Any(a => a.Equals("--install", StringComparison.OrdinalIgnoreCase))) return "install";
        var name = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? "").ToLowerInvariant();
        return name.Contains("kurulum") || name.Contains("setup") ? "install" : null;
    }

    private static string Version => typeof(Installer).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0";

    private static IEnumerable<Process> RunningInstalled()
        => Process.GetProcessesByName("Vetra").Where(p =>
        {
            try { return p.Id != Environment.ProcessId && string.Equals(p.MainModule?.FileName, InstalledExe, StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        });

    public static void Install(bool desktopShortcut, string? language = null)
    {
        ThrowIfRunning();
        try { Environment.CurrentDirectory = Path.GetTempPath(); } catch { } // kurulu klasörden başlatıldıysa klasörü tutmasın
        var source = Environment.ProcessPath ?? throw new InvalidOperationException("Kurulum dosyasının yeri bulunamadı.");
        var sourceDir = Path.GetDirectoryName(Path.GetFullPath(source)) ?? throw new InvalidOperationException("Kaynak klasör bulunamadı.");
        var targetDir = Path.GetFullPath(InstallDir);

        // CEF çalışma zamanı dosyalarını (libcef.dll, icudtl.dat, locales\, alt süreçler vb.) kurulum klasörüne kopyala.
        void Fill(string folder)
        {
            CopyRuntimeTree(sourceDir, folder, Path.GetFileName(source));
            File.Copy(source, Path.Combine(folder, Path.GetFileName(InstalledExe)), overwrite: true);
        }
        if (!string.Equals(sourceDir, targetDir, StringComparison.OrdinalIgnoreCase))
        {
            var swapped = false;
            try { swapped = FolderSwap.Replace(targetDir, Fill); }
            catch (IOException) { /* iki sürüme birden yer yok */ }
            if (!swapped)
            {
                // Bu sırada Vetra açıldıysa hiçbir dosyaya dokunulmaz. Klasörü başka bir program tutuyorsa dosyalar eskisi gibi üzerine yazılır.
                ThrowIfRunning();
                Directory.CreateDirectory(targetDir);
                Fill(targetDir);
            }
        }

        if (language is "tr" or "en")
        {
            var prefs = Prefs.Load();
            prefs.Language = language;
            prefs.Save();
        }

        CreateShortcut(StartMenuLink, InstalledExe);
        if (desktopShortcut) CreateShortcut(DesktopLink, InstalledExe);
        else TryDelete(DesktopLink);

        long totalBytes = 0;
        try { totalBytes = Directory.EnumerateFiles(targetDir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length); }
        catch { totalBytes = new FileInfo(InstalledExe).Length; }

        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Vetra");
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Vetra");
        key.SetValue("DisplayIcon", $"\"{InstalledExe}\",0");
        key.SetValue("InstallLocation", InstallDir);
        key.SetValue("UninstallString", $"\"{InstalledExe}\" --uninstall");
        key.SetValue("URLInfoAbout", "https://github.com/Erne16/vetra");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(totalBytes / 1024), RegistryValueKind.DWord);
        try { DefaultBrowser.PointToInstalled(); } catch { /* kayıt düzeltilemese de kurulum tamamdır */ }
    }

    private static void ThrowIfRunning()
    {
        if (RunningInstalled().Any()) throw new InvalidOperationException(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "Vetra şu an açık. Kapatıp yeniden deneyin." : "Vetra is running. Close it and try again.");
    }

    /// <summary>
    /// Pencere açmadan güncelleme: yeni paketin dosyalarını kurulu klasöre kopyalar. Var olan masaüstü kısayolu ve dil ayarı korunur;
    /// "Uygulamalar ve özellikler" kaydındaki sürüm ve boyut güncellenir.
    /// </summary>
    public static void InstallSilent() => Install(desktopShortcut: File.Exists(DesktopLink), language: null);

    /// <summary>Kurulu klasördeki Vetra.exe'yi kullanan işlem (ana ya da Chromium yardımcısı) kaldı mı? (kendisi hariç)</summary>
    public static bool IsInstalledCopyRunning() => RunningInstalled().Any();

    private static void CopyRuntimeTree(string srcRoot, string dstRoot, string sourceExeName)
    {
        foreach (var dir in Directory.EnumerateDirectories(srcRoot, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(dir);
            if (name.Equals("CefCache", StringComparison.OrdinalIgnoreCase) ||
                name.Equals("PocCache", StringComparison.OrdinalIgnoreCase))
                continue;
            var rel = Path.GetRelativePath(srcRoot, dir);
            Directory.CreateDirectory(Path.Combine(dstRoot, rel));
        }
        foreach (var file in Directory.EnumerateFiles(srcRoot, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(srcRoot, file);
            if (rel.StartsWith("CefCache" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
                rel.StartsWith("PocCache" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;
            var ext = Path.GetExtension(file);
            if (ext.Equals(".pdb", StringComparison.OrdinalIgnoreCase) || ext.Equals(".xml", StringComparison.OrdinalIgnoreCase))
                continue;
            var fname = Path.GetFileName(file);
            if (fname.Equals("crash.log", StringComparison.OrdinalIgnoreCase) ||
                fname.Equals("cef_debug.log", StringComparison.OrdinalIgnoreCase) ||
                fname.Equals(sourceExeName, StringComparison.OrdinalIgnoreCase))
                continue;
            var dest = Path.Combine(dstRoot, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }

    public static void Uninstall(bool deleteUserData)
    {
        if (RunningInstalled().Any()) throw new InvalidOperationException(System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "Vetra şu an açık. Kapatıp yeniden deneyin." : "Vetra is running. Close it and try again.");
        TryDelete(StartMenuLink);
        TryDelete(DesktopLink);
        foreach (var path in new[] { UninstallKey, @"Software\Clients\StartMenuInternet\Vetra", @"Software\Classes\VetraHTML" })
            try { Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false); } catch { }
        try { using var reg = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", writable: true); reg?.DeleteValue("Vetra", false); } catch { }
        try { AppState.DisarmDecoysSync(); } catch { }

        // Veriler yalnızca standart klasörse (%LOCALAPPDATA%\Vetra) silinir; VETRA_DATA ile verilen özel klasöre dokunulmaz.
        if (deleteUserData && SafePaths.IsStandardDataFolder(AppData.Folder))
            try { Directory.Delete(AppData.Folder, recursive: true); } catch { }

        // Çalışan dosya kendini silemez: kapandıktan birkaç saniye sonra klasörü ayrı, görünmez bir komut siler.
        if (Directory.Exists(InstallDir))
        {
            var psi = new ProcessStartInfo("cmd.exe", $"/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"{InstallDir}\" & rmdir /s /q \"{FolderSwap.OldOf(InstallDir)}\" & rmdir /s /q \"{FolderSwap.FreshOf(InstallDir)}\"")
            { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden };
            Process.Start(psi);
        }
    }

    private static void TryDelete(string file) { try { if (File.Exists(file)) File.Delete(file); } catch { } }

    private static void CreateShortcut(string linkPath, string target)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Kısayol oluşturulamadı.");
        dynamic shell = Activator.CreateInstance(type)!;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(linkPath)!);
            dynamic link = shell.CreateShortcut(linkPath);
            link.TargetPath = target;
            link.WorkingDirectory = Path.GetDirectoryName(target);
            link.IconLocation = target + ",0";
            link.Description = "Vetra: gizlilik odaklı tarayıcı";
            link.Save();
            Marshal.FinalReleaseComObject(link);
        }
        finally { Marshal.FinalReleaseComObject(shell); }
    }
}

/// <summary>Kurulum / kaldırma penceresi (Windows dili Türkçe değilse İngilizce).</summary>
public sealed class InstallerWindow : Window
{
    public InstallerWindow(string mode)
    {
        var install = mode == "install";
        var tr = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";
        string? chosenLang = null;

        Width = 480;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Style = (Style)Application.Current.FindResource("AppWindow");
        // Tek tık kurulum dosyasından açılınca pencere arkada kalıyordu: açılınca öne alınır.
        ContentRendered += (_, _) => { try { Activate(); Topmost = true; Topmost = false; Focus(); } catch { } };

        void BuildUi()
        {
            string T(string turkish, string english) => tr ? turkish : english;
            Title = install ? T("Vetra Kurulum", "Vetra Setup") : T("Vetra'yı kaldır", "Uninstall Vetra");

            Brush Res(string k) => (Brush)Application.Current.FindResource(k);
            var root = new StackPanel { Margin = new Thickness(32, 24, 32, 28) };

            var header = new DockPanel();
            var langBtn = new Button
            {
                Content = tr ? "TR | EN" : "EN | TR",
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Top,
                ToolTip = tr ? "Switch installer language to English" : "Kurulum dilini Türkçe yap",
            };
            DockPanel.SetDock(langBtn, Dock.Right);
            langBtn.Click += (_, _) => { tr = !tr; chosenLang = tr ? "tr" : "en"; BuildUi(); };
            header.Children.Add(langBtn);
            header.Children.Add(new Image { Source = ThemeManager.LogoImage(((SolidColorBrush)Res("BgFrame")).Color), Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left });
            root.Children.Add(header);

            root.Children.Add(new TextBlock { Text = install ? T("Vetra'yı kur", "Install Vetra") : T("Vetra'yı kaldır", "Uninstall Vetra"), FontSize = 24, Margin = new Thickness(0, 14, 0, 6), Foreground = Res("Fg") });
            if (!install)
                root.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("FgMuted"), FontSize = 13.5, Text = T("Vetra bu bilgisayardan kaldırılacak.", "Vetra will be removed from this computer.") });

            var option1 = new CheckBox { Margin = new Thickness(0, 18, 0, 0), IsChecked = install, Foreground = Res("Fg") };
            option1.Content = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = install ? T("Masaüstüne kısayol koy", "Create a desktop shortcut")
                               : T("Verilerimi de sil (geçmiş, yer imleri, ayarlar ve kayıtlı şifreler). Geri alınamaz.",
                                   "Also delete my data (history, bookmarks, settings and password vault). This cannot be undone."),
            };
            root.Children.Add(option1);
            var option2 = new CheckBox { Margin = new Thickness(0, 10, 0, 0), IsChecked = true, Foreground = Res("Fg"), Content = T("Bitince Vetra'yı aç", "Launch Vetra when done"), Visibility = install ? Visibility.Visible : Visibility.Collapsed };
            root.Children.Add(option2);

            var status = new TextBlock { Margin = new Thickness(0, 16, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = Res("FgMuted"), Visibility = Visibility.Collapsed };
            root.Children.Add(status);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 22, 0, 0) };
            var go = new Button { Content = install ? T("Kur", "Install") : T("Kaldır", "Uninstall"), IsDefault = true, Padding = new Thickness(26, 9, 26, 9) };
            var cancel = new Button { Content = T("Vazgeç", "Cancel"), IsCancel = true, Padding = new Thickness(22, 9, 22, 9), Margin = new Thickness(10, 0, 0, 0) };
            buttons.Children.Add(go);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            Content = root;

            cancel.Click += (_, _) => Close();
            go.Click += async (_, _) =>
            {
                go.IsEnabled = cancel.IsEnabled = option1.IsEnabled = option2.IsEnabled = langBtn.IsEnabled = false;
                status.Visibility = Visibility.Visible;
                status.Foreground = Res("FgMuted");
                status.Text = install ? T("Kuruluyor…", "Installing…") : T("Kaldırılıyor…", "Uninstalling…");
                var check1 = option1.IsChecked == true;
                var launch = option2.IsChecked == true;
                try
                {
                    if (install)
                    {
                        await Task.Run(() => Installer.Install(check1, chosenLang));
                        // Çalışma klasörü kurulu klasör olur: Vetra geçici klasörü tutmasın, kurulum bitince silinebilsin.
                        if (launch) { Process.Start(new ProcessStartInfo(Installer.InstalledExe) { UseShellExecute = true, WorkingDirectory = Installer.InstallDir }); Close(); return; }
                        status.Text = T("Vetra kuruldu.", "Vetra is installed.");
                    }
                    else
                    {
                        await Task.Run(() => Installer.Uninstall(check1));
                        status.Text = T("Vetra kaldırıldı.", "Vetra has been uninstalled.");
                    }
                    cancel.Content = T("Kapat", "Close");
                    cancel.IsEnabled = true;
                    cancel.IsDefault = true;
                }
                catch (Exception ex)
                {
                    status.Foreground = Res("Danger");
                    status.Text = ex.Message;
                    go.IsEnabled = cancel.IsEnabled = option1.IsEnabled = option2.IsEnabled = langBtn.IsEnabled = true;
                }
            };
        }

        BuildUi();
    }
}
