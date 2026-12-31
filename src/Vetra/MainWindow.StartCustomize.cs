using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Vetra;

/// <summary>Ana sayfadaki "Özelleştir" paneli ve odak süresi. Seçimler ayarlara yazılır, açık ana sayfalar yeniden yüklenmeden güncellenir.</summary>
public partial class MainWindow
{
    private string[]? _layoutBeforePreset; // "Önceki düzene dön"
    private BrowserTab? _customizing;      // paneli açık olan sekme

    private static readonly DispatcherTimer FocusTimer = new() { Interval = TimeSpan.FromMinutes(25) };
    private static StartWidgets.FocusState _focus = new();
    private static bool _focusHooked;

    private void OnStartCustomize(string body)
    {
        if (Current is not { } tab) return;
        var sep = body.IndexOf('|');
        var action = sep < 0 ? body : body[..sep];
        var value = sep < 0 ? "" : body[(sep + 1)..];
        if (value.Length > 60_000) return;
        switch (action)
        {
            case "open":
                _customizing = tab;
                _layoutBeforePreset = null;
                UpdateStartPages(content: false);
                StartCustomize.MarkShown(_prefs, DateTime.UtcNow);
                _prefs.Save();
                return;
            case "close": _customizing = null; UpdateStartPages(content: false); return;
            case "all": _customizing = null; UpdateStartPages(content: false); OpenStartPageSettings(); return;
            case "photo": UseOwnPhoto(); return;
            case "undo":
                if (_layoutBeforePreset is not { } before) return;
                StartCustomize.Restore(_prefs, before);
                _layoutBeforePreset = null;
                break;
            default:
                var snapshot = action == "preset" ? StartCustomize.Snapshot(_prefs) : null;
                if (!StartCustomize.Apply(_prefs, action, value)) return;
                if (snapshot is not null) _layoutBeforePreset ??= snapshot;
                if (action == "accent") ThemeManager.Apply(_prefs); // vurgu rengi bütün pencerelerde ortaktır
                break;
        }
        _prefs.Save();
        foreach (var window in Application.Current.Windows.OfType<MainWindow>().ToList())
        {
            window.UpdateStartPages();
            foreach (var page in window._tabs.Select(t => t.Page).OfType<SettingsPage>()) page.Reload();
        }
    }

    /// <summary>Kayıtlı fotoğraf varsa ona geçer; yoksa ya da zaten kullanılıyorsa yenisi seçilir.</summary>
    private void UseOwnPhoto()
    {
        if (!File.Exists(StartPage.BackgroundImagePath) || _prefs.StartBackground == "image")
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = Loc.T("Ana sayfa için fotoğraf seçin"),
                Filter = "Resimler (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp",
            };
            if (dialog.ShowDialog(this) != true) return;
            if (!SettingsPage.SaveStartPhoto(dialog.FileName)) { ShowToast("Bu resim kullanılamadı."); return; }
        }
        OnStartCustomize("bg|image");
    }

    private string StartPageHtml(BrowserTab tab, string? knownPhoto = null)
        => StartPage.Build(tab.StartToken, SearchEngines.NameFor(_prefs), TopSites(), AppState.TotalBlocked, _prefs, StartWidgetSection(), _isPrivate, knownPhoto);

    /// <summary>Bu penceredeki açık ana sayfaları yerinde günceller: arama kutusuna yazılan kalır, sayfa titremez.</summary>
    /// <param name="content">false: yalnızca panel açılıp kapanır.</param>
    private void UpdateStartPages(bool content = true)
    {
        foreach (var tab in _tabs.Where(t => t.IsStartPage).ToList())
        {
            if (tab.View.CoreWebView2 is not { } core || IsWebAddress(core.Source)) continue;
            var open = tab == _customizing;
            var message = System.Text.Json.JsonSerializer.Serialize(new
            {
                type = "page", open,
                html = content ? StartPageHtml(tab, tab.StartPhotoKey) : null,
                panel = open ? StartCustomize.Panel(_prefs, _layoutBeforePreset is not null, File.Exists(StartPage.BackgroundImagePath), DateTime.UtcNow) : null,
            });
            if (content) tab.StartPhotoKey = StartPage.PhotoKey(_prefs);
            try { core.PostWebMessageAsJson(message); } catch { /* sekme kapandı */ }
        }
    }

    // ------------------------------------------------------------------ Odak süresi

    private static void StartFocus(string minutes)
    {
        if (!int.TryParse(minutes, out var m) || m is not (5 or 25 or 50)) return;
        if (!_focusHooked)
        {
            _focusHooked = true;
            FocusTimer.Tick += (_, _) => StopFocus(done: true);
        }
        _focus = new(DateTime.UtcNow.AddMinutes(m), Minutes: m);
        FocusTimer.Stop();
        FocusTimer.Interval = TimeSpan.FromMinutes(m);
        FocusTimer.Start();
        RefreshFocus();
    }

    private static void StopFocus(bool done)
    {
        FocusTimer.Stop();
        _focus = new(JustDone: done);
        RefreshFocus();
        if (!done || Application.Current is not { } app) return;
        // Sayfada ne açıksa açık olsun görülsün; başka programdaysa görev çubuğundaki simge yanıp söner.
        var windows = app.Windows.OfType<MainWindow>().ToList();
        if ((windows.FirstOrDefault(w => w.IsActive) ?? windows.FirstOrDefault()) is not { } window) return;
        window.ShowInfoBar("Süre doldu. Biraz dinlenin.", "Tamam", window.HideInfoBar, icon: "IconHistory");
        if (!window.IsActive) WindowStyling.Flash(window);
    }

    private static void RefreshFocus() => RefreshWidget(StartWidgets.Focus, _ => StartWidgets.FocusBody(_focus), includePrivate: true);
}
