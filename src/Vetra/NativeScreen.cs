using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Vetra;

/// <summary>Sürükle-bırak sırasında imleç ve pencere konumları (piksel) için küçük Windows yardımcıları.</summary>
public static class NativeScreen
{
    [StructLayout(LayoutKind.Sequential)] private struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rc { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pt point);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rc rect);

    public static bool TryGetCursor(out Point pixels)
    {
        var ok = GetCursorPos(out var p);
        pixels = new Point(p.X, p.Y);
        return ok;
    }

    public static bool WindowContains(Window window, Point pixels)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        return hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var r) &&
               pixels.X >= r.Left && pixels.X < r.Right && pixels.Y >= r.Top && pixels.Y < r.Bottom;
    }

    /// <summary>Ekran pikselini WPF birimine (DPI'ya göre) çevirir.</summary>
    public static Point ToDip(Window window, Point pixels)
    {
        var matrix = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformFromDevice ?? System.Windows.Media.Matrix.Identity;
        return matrix.Transform(pixels);
    }
}
