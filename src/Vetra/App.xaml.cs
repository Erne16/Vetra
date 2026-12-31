using System.IO;
using System.Windows;
using System.Windows.Threading;
using Vetra.Cef;

namespace Vetra;

public partial class App : Application
{
    /// <summary>Komut satırından gelen ilk adres (Vetra varsayılan tarayıcıyken tıklanan bağlantı).</summary>
    public static string? PendingUrl { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        DebugTrace.Mark("OnStartup başladı");
        foreach (var arg in e.Args)
        {
            if (arg.StartsWith("--restart-wait=", StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(arg["--restart-wait=".Length..], out var oldPid))
            {
                try
                {
                    using var oldProc = System.Diagnostics.Process.GetProcessById(oldPid);
                    oldProc.WaitForExit(8000);
                }
                catch { }
            }
        }
        var startupArgs = e.Args
            .Where(a => !a.StartsWith("--restart-wait=", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        // Kurulum ("Vetra Kurulum.exe" ya da --install) ve kaldırma (--uninstall): tarayıcı yerine küçük bir pencere açılır.
        if (Installer.ModeFor(startupArgs) is { } setupMode)
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((s, _) => { if (s is Window w) WindowStyling.Apply(w); }));
            ThemeManager.Apply(AppState.Settings);
            base.OnStartup(e);
            new InstallerWindow(setupMode).Show();
            return;
        }

        // PWA uygulama penceresi (--app=https://...): tek örnek mekanizmasından bağımsız, sade pencerede açılır.
        var appArg = startupArgs.FirstOrDefault(a => a.StartsWith("--app=", StringComparison.OrdinalIgnoreCase));
        var appUrl = appArg is not null ? SingleInstance.ToUrl(appArg["--app=".Length..]) : null;
        if (appUrl is null)
        {
            // Vetra zaten açıksa adres ona iletilir, bu açılış kapanır.
            if (!SingleInstance.Claim(startupArgs))
            {
                Shutdown();
                return;
            }
            PendingUrl = startupArgs.Select(SingleInstance.ToUrl).FirstOrDefault(u => u is not null);
            SingleInstance.Listen(args => Dispatcher.BeginInvoke(() =>
            {
                var window = Windows.OfType<MainWindow>().FirstOrDefault(w => !w.IsPrivate && !w.IsAppMode) ?? Windows.OfType<MainWindow>().FirstOrDefault(w => !w.IsAppMode);
                if (window is null) return;
                var urls = args.Select(SingleInstance.ToUrl).Where(u => u is not null).ToList();
                window.OpenFromOutside(urls);
            }));
        }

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

        Anim.HookToggles(); // anahtar düğmelerinin topuzu kayarak hareket eder
        Loc.Init(AppState.Settings.Language); Loc.Install(); // arayüz dili (yeniden başlatınca geçerli)
        SyncDeletes.Enabled = !string.IsNullOrWhiteSpace(AppState.Settings.SyncFolder);
        AppState.AskingSilence = appUrl is null && !AppState.Settings.FirstRunDone; // ilk açılış: soru yanıtlanana kadar kendiliğinden bağlanılmaz
        AppState.ApplySilence(); // Mutlak Sessizlik Modu ilk istekten önce uygulanır
        SecureRoute.Configure(AppState.Settings.EffectiveDohTemplate(), Prefs.NormalizeProxy(AppState.Settings.ProxyServer)); // Vetra'nın kendi istekleri de şifreli DNS ve vekilden geçer
        if (AppState.Settings.DecoyFiles) AppState.SetDecoys(true);
        ThemeManager.Apply(AppState.Settings); // kayıtlı tema ve vurgu rengi, ilk pencere açılmadan uygulanır
        DebugTrace.Mark("Cef.Initialize başlıyor");
        CookieKeeper.MarkStart();
        var cefOk = CefRuntimeHost.Initialize(AppState.Settings);
        DebugTrace.Mark("Cef.Initialize bitti");
        if (!cefOk)
        {
            Msg.Show(
                Loc.T("Vetra'nın sayfaları açan parçası çalışmadı."),
                Loc.T("Vetra"), MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        base.OnStartup(e);
        _ = Task.Run(DefaultBrowser.RepairRegistration);
        if (appUrl is not null)
            new MainWindow(isPrivate: false, startUrl: appUrl, appMode: true).Show();
        else
            new MainWindow().Show(); // tek örnek denetiminden sonra açılır (StartupUri kullanılmaz)
    }

    public static void Restart()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        SingleInstance.Release();
        UpdateState.ApplyStarted = true; // yeniden başlatma sırasında güncelleme yarışı olmasın
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
            psi.ArgumentList.Add($"--restart-wait={Environment.ProcessId}");
            if (AppData.CurrentProfileId != ProfileStore.DefaultId)
                psi.ArgumentList.Add($"--profile={AppData.CurrentProfileId}");
            System.Diagnostics.Process.Start(psi);
        }
        catch { return; }
        Current.Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // "Sonra" denmiş, hazır ve doğrulanmış bir güncelleme varsa Vetra kapanırken sessizce uygulanır (yeniden başlatmadan).
        try { Vetra.MainWindow.StartApply(relaunch: false); } catch { }
        // Pencere kapanışını beklemeyen çıkışlarda (yeniden başlatma, güncelleme, Windows'un kapanması) son çerez kaydı burada tamamlanır.
        try { Vetra.MainWindow.RunBlocking(CookieKeeper.FinishAsync(), TimeSpan.FromSeconds(5)); } catch { }
        CefRuntimeHost.Shutdown();
        base.OnExit(e);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogCrash(e.Exception);
        e.Handled = true; // sekmeleriniz açık kalsın
        Msg.Show(
            Loc.T("Bir hata oldu ama Vetra çalışmaya devam ediyor.\n\n") +
            e.Exception.Message + "\n\nAyrıntılar şu dosyaya yazıldı (hiçbir yere gönderilmez):\n" + CrashLogPath,
            Loc.T("Vetra"), MessageBoxButton.OK, MessageBoxImage.Warning);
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
