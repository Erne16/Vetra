using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Vetra;

/// <summary>
/// Windows'un başlık çubuğunu uygulamanın koyu temasıyla uyumlu hâle getirir (Windows 10 20H1+ koyu mod,
/// Windows 11'de ayrıca başlık/kenarlık rengi). Eski sürümlerde çağrılar sessizce etkisiz kalır.
/// </summary>
public static class WindowStyling
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_TEXT_COLOR = 36;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    /// <summary>Gizli pencerelerin başlık çubuğu hafif mor tonda olur (Window.Tag = "private").</summary>
    public const string PrivateTag = "private";

    public static void Apply(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        if (window.AllowsTransparency)
        {
            // Açılır paneller (saydam pencere): köşeleri kendi kenarlığımız yuvarlar. Windows'un köşe yuvarlama ve kenarlık
            // çizgisi kapatılır; yoksa yuvarlak kartın dışında köşeli bir çerçeve görünür.
            var none = 1;                  // DWMWCP_DONOTROUND
            var noBorder = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref none, sizeof(int));
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref noBorder, sizeof(int));
            return;
        }

        var isPrivate = window.Tag is string tag && tag == PrivateTag;
        var pal = ThemeManager.PaletteFor(AppState.Settings.ThemeName);
        var captionColor = isPrivate ? ThemeManager.PrivateStrip(pal) : ThemeManager.Parse(pal.Frame, "#17181C");
        var fgColor = ThemeManager.Parse(pal.Fg, "#E8EAED");
        var caption = ColorRef(captionColor.R, captionColor.G, captionColor.B);
        var text = ColorRef(fgColor.R, fgColor.G, fgColor.B);

        var dark = pal.Light ? 0 : 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref caption, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(int));

        // Windows 11: büyütülmemiş pencerenin köşeleri yuvarlak olur (kendi başlık çubuğumuz olsa da). Eski sürümlerde etkisiz.
        var round = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor; public NativeRect Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>Pencerenin bulunduğu ekranın tamamının (görev çubuğu dahil) sınırları, WPF birimleriyle.</summary>
    public static Rect GetMonitorBounds(Window window) => GetMonitorRect(window, workArea: false);

    /// <summary>Pencerenin bulunduğu ekranın kullanılabilir çalışma alanı (görev çubuğu hariç), WPF birimleriyle.</summary>
    public static Rect GetMonitorWorkArea(Window window) => GetMonitorRect(window, workArea: true);

    private static Rect GetMonitorRect(Window window, bool workArea)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        var monitor = hwnd != IntPtr.Zero ? MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */) : IntPtr.Zero;
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return workArea ? SystemParameters.WorkArea : new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

        var rc = workArea ? info.Work : info.Monitor;
        var toDips = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformFromDevice ?? System.Windows.Media.Matrix.Identity;
        var topLeft = toDips.Transform(new Point(rc.Left, rc.Top));
        var bottomRight = toDips.Transform(new Point(rc.Right, rc.Bottom));
        return new Rect(topLeft, bottomRight);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo { public int Size; public IntPtr Hwnd; public uint Flags; public uint Count; public uint Timeout; }
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FlashInfo info);

    /// <summary>Görev çubuğundaki düğmeyi dikkat çekecek biçimde yakar; pencereyi öne getirmez.</summary>
    public static void Flash(Window window)
    {
        var info = new FlashInfo { Size = Marshal.SizeOf<FlashInfo>(), Hwnd = new WindowInteropHelper(window).Handle, Flags = 2 /* yalnızca görev çubuğu */ | 12 /* öne gelene kadar */, Count = 3 };
        if (info.Hwnd != IntPtr.Zero) FlashWindowEx(ref info);
    }

    // COLORREF = 0x00BBGGRR
    private static int ColorRef(byte r, byte g, byte b) => r | (g << 8) | (b << 16);
}
