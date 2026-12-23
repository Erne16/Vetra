using System.Runtime.InteropServices;
using CefSharp.Wpf.HwndHost;

namespace Vetra.Cef;

/// <summary>
/// Chromium'un penceresi ilk karesini çizene kadar siyah ya da beyaz görünür. Bu yüzden boş bir bölgeyle kırpılmış olarak oluşturulur:
/// altındaki tema rengi görünür, Chromium ise pencereyi görünür saydığı için çizmeye devam eder. İlk kare çizilince <see cref="Uncover"/> çağrılır.
/// </summary>
internal sealed class VetraBrowserControl : ChromiumWebBrowser
{
    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    private bool _uncovered;

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        var host = base.BuildWindowCore(hwndParent);
        if (!_uncovered) SetWindowRgn(host.Handle, CreateRectRgn(0, 0, 0, 0), false); // bölgenin sahibi artık Windows'tur, silinmez
        return host;
    }

    public void Uncover()
    {
        if (_uncovered) return;
        _uncovered = true;
        if (Handle != IntPtr.Zero) SetWindowRgn(Handle, IntPtr.Zero, true);
    }
}
