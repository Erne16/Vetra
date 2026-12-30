using System.Diagnostics;

namespace Vetra;

public partial class MainWindow
{
    /// <summary>
    /// Korumalı yayın sitesine girilince, yayının Vetra'da açılmayabileceği söylenir. Sekme başına site için bir kez gösterilir;
    /// kaydedilmeyi bekleyen şifrenin ya da yanıt bekleyen bir izin sorusunun yerine geçmez.
    /// </summary>
    private void OfferDrmNotice(BrowserTab? tab)
    {
        if (tab is null || tab != Current || tab.Page is not null || _permAsks.Count > 0 || _pending is not null) return;
        string? url = null;
        try { url = tab.View.CoreWebView2?.Source; } catch { }
        var site = DrmSites.NoticeFor(url, _prefs.DrmEnabled);
        if (site == tab.DrmNotice) return;
        tab.DrmNotice = site;
        if (site is null) return;

        var text = Loc.Fmt("{0} korumalı yayın (DRM) kullanıyor, Vetra'da açılmayabilir. Verdiğimiz rahatsızlık için özür dileriz. Lütfen başka bir tarayıcıdan ya da kendi uygulamasından açın.", site);
        // Gizli pencerede adres başka tarayıcının geçmişine düşmesin diye düğme gösterilmez.
        if (_isPrivate) ShowInfoBar(text, null, null, "Tamam", HideInfoBar, "IconInfo");
        else ShowInfoBar(text, "Edge'de aç", () => { HideInfoBar(); OpenInEdge(url!); }, "Tamam", HideInfoBar, "IconInfo");
    }

    /// <summary>Edge her Windows'ta vardır; varsayılan tarayıcı Vetra olabileceği için adres doğrudan ona verilir.</summary>
    private static void OpenInEdge(string url)
    {
        try { Process.Start(new ProcessStartInfo("microsoft-edge:" + new Uri(url).AbsoluteUri) { UseShellExecute = true })?.Dispose(); }
        catch { /* Edge kaldırılmış */ }
    }
}
