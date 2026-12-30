using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Vetra;

/// <summary>
/// Vetra'yı Windows'a tarayıcı olarak tanıtır (yalnızca bu kullanıcı için, HKCU). Windows 10/11 uygulamaların kendini
/// varsayılan yapmasına izin vermez: kayıttan sonra Windows'un "Varsayılan uygulamalar" sayfası açılır, seçimi kullanıcı yapar.
/// </summary>
public static class DefaultBrowser
{
    private const string ProgId = "VetraHTML";
    private const string AppKey = @"Software\Clients\StartMenuInternet\Vetra";

    private static string ExePath => Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;

    public static bool IsDefault()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            return string.Equals(key?.GetValue("ProgId") as string, ProgId, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Kurulu Vetra açılırken: kayıt eski ya da taşınmış bir kopyayı gösteriyorsa kurulu olana çevrilir. Kayıt yoksa hiçbir şey yapılmaz.</summary>
    public static void RepairRegistration()
    {
        try { if (BrowserRegistration.NeedsRepair(RegisteredCommand(), ExePath, Installer.InstalledExe)) Register(); }
        catch { /* düzeltilemezse Ayarlar'dan yeniden varsayılan yapılabilir */ }
    }

    private static string? RegisteredCommand()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ProgId + @"\shell\open\command");
        return key?.GetValue("") as string;
    }

    /// <summary>Kurulumdan sonra: daha önce tarayıcı olarak kaydedilmişse kayıt kurulu kopyayı göstersin.</summary>
    public static void PointToInstalled() { if (RegisteredCommand() is not null) Register(); }

    public static void Register()
    {
        var exe = BrowserRegistration.TargetExe(ExePath, Installer.InstalledExe, File.Exists(Installer.InstalledExe));
        var command = $"\"{exe}\" \"%1\"";

        using (var prog = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
        {
            prog.SetValue("", "Vetra HTML Belgesi");
            using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
            using (var open = prog.CreateSubKey(@"shell\open\command")) open.SetValue("", command);
            using (var app = prog.CreateSubKey("Application"))
            {
                app.SetValue("ApplicationName", "Vetra");
                app.SetValue("ApplicationDescription", "Gizlilik odaklı tarayıcı");
            }
        }

        using (var client = Registry.CurrentUser.CreateSubKey(AppKey))
        {
            client.SetValue("", "Vetra");
            using (var icon = client.CreateSubKey("DefaultIcon")) icon.SetValue("", $"\"{exe}\",0");
            using (var open = client.CreateSubKey(@"shell\open\command")) open.SetValue("", $"\"{exe}\"");
            using var caps = client.CreateSubKey("Capabilities");
            caps.SetValue("ApplicationName", "Vetra");
            caps.SetValue("ApplicationDescription", "Gizlilik odaklı, açık kaynaklı tarayıcı");
            caps.SetValue("ApplicationIcon", $"\"{exe}\",0");
            using (var urls = caps.CreateSubKey("URLAssociations"))
            {
                urls.SetValue("http", ProgId);
                urls.SetValue("https", ProgId);
            }
            using (var files = caps.CreateSubKey("FileAssociations"))
            {
                foreach (var ext in new[] { ".htm", ".html", ".xhtml", ".svg", ".pdf" }) files.SetValue(ext, ProgId);
            }
            using (var menu = caps.CreateSubKey("StartMenu")) menu.SetValue("StartMenuInternet", "Vetra");
        }

        using (var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            registered.SetValue("Vetra", AppKey + @"\Capabilities");

        SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Windows'un varsayılan uygulamalar sayfasını Vetra'ya odaklı açar (Windows 11); olmazsa genel sayfa.</summary>
    public static void OpenWindowsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=Vetra") { UseShellExecute = true }); }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { }
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
}

/// <summary>
/// Tek örnek: Vetra zaten açıksa, yeni açılış (ör. başka bir uygulamadan tıklanan bağlantı) adresi açık olana iletir ve kapanır.
/// </summary>
public static class SingleInstance
{
    private static Mutex? _mutex;

    private static string Name
    {
        get
        {
            // Aynı veri klasörünü kullanan örnekler birleşir (test için ayrı klasörle açılanlar ayrı kalır).
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AppData.Folder.ToLowerInvariant())))[..16];
            return "Vetra-" + Environment.UserName + "-" + hash;
        }
    }

    /// <summary>Bu örnek ilk örnekse true. Değilse argümanları ilk örneğe gönderir ve false döner.</summary>
    public static bool Claim(string[] args)
    {
        _mutex = new Mutex(true, @"Local\" + Name, out var first);
        if (first) return true;
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.Out);
            pipe.Connect(2000);
            using var writer = new StreamWriter(pipe);
            writer.Write(string.Join("\n", args.Length == 0 ? new[] { "" } : args));
        }
        catch { /* ilk örnek yanıt vermiyorsa yapacak bir şey yok */ }
        return false;
    }

    /// <summary>Yeniden başlatma öncesi tek-örnek kilidini bırakır.</summary>
    public static void Release()
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        try { _mutex?.Dispose(); } catch { }
        _mutex = null;
    }

    /// <summary>İlk örnekte: diğer açılışlardan gelen adresleri dinler.</summary>
    public static void Listen(Action<string[]> received)
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(Name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None);
                    pipe.WaitForConnection();
                    using var reader = new StreamReader(pipe);
                    var text = reader.ReadToEnd();
                    if (text.Length > 64 * 1024) continue;
                    received(text.Split('\n', StringSplitOptions.RemoveEmptyEntries));
                }
                catch { Thread.Sleep(500); }
            }
        }) { IsBackground = true, Name = "Vetra tek örnek" };
        thread.Start();
    }

    /// <summary>Komut satırı argümanını açılabilir adrese çevirir (http/https ya da yerel dosya); değilse null.</summary>
    public static string? ToUrl(string arg)
    {
        arg = arg.Trim().Trim('"');
        if (arg.Length == 0 || arg.StartsWith('-')) return null;
        if (Uri.TryCreate(arg, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme is "http" or "https") return uri.AbsoluteUri;
            if (uri.IsFile && File.Exists(uri.LocalPath)) return uri.AbsoluteUri;
        }
        return File.Exists(arg) ? new Uri(Path.GetFullPath(arg)).AbsoluteUri : null;
    }
}
