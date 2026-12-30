using System.Windows;
using System.Windows.Controls;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Sayfaların açtığı pencereler

    /// <summary>
    /// target=_blank ve window.open: istenmeyen açılır pencere mi? Kendiliğinden açılanlar ve sayfanın herhangi bir yerine tıklayınca açılan,
    /// listelerdeki reklam adresleri engellenir; engellendiyse kullanıcıya söylenir.
    /// </summary>
    private bool BlocksPopup(BrowserTab tab, VetraWebCore core, VetraNewWindowRequestedEventArgs e)
    {
        if (!_prefs.BlockPopups || !IsWebAddress(core.Source) || HostOf(core.Source) is not { } site) return false;
        if (_prefs.IsDisabledFor(site) || _prefs.IsPopupAllowedFor(site) || _temporaryPopups.Contains(site)) return false;
        var web = IsWebAddress(e.Uri);
        if (e.IsUserInitiated && !(web && _prefs.BlockAds && _filters.ShouldBlock(e.Uri, site, ResType.Popup))) return false;

        tab.BlockedCount++;
        AppState.RecordBlocked(site);
        if (tab != Current) return true;
        Dispatcher.BeginInvoke(() =>
        {
            UpdateShield();
            void Open() { if (web) _ = AddTabAsync(e.Uri, tab.IsDisposable, tab.ContainerName, tab.DisposableProfile); }
            ShowInfoBar(Loc.Fmt("{0} sitesinde bir açılır pencere engellendi.", site), web ? "Aç" : null, web ? Open : null,
                "Her zaman izin ver", () =>
                {
                    if (LeavesNoTrace(tab)) _temporaryPopups.Add(site);
                    else { _prefs.SetPopupAllowedFor(site, true); _prefs.Save(); }
                    HideInfoBar();
                    Open();
                }, "IconShield");
        });
        return true;
    }

    /// <summary>
    /// Sayfanın açtığı pencere için boş bir sekme hazırlar; tarayıcıyı motor onun içinde oluşturur. Motorun iş parçacığı bu sırada bekler: sekme
    /// burada seçilmez ve motorun pencerelerine dokunulmaz (ikisi birbirini beklerdi), gerisi <see cref="FinishPopupTabAsync"/> içindedir.
    /// </summary>
    private (bool Handled, CefSharp.Wpf.HwndHost.ChromiumWebBrowser? Host) HostPopup(BrowserTab opener, VetraWebCore core, VetraNewWindowRequestedEventArgs e)
    {
        if (BlocksPopup(opener, core, e)) return (true, null);
        if (!_tabs.Contains(opener)) return (true, null);

        var view = new VetraWebView { Visibility = Visibility.Hidden, DefaultBackgroundColor = ThemeBackground() };
        var tab = new BrowserTab(view)
        {
            IsDisposable = opener.IsDisposable, ContainerName = opener.ContainerName, DisposableProfile = opener.DisposableProfile,
            Workspace = opener.Workspace, Title = HostOf(e.Uri) ?? Loc.T("Yeni sekme"),
        };
        Grid.SetColumnSpan(view, 3);
        ContentHost.Children.Add(view);
        var host = view.PrepareForPopup(core, out var ready);
        if (host is null || view.CoreWebView2 is not { } popup)
        {
            ContentHost.Children.Remove(view);
            return (false, null); // eski yol: adres yeni sekmede açılır
        }
        HookRequests(tab, popup); // ilk istekten önce: reklam ve oltalama koruması açılır pencerede de baştan çalışsın
        _ = FinishPopupTabAsync(tab, ready, e.IsBackground);
        return (true, host);
    }

    private async Task FinishPopupTabAsync(BrowserTab tab, Task ready, bool background)
    {
        await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
        _tabs.Add(tab);
        AnimateNewTab(tab);
        if (!background) TabList.SelectedItem = tab;
        if (await Task.WhenAny(ready, Task.Delay(10_000)) != ready) { CloseTab(tab); return; } // motor pencereyi oluşturmadı
        try
        {
            await ready;
            if (!_tabs.Contains(tab) || tab.View.CoreWebView2 is not { } core) return; // hazırlanırken kapatıldı
            await ConfigureTabAsync(tab);
            HookSplitFocus(tab);
            await core.CatchUpAsync();
            if (tab == Current) { RefreshChrome(forceAddress: true); tab.View.Focus(); }
        }
        catch (Exception ex) when (!_tabs.Contains(tab) || tab.View.CoreWebView2 is null) { DebugTrace.Write("açılır pencere hazırlanırken kapandı: " + ex.Message); }
    }
}
