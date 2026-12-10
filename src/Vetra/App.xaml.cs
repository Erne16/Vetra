using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Vetra;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // Beklenmeyen hatalar tarayıcıyı sessizce kapatmasın: yerel bir günlüğe yazılır, kullanıcıya bildirilir.
        // Günlük hiçbir yere gönderilmez.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogCrash(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogCrash(args.Exception);
            args.SetObserved();
        };
        // Her pencerenin (ayarlar, geçmiş vb. dahil) başlık çubuğu uygulamanın koyu temasına uysun.
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((s, _) => { if (s is Window w) WindowStyling.Apply(w); }));

        base.OnStartup(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception);
        e.Handled = true; // sekmeleriniz açık kalsın
        MessageBox.Show(
            "Beklenmeyen bir hata oldu, ancak tarayıcı çalışmaya devam ediyor.\n\n" +
            e.Exception.Message + "\n\nAyrıntılar şu dosyaya yazıldı (hiçbir yere gönderilmez):\n" + CrashLogPath,
            "Vetra", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    public static string CrashLogPath => Path.Combine(AppData.Folder, "crash.log");

    private static void LogCrash(Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(AppData.Folder);
            var path = CrashLogPath;
            // Günlük sınırsız büyümesin.
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024) File.Delete(path);
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch
        {
            // Günlük yazılamıyorsa yapacak bir şey yok.
        }
    }
}
