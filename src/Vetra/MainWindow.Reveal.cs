using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // Açılış/kapanış titremesi: pencere önce boş bir çerçeve (üst şerit), sonra sayfa alanı olarak parça parça beliriyordu.
    // Pencere açılırken DWM ile "gizlenir" (cloak: pencere çalışır ama görünmez), ilk sayfa çizilince tek seferde gösterilir.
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
        // Her ne olursa olsun pencere birkaç saniye sonra görünür (sayfa hiç yüklenmese bile).
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        t.Tick += (_, _) => { t.Stop(); RevealWindow(); };
        t.Start();
    }

    /// <summary>İlk sayfa hazır olunca pencereyi gösterir (birden fazla çağrılabilir).</summary>
    private async void RevealWindow(VetraWebCore? core = null)
    {
        if (_revealed || _revealing) return;
        // Sekme şeridi, araç çubuğu ve sayfa ilk karelerini çizsin diye boşta kalmayı bekler, sonra kısa bir pay tanır.
        _revealing = true;
        if (core is not null) await core.WaitForFirstFrameAsync();
        DebugTrace.Mark("ilk kare çizildi");
        Dispatcher.InvokeAsync(() =>
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            t.Tick += (_, _) => { t.Stop(); _revealed = true; _revealing = false; SetCloak(false); DebugTrace.Mark("pencere gösterildi"); };
            t.Start();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private void CloakForClose() => SetCloak(true);
}
