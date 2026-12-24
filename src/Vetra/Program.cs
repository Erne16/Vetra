using System.IO;

namespace Vetra;

/// <summary>
/// Giriş noktası. Chrome ve Brave gibi, Chromium'un yardımcı işlemleri (GPU, sayfa, ağ...) de Vetra.exe'nin kendisidir:
/// komut satırında "--type=" varsa bu işlem arayüz açmadan doğrudan Chromium'un yardımcı işlemi olarak çalışır.
/// Böylece görev yöneticisinde "CefSharp.BrowserSubprocess" yerine hepsi Vetra olarak görünür.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Güncellemeyi uygula (pencere ve Chromium açmadan): Vetra.exe --apply-update --wait-pid=N [--relaunch]
        if (UpdateApplier.IsApplyMode(args)) return UpdateApplier.Run(args);

        if (args.Any(a => a.StartsWith("--type=", StringComparison.OrdinalIgnoreCase)))
        {
            HelperApartment.Enter();
            // CefSharp.BrowserSubprocess.Core derleme zamanında başvurulmaz (yalnızca çalışma zamanı dosyasıdır); yansıma ile çağrılır.
            var type = System.Reflection.Assembly.LoadFrom(System.IO.Path.Combine(AppContext.BaseDirectory, "CefSharp.BrowserSubprocess.Core.dll")).GetType("CefSharp.BrowserSubprocess.BrowserSubprocessExecutable");
            var main = type?.GetMethod("MainSelfHost", new[] { typeof(string[]) });
            return main is null ? 1 : (int)main.Invoke(null, new object[] { args })!;
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
