using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Ayarlar, gizli pencere, indirmeler

    // ---------------------------------------------------------------- Menü (hamburger)

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = MenuBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Custom };
        // Menü, düğmenin sağ kenarına hizalanır (pencerenin dışına taşmaz).
        menu.CustomPopupPlacementCallback = (popup, target, _) => new[]
        {
            new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 2), System.Windows.Controls.Primitives.PopupPrimaryAxis.None),
        };
        menu.Resources[System.Windows.Controls.Grid.IsSharedSizeScopeProperty] = true;
        menu.SetValue(System.Windows.Controls.Grid.IsSharedSizeScopeProperty, true);

        void Item(string icon, string header, string gesture, Action action, bool enabled = true)
        {
            var glyph = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource(icon), Width = 16, Height = 16, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            };
            var item = new MenuItem { Header = header, Icon = glyph, InputGestureText = gesture, IsEnabled = enabled, MinWidth = 300 };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        void Sep() => menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });

        Item("IconPlus", "Yeni sekme", "Ctrl+T", () => HandleShortcut("newtab"));
        Item("IconWindow", "Yeni pencere", "Ctrl+N", () => HandleShortcut("newwindow"));
        Item("IconPrivate", "Yeni gizli pencere", "Ctrl+Shift+N", OpenPrivateWindow);
        Sep();
        Item("IconHistory", "Geçmiş", "Ctrl+H", ShowHistory);
        Item("IconDownload", "Güncellemeleri denetle", "", () => _ = CheckForUpdatesAsync());
        Item("IconBookmarks", Current?.SplitPartner is not null ? "Bölünmüş ekranı kapat" : "Bölünmüş ekran (yan yana sekme)", "", () => _ = ToggleSplitAsync(), Current is { Page: null });
        Item("IconShield", "Konteyner sekmesi…", "", () => OpenContainerMenu(MenuBtn), !_isPrivate);
        Item("IconShield", "Yeni tek kullanımlık sekme", "", () => _ = AddTabAsync(null, disposable: true), !_isPrivate);
        Item("IconBookmarks", "Okuma modu", "", () => HandleShortcut("reader"), IsWebAddress(CurrentCore?.Source));
        Item("IconShield", "Bu sayfa kimlere istek attı…", "", ShowXray, IsWebAddress(CurrentCore?.Source));
        Item("IconShield", "Bu sitenin izinleri…", "", ShowSitePermissions, IsWebAddress(CurrentCore?.Source));
        Item("IconBookmarks", "Yer imleri", "Ctrl+Shift+O", ShowBookmarks);
        Item("IconBookmarks", _prefs.VerticalTabs ? "Yatay sekmelere dön" : "Dikey sekmeler", "", ToggleVerticalTabs);
        Item("IconBookmarks", _prefs.ShowBookmarksBar ? "Yer imleri çubuğunu gizle" : "Yer imleri çubuğunu göster", "Ctrl+Shift+B", ToggleBookmarksBar);
        Item("IconBookmarks", "Yer imlerini içe aktar (HTML)…", "", ImportBookmarksHtml);
        Item("IconBookmarks", "Yer imlerini dışa aktar (HTML)…", "", ExportBookmarksHtml);
        Item("IconBookmarks", "Chrome / Edge / Brave'den yer imlerini al…", "", ImportBrowserBookmarks);
        Item("IconVolume", "Ses çalan sekmeler…", "", ShowMediaTabs, _tabs.Any(t => t.IsAudible || t.IsMuted));
        Item("IconKey", "Şifreler", "", OpenVaultTab);
        Item("IconShield", "Gizlilik ve koruma", "", () => Shield_Click(this, new RoutedEventArgs()));
        Sep();
        Item("IconZoomIn", "Yakınlaştır", "Ctrl +", () => ChangeZoom(+0.1), CurrentCore is not null);
        Item("IconZoomOut", "Uzaklaştır", "Ctrl -", () => ChangeZoom(-0.1), CurrentCore is not null);
        Item("IconZoomReset", "Yakınlaştırmayı sıfırla", "Ctrl 0", () => ChangeZoom(0), CurrentCore is not null);
        Sep();
        Item("IconSearch", "Sayfada bul", "Ctrl+F", ShowFindBar, CurrentCore is not null);
        Item("IconPip", "Resim içinde resim", "Alt+P", () => _ = PictureInPictureAsync(), CurrentCore is not null);
        Item("IconTranslate", Loc.Fmt("Sayfayı {0} diline çevir (Google Çeviri)", Languages.NameOf(TranslateTarget)), "", TranslatePage, IsWebAddress(CurrentCore?.Source));
        Item("IconDownload", "İndirmeler", "Ctrl+J", () => _ = ShowDownloadsAsync());
        Item("IconCamera", "Ekran görüntüsü al", "", () => _ = SaveScreenshotAsync(), CurrentCore is not null);
        Item("IconPrint", "Yazdır…", "Ctrl+P", () => HandleShortcut("print"), CurrentCore is not null);
        Item("IconDownload", "Sayfayı kaydet…", "Ctrl+S", () => HandleShortcut("savepage"), IsWebAddress(CurrentCore?.Source));
        Item("IconPrint", "PDF olarak kaydet…", "", () => HandleShortcut("savepdf"), IsWebAddress(CurrentCore?.Source));
        Item("IconCode", "Sayfa kaynağını göster", "Ctrl+U", () => HandleShortcut("viewsource"), IsWebAddress(CurrentCore?.Source));
        Item("IconCode", "Geliştirici araçları", "F12", () => HandleShortcut("devtools"), CurrentCore is not null);
        Item("IconFullscreen", "Tam ekran", "F11", () => HandleShortcut("fullscreen"));
        Sep();
        Item("IconSettings", "Ayarlar", "Ctrl+,", ShowSettings);
        menu.Opened += (_, _) => Anim.FadeIn(menu, -6, 150);
        menu.IsOpen = true;
    }

    private void ChangeZoom(double delta)
    {
        if (Current is not { } tab || tab.View.CoreWebView2 is null) return;
        tab.View.ZoomFactor = delta == 0 ? 1.0 : Math.Clamp(Math.Round(tab.View.ZoomFactor + delta, 2), 0.25, 5.0);
        // WebView2, ZoomFactorChanged olayını yalnızca kullanıcı (Ctrl+tekerlek, tarayıcı kısayolu) değiştirince verir; kodla
        // değiştirince vermez (denendi). Bu yüzden gösterge ve site kaydı burada elle güncellenir.
        OnZoomChanged(tab, tab.View.CoreWebView2);
    }

    private void ShowSettings()
    {
        // Ayarlar anında kaydedilir; sekmeden ayrılınca ya da sekme kapanınca sonuçları açık sayfalara uygulanır.
        OpenInternalTab("ayarlar", "Ayarlar", () =>
        {
            var page = new SettingsPage(_prefs, ClearDataAsync, _env?.BrowserVersionString ?? "", OpenVaultTab);
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == "ayarlar") is { } t) CloseTab(t); };
            page.Changed += ApplySettingsEffects; // tema, ana sayfa vb. değişiklikler hemen görünsün
            page.ProfileProvider = () => _isPrivate ? null : _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null)?.Profile;
            page.OpenUrl = url => _ = AddTabAsync(url);
            page.EmbeddedListFactory = key => key == "gecmis"
                ? new ListPage("Geçmiş", () => _history.Items, url => _ = AddTabAsync(url), _history.Remove, _history.Clear, "Tüm geçmiş silinsin mi? Bu işlem geri alınamaz.")
                : new ListPage("Yer imleri", () => _bookmarks.Items, url => _ = AddTabAsync(url), b => { _bookmarks.Remove(b); UpdateStar(); }, () => { _bookmarks.Clear(); UpdateStar(); }, "Tüm yer imleri silinsin mi? Bu işlem geri alınamaz.");
            return page;
        });
    }

    private void OpenPrivateWindow() => new MainWindow(isPrivate: true).Show();

    /// <summary>Web motoru süreçleri çökerse sayfayı toparlamaya çalışır.</summary>
    private void OnProcessFailed(CoreWebView2 core, CoreWebView2ProcessFailedEventArgs e)
    {
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                try { core.Reload(); } catch { /* sekme kapanmış olabilir */ }
                break;
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                Msg.Show(this,
                    Loc.T("Web motoru beklenmedik şekilde kapandı. Bu pencere kapatılacak; tarayıcıyı yeniden açabilirsiniz."),
                    Loc.T("Vetra"), MessageBoxButton.OK, MessageBoxImage.Warning);
                _exitCleanupDone = true;
                Close();
                break;
        }
    }


    /// <summary>Çalıştırılabilir ya da şifresiz (http) indirmelerde, başlamadan önce kullanıcıya sorar.</summary>
    private void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        CheckRiskyDownload(e);
        if (e.Cancel) return;
        // Edge'in kendi indirme balonu yerine Vetra'nın indirme paneli gösterilir.
        e.Handled = true;
        if (_prefs.AskDownloadLocation) AskDownloadLocation(e);
        if (e.Cancel) return;
        var item = new DownloadItem(e.DownloadOperation);
        DownloadsPanel.Items.Add(item);
        e.DownloadOperation.StateChanged += (_, _) => Dispatcher.BeginInvoke(UpdateDownloadsButton);
        UpdateDownloadsButton();
        DownloadsDot.Visibility = Visibility.Visible;
        _ = ShowDownloadsAsync();
    }

    /// <summary>"Nereye kaydedilsin" açıksa kaydetme penceresini gösterir; vazgeçilirse indirme iptal olur.</summary>
    private void AskDownloadLocation(CoreWebView2DownloadStartingEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var dlg = new Microsoft.Win32.SaveFileDialog { Title = Loc.T("İndirmeyi kaydet"), FileName = Path.GetFileName(e.ResultFilePath), InitialDirectory = Path.GetDirectoryName(e.ResultFilePath) };
            if (dlg.ShowDialog(this) == true) e.ResultFilePath = dlg.FileName;
            else e.Cancel = true;
        }
        finally { deferral.Complete(); }
    }

    private void CheckRiskyDownload(CoreWebView2DownloadStartingEventArgs e)
    {
        if (!_prefs.WarnRiskyDownloads) return; // kullanıcı uyarıyı Ayarlar'dan kapatmış
        var name = Path.GetFileName(e.ResultFilePath ?? "");
        var risky = SafePaths.IsRisky(name);
        var uri = e.DownloadOperation.Uri;
        var host = HostOf(uri);
        var insecure = uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                       host is not null && host != "localhost" && !System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _);
        if (!risky && !insecure) return;

        var reasons = new List<string>();
        if (risky) reasons.Add("Bu dosya türü bilgisayarınızda çalıştırılabilir ve zarar verebilir.");
        if (insecure) reasons.Add("Dosya şifrelenmemiş (http) bağlantıdan iniyor; yolda değiştirilmiş olabilir.");

        var deferral = e.GetDeferral();
        try
        {
            var answer = Msg.Show(this,
                Loc.Fmt("Dosya: {0}\nKaynak: {1}\n\n{2}\n\nİndirilsin mi?", name, host, string.Join("\n", reasons)),
                Loc.T("İndirme uyarısı"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) e.Cancel = true;
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void Shield_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(ShieldBtn)) return;
        var top = Current?.TopLevelUrl;
        var host = IsWebAddress(top) ? HostOf(top) : null;
        var panel = new PrivacyPanel(_prefs, host, _filters, Current?.BlockedCount ?? 0,
            AppState.TotalBlocked, AppState.TopBlocked(8));
        await new PopupWindow(this, ShieldBtn, panel, 540).ShowAsync();
        panel.Commit();

        foreach (var tab in _tabs)
            if (tab.View.CoreWebView2 is { } core) ApplyTrackingPrevention(core);
        if (panel.SiteSettingChanged) CurrentCore?.Reload();
    }

    // ---------------------------------------------------------------- Yer imleri ve geçmiş

    private static bool IsWebAddress(string? url)
        => url is not null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                               url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private void Star_Click(object sender, RoutedEventArgs e) => ToggleBookmark();
    private void Bookmarks_Click(object sender, RoutedEventArgs e) => ShowBookmarks();
    private void History_Click(object sender, RoutedEventArgs e) => ShowHistory();

    private void ToggleBookmark()
    {
        var url = CurrentCore?.Source;
        if (!IsWebAddress(url)) return;
        _bookmarks.Toggle(url!, Current?.Title ?? url!);
        UpdateStar();
    }

    private void UpdateStar()
    {
        var url = CurrentCore?.Source;
        var marked = IsWebAddress(url) && _bookmarks.Contains(url!);
        StarIcon.Data = (System.Windows.Media.Geometry)FindResource(marked ? "IconStarFilled" : "IconStar");
        if (marked) StarIcon.Fill = (System.Windows.Media.Brush)FindResource("Gold");
        else StarIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
        StarBtn.IsEnabled = IsWebAddress(url);
    }

    private void OpenInCurrentTab(string url)
    {
        if (CurrentCore is not null) CurrentCore.Navigate(url);
        else _ = AddTabAsync(url);
    }

    private void ShowBookmarks()
    {
        OpenListTab("yerimleri", "Yer imleri", () => _bookmarks.Items,
            entry => { _bookmarks.Remove(entry); UpdateStar(); },
            () => { _bookmarks.Clear(); UpdateStar(); },
            Loc.T("Tüm yer imleri silinsin mi? Bu işlem geri alınamaz."));
    }

    private void ShowHistory()
    {
        OpenListTab("gecmis", "Geçmiş", () => _history.Items, _history.Remove, _history.Clear,
            Loc.T("Tüm geçmiş silinsin mi? Bu işlem geri alınamaz."));
    }

    private void OpenListTab(string key, string title, Func<IReadOnlyList<PageEntry>> source, Action<PageEntry> remove, Action clear, string question)
    {
        // Bir kayda tıklayınca adres yeni sekmede açılır; liste sekmesi yerinde kalır.
        OpenInternalTab(key, title, () =>
        {
            var page = new ListPage(title, source, url => _ = AddTabAsync(url), remove, clear, question);
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == key) is { } t) CloseTab(t); };
            return page;
        });
    }
}
