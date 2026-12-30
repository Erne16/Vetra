using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vetra.Cef;

/// <summary>
/// Sayfaya tıklama Chromium'un kendi penceresine, kendi iş parçacığına gider; WPF bunu duymaz. Bu yüzden adres önerileri, menüler ve paneller sayfaya
/// tıklanınca açık kalabiliyordu. Chromium'un iş parçacığına gelen fare basışları burada dinlenir ve açık olan ne varsa kapatılır.
/// Yalnızca Vetra'nın kendi penceresindeki tıklamalar görülür; hiçbir şey kaydedilmez.
/// </summary>
internal static class PageClicks
{
    private const int WH_GETMESSAGE = 3;
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookExW(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    private static readonly HookProc Proc = OnMessage; // çöp toplayıcı almasın
    private static readonly Dictionary<ContextMenu, long> Menus = new(); // açık menüler ve açıldıkları an
    private static bool _installed;

    /// <summary>Motor başladıktan sonra bir kez çağrılır.</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Menus[(ContextMenu)s] = Environment.TickCount64));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((s, _) => Menus.Remove((ContextMenu)s)));
        try { CefSharp.Cef.UIThreadTaskFactory.StartNew(() => SetWindowsHookExW(WH_GETMESSAGE, Proc, IntPtr.Zero, GetCurrentThreadId())); } catch { }
    }

    private static IntPtr OnMessage(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            // wParam 1: ileti kuyruktan alınıyor (0 yalnızca bakıştır, aynısı yeniden gelir). Sol, sağ, orta düğme ve dokunma (WM_POINTERDOWN).
            if (code == 0 && wParam == 1 && Marshal.ReadInt32(lParam, 8) is (0x201 or 0x204 or 0x207 or 0x246))
            {
                var hwnd = Marshal.ReadIntPtr(lParam);
                var when = Environment.TickCount64;
                Application.Current?.Dispatcher.BeginInvoke(() => Close(hwnd, when));
            }
        }
        catch { /* tıklama her durumda sayfaya ulaşsın */ }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private static void Close(IntPtr hwnd, long when)
    {
        // Sağ tık menüsü de bir tıklamayla açılır: yalnızca bu tıklamadan önce açık olanlar kapanır.
        foreach (var (menu, opened) in Menus.ToList()) if (opened < when) menu.IsOpen = false;
        if (Mouse.Captured is ComboBox { IsDropDownOpen: true } combo) combo.IsDropDownOpen = false;
        PopupWindow.CloseForPageClick(GetAncestor(hwnd, 2)); // 2: en üstteki pencere
        foreach (var window in Application.Current.Windows.OfType<MainWindow>().ToList()) window.OnPageClicked(hwnd);
    }
}
