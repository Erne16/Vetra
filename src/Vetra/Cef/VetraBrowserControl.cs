using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using CefSharp;
using CefSharp.Wpf.HwndHost;

namespace Vetra.Cef;

/// <summary>
/// Chromium'un penceresi ilk karesini çizene kadar siyah ya da beyaz görünür. Bu yüzden boş bir bölgeyle kırpılmış olarak oluşturulur:
/// altındaki tema rengi görünür, Chromium ise pencereyi görünür saydığı için çizmeye devam eder. İlk kare çizilince <see cref="Uncover"/> çağrılır.
///
/// Sekme gizlenince: CefSharp sayfayı 0×0'a küçültüyordu. Sayfa her sekme değişiminde 14 piksele sıkışıp geri açılıyor, site baştan diziliyor,
/// kaydırma yeri kayboluyor ve sekmeye dönünce yeniden yükleniyor gibi görünüyordu. Burada boyut korunur; motora sayfanın arka planda olduğu
/// söylenir (Chrome'daki gibi: çizim durur, zamanlayıcılar yavaşlar, ses sürer).
/// </summary>
internal sealed class VetraBrowserControl : ChromiumWebBrowser
{
    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hwnd, IntPtr region, bool redraw);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint relation);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    private const uint GW_CHILD = 5;
    private const int SW_HIDE = 0, SW_SHOWNA = 8;

    private bool _uncovered;

    /// <summary>Tarayıcıyı CefSharp değil, sayfanın window.open çağrısı oluşturacak: denetim yalnızca penceresini hazırlar.</summary>
    public void WaitForPopup() => ((CefSharp.Internals.IWebBrowserInternal)this).HasParent = true;

    public VetraBrowserControl()
    {
        // CefSharp'ın küçülten dinleyicisi özeldir, kapatma ayarı yoktur. Yeni sürümde adı değişirse eski davranış sürer: CefSharp yükseltilince denenmeli.
        if (typeof(ChromiumWebBrowser).GetMethod("OnIsVisibleChanged", BindingFlags.Instance | BindingFlags.NonPublic) is not { } shrink) return;
        try { IsVisibleChanged -= (DependencyPropertyChangedEventHandler)shrink.CreateDelegate(typeof(DependencyPropertyChangedEventHandler), this); }
        catch (ArgumentException) { return; }
        IsVisibleChanged += (_, _) => TellEngineVisibility();
        IsBrowserInitializedChanged += (_, _) => TellEngineVisibility(); // arka planda açılan sekme
    }

    /// <summary>Üst pencerenin gizlenmesi Chromium'a bildirilmez; kendi penceresi de gizlenince sayfa arka planda olduğunu anlar.</summary>
    private void TellEngineVisibility(int attempt = 0)
    {
        if (!IsBrowserInitialized) return;
        try
        {
            if (this.GetBrowserHost()?.GetWindowHandle() is not { } window || window == IntPtr.Zero) return;
            var page = GetWindow(window, GW_CHILD);
            if (page == IntPtr.Zero) return;
            if (!IsVisible) ShowWindow(page, SW_HIDE);
            // WPF üst pencereyi bu olaydan sonra gösterir. Sayfa ondan önce gösterilirse Chromium kendini hâlâ gizli sanar ve çizmez.
            else if (IsWindowVisible(window) || attempt >= 20) ShowWindow(page, SW_SHOWNA);
            else Dispatcher.BeginInvoke(() => TellEngineVisibility(attempt + 1), System.Windows.Threading.DispatcherPriority.Background);
        }
        catch (ObjectDisposedException) { /* sekme bu arada kapandı */ }
    }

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
