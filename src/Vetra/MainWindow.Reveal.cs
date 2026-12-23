using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Vetra;

public partial class MainWindow
{
    // Açılış/kapanış titremesi: pencere önce boş bir çerçeve (üst şerit), sonra sayfa alanı olarak parça parça beliriyordu.
    // Pencere açılırken DWM ile "gizlenir" (cloak: pencere çalışır ama görünmez); üst şerit, araç çubuğu ve tema renginde dolu sayfa alanı
    // çizilince tek seferde gösterilir. Sayfanın yüklenmesi BEKLENMEZ (Chrome/Brave gibi): yavaş site pencereyi geciktirmez.
    // Kapanırken de hemen gizlenir; çerez/önbellek temizliği ya da sekmelerin kapanışı gözle görülmez.

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const int DwmwaCloak = 13;
    private bool _cloaked;
    private bool _revealed;
    private bool _revealing;

    private void SetCloak(bool on)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            var v = on ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, DwmwaCloak, ref v, sizeof(int)) == 0) _cloaked = on;
        }
        catch { /* eski Windows ya da DWM kapalı: gizleme yapılmaz, pencere eskisi gibi açılır */ }
    }

    /// <summary>Pencere ilk gösterilmeden önce (SourceInitialized) çağrılır.</summary>
    private void BeginCloakedStart()
    {
        DebugTrace.Mark("pencere oluşturuldu");
        SetCloak(true);
        if (!_cloaked) { _revealed = true; return; }
        ContentRendered += (_, _) => RevealWindow();
        // Her ne olursa olsun pencere birkaç saniye sonra görünür (ilk çizim olayı hiç gelmese bile).
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        t.Tick += (_, _) => { t.Stop(); RevealWindow(); };
        t.Start();
    }

    /// <summary>Arayüz çizilince pencereyi gösterir (birden fazla çağrılabilir).</summary>
    private void RevealWindow()
    {
        if (_revealed || _revealing) return;
        _revealing = true;
        DebugTrace.Mark("arayüz çizildi");
        // Çizilen kare ekrana ulaşsın diye iki kare daha beklenir; yoksa pencere bir an boş görünebilir.
        var frames = 0;
        void OnFrame(object? sender, EventArgs e)
        {
            if (++frames < 3) return;
            System.Windows.Media.CompositionTarget.Rendering -= OnFrame;
            _revealed = true;
            _revealing = false;
            SetCloak(false);
            DebugTrace.Mark("pencere gösterildi");
        }
        System.Windows.Media.CompositionTarget.Rendering += OnFrame;
    }

    private void CloakForClose() => SetCloak(true);
}
