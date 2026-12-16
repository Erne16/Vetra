using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Vetra;

/// <summary>Sürükle-bırak ve açılır pencereler için imleç, pencere ve Z-sırası Windows yardımcıları.</summary>
public static class NativeScreen
{
    [StructLayout(LayoutKind.Sequential)] private struct Pt { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rc { public int Left, Top, Right, Bottom; }

    private const uint GA_ROOT = 2;
    private const uint GA_ROOTOWNER = 3;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Pt point);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rc rect);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool IsChild(IntPtr parent, IntPtr child);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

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

    public static bool IsCursorOver(Window window)
        => TryGetCursor(out var p) && WindowContains(window, p);

    public static bool BelongsTo(Window owner, IntPtr hwnd)
    {
        var ownerHwnd = new WindowInteropHelper(owner).Handle;
        if (hwnd == IntPtr.Zero || ownerHwnd == IntPtr.Zero) return false;
        return hwnd == ownerHwnd || IsChild(ownerHwnd, hwnd) ||
               GetAncestor(hwnd, GA_ROOT) == ownerHwnd || GetAncestor(hwnd, GA_ROOTOWNER) == ownerHwnd;
    }

    public static bool IsOtherAppWindowForeground(Window exclude, Window? owner)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || Application.Current is null) return false;
        foreach (Window w in Application.Current.Windows)
        {
            if (ReferenceEquals(w, exclude) || (owner is not null && ReferenceEquals(w, owner))) continue;
            if (w.IsVisible && BelongsTo(w, fg)) return true;
        }
        return false;
    }

    /// <summary>
    /// Açılır pencere kapanmadan ÖNCE çağrılır: sahip pencereyi Win32 Z-sırasında önde tutar ve gerekiyorsa odak verir;
    /// böylece pencere kapanınca Windows Vetra'yı başka bir uygulamanın arkasına atmaz.
    /// </summary>
    public static void BringOwnerToFrontBeforeClose(Window popup, Window? owner, bool forceFocusToOwner)
    {
        try
        {
            if (owner is null || !owner.IsVisible || owner.WindowState == WindowState.Minimized) return;
            if (IsOtherAppWindowForeground(popup, owner)) return;

            var ownerHwnd = new WindowInteropHelper(owner).Handle;
            var popupHwnd = new WindowInteropHelper(popup).Handle;
            if (ownerHwnd == IntPtr.Zero) return;

            var fg = GetForegroundWindow();
            var fgIsSelf = fg != IntPtr.Zero && fg == popupHwnd;
            var fgBelongsToOwner = BelongsTo(owner, fg);
            var shouldKeep = forceFocusToOwner || fgIsSelf || fgBelongsToOwner || IsCursorOver(owner);
            if (!shouldKeep) return;

            if (forceFocusToOwner || fgIsSelf)
            {
                SetWindowPos(ownerHwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                SetForegroundWindow(ownerHwnd);
                try { owner.Activate(); } catch { }
            }
            else
            {
                SetWindowPos(ownerHwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }
        catch { }
    }

    /// <summary>Kapanış tamamlandıktan hemen sonra: başka bir Vetra penceresi yoksa sahip pencerenin önde kaldığını garanti eder.</summary>
    public static void EnsureOwnerStillInFrontAfterClose(Window? owner, bool hadOtherVetraPopup)
    {
        try
        {
            if (hadOtherVetraPopup || owner is null || !owner.IsVisible || owner.WindowState == WindowState.Minimized) return;
            if (IsOtherAppWindowForeground(owner, owner)) return;
            var fg = GetForegroundWindow();
            if (!BelongsTo(owner, fg) && IsCursorOver(owner))
            {
                var ownerHwnd = new WindowInteropHelper(owner).Handle;
                if (ownerHwnd != IntPtr.Zero)
                {
                    SetWindowPos(ownerHwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    SetForegroundWindow(ownerHwnd);
                }
                try { owner.Activate(); } catch { }
            }
        }
        catch { }
    }

    /// <summary>Ekran pikselini WPF birimine (DPI'ya göre) çevirir.</summary>
    public static Point ToDip(Window window, Point pixels)
    {
        var matrix = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformFromDevice ?? System.Windows.Media.Matrix.Identity;
        return matrix.Transform(pixels);
    }
}
