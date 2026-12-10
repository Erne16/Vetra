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

    /// <summary>Gizli pencerelerin başlık çubuğu hafif mor tonda olur (Window.Tag = "private").</summary>
    public const string PrivateTag = "private";

    public static void Apply(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        var isPrivate = window.Tag is string tag && tag == PrivateTag;
        var caption = isPrivate ? ColorRef(0x1F, 0x18, 0x2E) : ColorRef(0x17, 0x18, 0x1C);
        var text = ColorRef(0xE8, 0xEA, 0xED);

        var dark = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref dark, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref caption, sizeof(int));
        DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(int));
    }

    // COLORREF = 0x00BBGGRR
    private static int ColorRef(byte r, byte g, byte b) => r | (g << 8) | (b << 16);
}
