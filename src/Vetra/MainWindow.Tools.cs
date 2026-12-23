using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- İndirmeler

    private void UpdateDownloadsButton()
    {
        DownloadsBtn.Visibility = _prefs.ShowDownloadsButton || DownloadsPanel.Items.Any(i => i.IsLive) ? Visibility.Visible : Visibility.Collapsed;
        var active = DownloadsPanel.Items.Any(d => d.InProgress);
        DownloadsIcon.Fill = (System.Windows.Media.Brush)FindResource(active ? "Accent" : "FgMuted");
    }

    private void Downloads_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(DownloadsBtn)) return;
        _ = ShowDownloadsAsync();
    }

    private Task ShowDownloadsAsync()
    {
        DownloadsBtn.Visibility = Visibility.Visible;
        DownloadsDot.Visibility = Visibility.Collapsed;
        UpdateLayout();
        return DownloadsPanel.ShowAsync(this, DownloadsBtn, ShowDownloadsPage);
    }

    /// <summary>Tüm indirmeler (Ctrl+J): arama, filtre, tarih grupları ve satır eylemleriyle tam sayfa.</summary>
    private void ShowDownloadsPage()
    {
        if (!_isPrivate) DownloadsPanel.LoadRecords();
        OpenInternalTab("indirmeler", "İndirmeler", () =>
        {
            var page = new DownloadsPage();
            page.CloseRequested += () => { if (_tabs.FirstOrDefault(t => t.InternalKey == "indirmeler") is { } t) CloseTab(t); };
            return page;
        });
    }

    // ---------------------------------------------------------------- Yakınlaştırma (site başına hatırlanır)

    private bool _applyingZoom;
    private System.Windows.Threading.DispatcherTimer? _zoomSaveTimer;

    private static string? ZoomHost(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https") ? u.Host.ToLowerInvariant() : null;

    /// <summary>Gezinirken: site için kayıtlı oran varsa uygulanır, yoksa varsayılan genel yakınlaştırmaya dönülür.</summary>
    private void ApplySiteZoom(BrowserTab tab, VetraWebCore core)
    {
        if (ZoomHost(core.Source) is not { } host) return;
        var wanted = _prefs.ZoomFor(host);
        if (Math.Abs(tab.View.ZoomFactor - wanted) < 0.001) return;
        _applyingZoom = true;
        try { tab.View.ZoomFactor = wanted; } finally { _applyingZoom = false; }
        if (tab == Current) UpdateZoomIndicator();
    }

    private void OnZoomChanged(BrowserTab tab, VetraWebCore core)
    {
        if (tab == Current) UpdateZoomIndicator();
        if (_applyingZoom || _isPrivate || ZoomHost(core.Source) is not { } host) return;

        var factor = Math.Round(tab.View.ZoomFactor, 2);
        if (Math.Abs(factor - _prefs.EffectiveDefaultZoom()) < 0.001) _prefs.SiteZoom.Remove(host);
        else if (_prefs.SiteZoom.ContainsKey(host) || _prefs.SiteZoom.Count < 500) _prefs.SiteZoom[host] = factor;

        // Ctrl+tekerlek çok olay üretir: diske yazma kısa bir bekleme ile birleştirilir.
        _zoomSaveTimer ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        _zoomSaveTimer.Tick -= ZoomSaveTick;
        _zoomSaveTimer.Tick += ZoomSaveTick;
        _zoomSaveTimer.Stop();
        _zoomSaveTimer.Start();
    }

    private void ZoomSaveTick(object? sender, EventArgs e)
    {
        _zoomSaveTimer?.Stop();
        try { _prefs.Save(); } catch { }
    }

    /// <summary>Adres çubuğundaki "%125" göstergesi: varsayılan yakınlaştırmadan farklıyken görünür.</summary>
    private void UpdateZoomIndicator()
    {
        var factor = Current?.View.ZoomFactor ?? 1.0;
        var show = CurrentCore is not null && Math.Abs(factor - _prefs.EffectiveDefaultZoom()) > 0.001;
        ZoomBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) ZoomText.Text = $"%{Math.Round(factor * 100)}";
    }

    private void Zoom_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(ZoomBtn) || Current is null) return;
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        var root = new StackPanel { Margin = new Thickness(16) };
        var label = new TextBlock { FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
        void Refresh() => label.Text = $"%{Math.Round((Current?.View.ZoomFactor ?? 1.0) * 100)}";
        Button Btn(string text, Action action)
        {
            var b = new Button { Content = text, Padding = new Thickness(18, 7, 18, 7), Margin = new Thickness(4, 0, 4, 0), MinWidth = 64 };
            b.Click += (_, _) => { action(); Refresh(); };
            return b;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        row.Children.Add(Btn("−", () => ChangeZoom(-0.1)));
        row.Children.Add(Btn("Sıfırla", () => ChangeZoom(0)));
        row.Children.Add(Btn("+", () => ChangeZoom(+0.1)));
        root.Children.Add(label);
        root.Children.Add(row);
        root.Children.Add(new TextBlock
        {
            Text = _isPrivate ? "Gizli pencerede oran hatırlanmaz." : "Bu site için hatırlanır (Ctrl +, Ctrl −, Ctrl 0).",
            Foreground = Res("FgDim"), FontSize = 12, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
        });
        Refresh();
        _ = new PopupWindow(this, ZoomBtn, root, 300).ShowAsync();
    }

    // ---------------------------------------------------------------- Sayfayı kaydet, kaynağı göster, PDF

    private async Task SavePageAsync()
    {
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        try
        {
            if (await core.ShowSaveAsUIAsync() is { } file)
                ShowInfoBar(Loc.Fmt("Sayfa kaydedildi: {0}", Path.GetFileName(file)), "Klasörde göster",
                    () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\""));
        }
        catch (Exception ex) { ShowToast("Sayfa kaydedilemedi: " + ex.Message); }
    }

    /// <summary>Sayfa kaynağını yeni sekmede (view-source:) açar. Yalnızca http/https sayfalar için.</summary>
    private void ViewSource()
    {
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        _ = AddTabAsync("view-source:" + core.Source);
    }

    private async Task SavePdfAsync()
    {
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        var name = string.Concat((Current?.Title ?? "sayfa").Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("PDF olarak kaydet"),
            Filter = "PDF dosyası (*.pdf)|*.pdf",
            FileName = (name.Length > 0 ? name[..Math.Min(name.Length, 80)] : "sayfa") + ".pdf",
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (await core.PrintToPdfAsync(dialog.FileName)) ShowInfoBar("PDF kaydedildi: " + Path.GetFileName(dialog.FileName), "Klasörde göster",
                () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{dialog.FileName}\""));
            else ShowToast("PDF kaydedilemedi.");
        }
        catch (Exception ex) { ShowToast("PDF kaydedilemedi: " + ex.Message); }
    }

    // ---------------------------------------------------------------- Sayfada bul (Ctrl+F)

    private void ShowFindBar()
    {
        if (CurrentCore is null) return;
        var wasHidden = FindBar.Visibility != Visibility.Visible;
        FindBar.Visibility = Visibility.Visible;
        if (wasHidden) Anim.FadeIn(FindBar, -6, 160);
        FindBox.Focus();
        FindBox.SelectAll();
        if (FindBox.Text.Length > 0) _ = StartFindAsync();
    }

    private void HideFindBar()
    {
        if (FindBar.Visibility != Visibility.Visible) return;
        FindBar.Visibility = Visibility.Collapsed;
        foreach (var tab in _tabs)
        {
            try { tab.View.CoreWebView2?.Find.Stop(); } catch { }
        }
    }

    private async Task StartFindAsync()
    {
        if (CurrentCore is not { } core || _env is null) return;
        try
        {
            if (FindBox.Text.Length == 0) { core.Find.Stop(); FindCount.Text = ""; return; }
            var options = _env.CreateFindOptions();
            options.FindTerm = FindBox.Text;
            options.SuppressDefaultFindDialog = true;
            options.ShouldHighlightAllMatches = true;
            await core.Find.StartAsync(options);
            UpdateFindCount();
        }
        catch { FindCount.Text = ""; }
    }

    private void UpdateFindCount()
    {
        try
        {
            if (CurrentCore is not { } core || FindBox.Text.Length == 0) { FindCount.Text = ""; return; }
            var count = core.Find.MatchCount;
            FindCount.Text = count <= 0 ? Loc.T("Yok") : Loc.Fmt("{0}/{1}", Math.Max(1, core.Find.ActiveMatchIndex + 1), count);
            FindCount.Foreground = (System.Windows.Media.Brush)FindResource(count <= 0 ? "Danger" : "FgMuted");
        }
        catch { }
    }

    private void FindBox_TextChanged(object sender, TextChangedEventArgs e) => _ = StartFindAsync();

    private void FindBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { HideFindBar(); Current?.View.Focus(); e.Handled = true; }
        else if (e.Key == Key.Enter)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) FindPrev_Click(sender, e); else FindNext_Click(sender, e);
            e.Handled = true;
        }
    }

    private void FindNext_Click(object sender, RoutedEventArgs e) { try { CurrentCore?.Find.FindNext(); } catch { } }
    private void FindPrev_Click(object sender, RoutedEventArgs e) { try { CurrentCore?.Find.FindPrevious(); } catch { } }
    private void FindClose_Click(object sender, RoutedEventArgs e) => HideFindBar();

    // ---------------------------------------------------------------- Ekran görüntüsü

    /// <summary>Görünen sayfanın görüntüsünü Resimler\Vetra klasörüne PNG olarak kaydeder.</summary>
    private async Task SaveScreenshotAsync()
    {
        if (CurrentCore is not { } core) return;
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Vetra");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"Vetra {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            await using (var stream = File.Create(file))
                await core.CapturePreviewAsync(VetraCaptureImageFormat.Png, stream);
            ShowInfoBar("Ekran görüntüsü kaydedildi: " + Path.GetFileName(file), "Klasörde göster",
                () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\""));
        }
        catch (Exception ex)
        {
            ShowToast("Ekran görüntüsü alınamadı: " + ex.Message);
        }
    }

    /// <summary>Tüm kaydırılabilir sayfanın tam ekran görüntüsünü PNG olarak kaydeder.</summary>
    private async Task SaveFullPageScreenshotAsync()
    {
        if (CurrentCore is not { } core) return;
        try
        {
            var json = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", "{\"format\":\"png\",\"captureBeyondViewport\":true,\"fromSurface\":true}");
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var dataProp) || dataProp.GetString() is not { Length: > 0 } b64)
            {
                ShowToast("Ekran görüntüsü alınamadı.");
                return;
            }
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Vetra");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"Vetra Full {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
            await File.WriteAllBytesAsync(file, Convert.FromBase64String(b64));
            ShowInfoBar("Tam sayfa ekran görüntüsü kaydedildi: " + Path.GetFileName(file), "Klasörde göster",
                () => System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\""));
        }
        catch (Exception ex)
        {
            ShowToast("Ekran görüntüsü alınamadı: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- Resim içinde resim

    /// <summary>
    /// Menüden: sayfadaki en büyük (tercihen oynayan) videoyu küçük pencereye alır. Tarayıcı bunu reddederse
    /// (menü tıklaması sayfaya "kullanıcı hareketi" sayılmayabilir) videodaki düğme ya da Alt+P önerilir.
    /// </summary>
    private async Task PictureInPictureAsync()
    {
        if (CurrentCore is not { } core) return;
        try
        {
            var result = await core.ExecuteScriptAsync("window.__vetraPip ? window.__vetraPip() : 'off'");
            if (result.Contains("none")) { ShowToast("Bu sayfada küçültülecek bir video yok."); return; }
            if (result.Contains("off")) { ShowToast("Resim içinde resim bu sayfada kullanılamıyor (Ayarlar > Görünüm'den açılabilir)."); return; }
            await Task.Delay(700);
            var active = await core.ExecuteScriptAsync("!!document.pictureInPictureElement");
            if (result.Contains("requested") && active != "true")
                ShowToast("Videonun üzerine gelince çıkan \"Küçült\" düğmesine basın ya da Alt+P'ye basın.");
        }
        catch { }
    }

    // ---------------------------------------------------------------- Yerel form doldurma (adres / iletişim)

    private async Task FillProfileAsync()
    {
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        var p = _prefs.Profile;
        if (!p.HasAny)
        {
            ShowToast("Önce Ayarlar > Şifreler bölümünden iletişim bilgilerinizi girin.");
            OpenSettingsPage(5);
            return;
        }
        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            name = p.FullName,
            email = p.Email,
            tel = p.Phone,
            street = p.Address,
            city = p.City,
            zip = p.PostalCode,
            country = p.Country,
        });
        var script = """
            (function(d){
              var setter = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
              var tsetter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set;
              var filled = 0;
              function vis(el){ var r=el.getBoundingClientRect(),s=getComputedStyle(el); return r.width>0&&r.height>0&&s.display!=='none'&&s.visibility!=='hidden'; }
              function match(el){
                var a = (el.getAttribute('autocomplete')||'').toLowerCase();
                var k = ((el.name||'')+' '+(el.id||'')+' '+(el.placeholder||'')+' '+(el.getAttribute('aria-label')||'')).toLowerCase();
                var t = (el.type||'text').toLowerCase();
                if (t==='email' || a==='email' || /e-?mail|eposta/.test(k)) return d.email;
                if (t==='tel' || a==='tel' || /phone|telefon|tel\b|gsm|mobile/.test(k)) return d.tel;
                if (a==='postal-code' || /postal|zip|posta/.test(k)) return d.zip;
                if (a==='address-level2' || /city|sehir|şehir|ilce|ilçe/.test(k)) return d.city;
                if (a==='country' || a==='country-name' || /country|ulke|ülke/.test(k)) return d.country;
                if (a==='street-address' || a==='address-line1' || /address|adres|sokak|cadde/.test(k)) return d.street;
                if (a==='name' || /full.?name|ad.?soyad|isim|\bname\b/.test(k)) return d.name;
                return '';
              }
              var els = document.querySelectorAll('input,textarea');
              for (var i=0; i<els.length; i++){
                var el = els[i], t = (el.type||'text').toLowerCase();
                if (el.disabled || el.readOnly || t==='password' || t==='hidden' || !vis(el)) continue;
                var val = match(el);
                if (!val) continue;
                (el.tagName==='TEXTAREA' ? tsetter : setter).call(el, val);
                el.dispatchEvent(new Event('input', {bubbles:true}));
                el.dispatchEvent(new Event('change', {bubbles:true}));
                filled++;
              }
              return filled;
            })(__DATA__);
            """.Replace("__DATA__", payload);
        try
        {
            var res = await core.ExecuteScriptAsync(script);
            ShowToast(int.TryParse(res, out var n) && n > 0
                ? Loc.Fmt("{0} alan dolduruldu.", n)
                : "Bu sayfada eşleşen bir form alanı bulunamadı.");
        }
        catch { }
    }

    // ---------------------------------------------------------------- PWA: Siteyi uygulama olarak kurma

    private void InstallAsApp()
    {
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        var url = core.Source;
        var host = HostOf(url) ?? "Uygulama";
        var rawTitle = string.IsNullOrWhiteSpace(Current?.Title) ? host : Current!.Title;
        var safeTitle = string.Concat(rawTitle.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
        if (safeTitle.Length == 0) safeTitle = host;
        if (safeTitle.Length > 48) safeTitle = safeTitle[..48].Trim();

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var lnkPath = Path.Combine(desktop, safeTitle + ".lnk");
        var exe = File.Exists(Installer.InstalledExe) ? Installer.InstalledExe : (Environment.ProcessPath ?? "");
        if (string.IsNullOrEmpty(exe)) return;

        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Kısayol oluşturulamadı.");
            dynamic shell = Activator.CreateInstance(type)!;
            try
            {
                dynamic link = shell.CreateShortcut(lnkPath);
                link.TargetPath = exe;
                link.Arguments = $"--app=\"{url}\"";
                link.WorkingDirectory = Path.GetDirectoryName(exe);
                link.IconLocation = exe + ",0";
                link.Description = safeTitle;
                link.Save();
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
            }
            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }

            var ask = Msg.Show(this,
                Loc.Fmt("“{0}” masaüstüne uygulama kısayolu olarak eklendi. Şimdi uygulama penceresinde açılsın mı?", safeTitle),
                Loc.T("Uygulama olarak kur"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
            if (ask == MessageBoxResult.Yes)
                new MainWindow(isPrivate: false, startUrl: url, appMode: true).Show();
        }
        catch (Exception ex) { ShowToast("Uygulama kısayolu oluşturulamadı: " + ex.Message); }
    }
}
