using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Gezinme

    private void Back_Click(object sender, RoutedEventArgs e) { if (CurrentCore?.CanGoBack == true) CurrentCore.GoBack(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { if (CurrentCore?.CanGoForward == true) CurrentCore.GoForward(); }

    private void Back_RightClick(object sender, MouseButtonEventArgs e) { e.Handled = true; _ = ShowHistoryMenuAsync(BackBtn, back: true); }
    private void Forward_RightClick(object sender, MouseButtonEventArgs e) { e.Handled = true; _ = ShowHistoryMenuAsync(ForwardBtn, back: false); }

    /// <summary>
    /// Geri/ileri düğmesine sağ tık: bu sekmenin geçmişindeki önceki / sonraki sayfalar. WebView2'nin kendi geçmiş listesi API'si
    /// olmadığı için DevTools protokolü kullanılır (Page.getNavigationHistory / Page.navigateToHistoryEntry).
    /// </summary>
    private async Task ShowHistoryMenuAsync(FrameworkElement anchor, bool back)
    {
        if (CurrentCore is not { } core) return;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getNavigationHistory", "{}"));
            var root = doc.RootElement;
            var current = root.GetProperty("currentIndex").GetInt32();
            var entries = root.GetProperty("entries");
            var list = new List<(int Id, string Title, string Url)>();
            if (back) for (var i = current - 1; i >= 0 && list.Count < 15; i--) list.Add(ReadEntry(entries[i]));
            else for (var i = current + 1; i < entries.GetArrayLength() && list.Count < 15; i++) list.Add(ReadEntry(entries[i]));
            if (list.Count == 0) return;

            var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            menu.SetValue(Grid.IsSharedSizeScopeProperty, true);
            foreach (var (id, title, url) in list)
            {
                var shown = title.Length > 0 ? title : url;
                var item = new MenuItem { Header = shown.Length > 58 ? shown[..58] + "…" : shown, ToolTip = url, MinWidth = 260 };
                var entryId = id;
                item.Click += async (_, _) =>
                {
                    try { await core.CallDevToolsProtocolMethodAsync("Page.navigateToHistoryEntry", $"{{\"entryId\":{entryId}}}"); } catch { }
                };
                menu.Items.Add(item);
            }
            menu.Opened += (_, _) => Anim.FadeIn(menu, -4, 130);
            menu.IsOpen = true;
        }
        catch { /* geçmiş alınamadı: menü açılmaz */ }

        static (int, string, string) ReadEntry(System.Text.Json.JsonElement e)
            => (e.GetProperty("id").GetInt32(),
                e.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "",
                e.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "");
    }
    private void Reload_Click(object sender, RoutedEventArgs e)
    {
        if (Current is { IsLoading: true } loading)
        {
            // Yüklenirken düğme "durdur" olur.
            CurrentCore?.Stop();
            loading.IsLoading = false;
            UpdateLoadingUi();
        }
        else
        {
            CurrentCore?.Reload();
        }
    }

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key; // Alt basılıyken Enter "System" olarak gelir
        if (key == Key.Enter)
        {
            var text = AddressBox.Text.Trim();
            // Ctrl+Enter: "vetra" -> www.vetra.com
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && text.Length > 0 &&
                !text.Any(ch => ch is '.' or ' ' or ':' or '/'))
                text = "www." + text + ".com";

            var target = Omnibox.ResolveTyped(text);
            if (target is not null)
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
                {
                    _ = AddTabAsync(target); // Alt+Enter: yeni sekmede aç
                }
                else if (CurrentCore is not null)
                {
                    CurrentCore.Navigate(target);
                    Current!.View.Focus();
                }
            }
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            UpdateAddress(force: true);
            Current?.View.Focus();
            e.Handled = true;
        }
    }

    private void AddressBox_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        UpdateAddressHighlight();
        Dispatcher.BeginInvoke(() => AddressBox.SelectAll());
    }

    // ---------------------------------------------------------------- Kısayollar

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    /// <summary>Türkçe/Avrupa klavyelerinde AltGr = Ctrl+Sağ Alt: # $ { [ ] @ gibi karakterler bu şekilde yazılır, kısayol sayılmaz.</summary>
    private static bool IsAltGr(bool ctrl, bool alt) => ctrl && alt && (GetAsyncKeyState(0xA5) & 0x8000) != 0;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        var alt = Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);
        if (IsAltGr(ctrl, alt)) return;

        var command = ShortcutMap.ResolveCustom(_prefs.CustomShortcuts, key, ctrl, shift, alt) ?? MapKey(key, ctrl, shift, alt);
        if (command == "stop" && AddressBox.IsKeyboardFocusWithin) command = null; // adres çubuğunda Esc kendi işini yapar

        if (command is not null)
        {
            HandleShortcut(command);
            e.Handled = true;
        }
    }

    /// <summary>Tuş birleşimini komut adına çevirir (sayfa içi betikteki tablonun aynısı).</summary>
    private static string? MapKey(Key key, bool ctrl, bool shift, bool alt)
    {
        if (ctrl && !alt && !shift)
        {
            switch (key)
            {
                case Key.T: return "newtab";
                case Key.W: case Key.F4: return "closetab";
                case Key.L: case Key.E: return "address";
                case Key.R: return "reload";
                case Key.F5: return "hardreload";
                case Key.D: return "bookmark";
                case Key.H: return "history";
                case Key.OemComma: return "settings";
                case Key.Tab: case Key.PageDown: return "nexttab";
                case Key.PageUp: return "prevtab";
                case Key.N: return "newwindow";
                case Key.P: return "print";
                case Key.O: return "openfile";
                case Key.K: return "palette";
                case Key.S: return "savepage";
                case Key.U: return "viewsource";
                case Key.F: return "find";
                case Key.J: return "downloads";
                case Key.OemPlus: case Key.Add: return "zoomin";
                case Key.OemMinus: case Key.Subtract: return "zoomout";
                case Key.D0: case Key.NumPad0: return "zoomreset";
            }
            var digit = DigitOf(key);
            if (digit > 0) return "tab" + digit;
        }
        else if (ctrl && alt && !shift)
        {
            var digit = DigitOf(key);
            if (digit > 0) return "ws" + digit;
        }
        else if (ctrl && shift && !alt)
        {
            switch (key)
            {
                case Key.Tab: return "prevtab";
                case Key.O: return "bookmarks";
                case Key.B: return "bookmarksbar";
                case Key.N: return "privatewindow";
                case Key.T: return "reopentab";
                case Key.R: return "hardreload";
                case Key.W: return "closewindow";
                case Key.I: case Key.J: return "devtools";
                case Key.C: return "copyurl";
                case Key.Delete: return "cleardata";
            }
        }
        else if (alt && !ctrl && !shift)
        {
            switch (key)
            {
                case Key.Left: return "back";
                case Key.Right: return "forward";
                case Key.D: return "address";
                case Key.Home: return "home";
            }
        }
        else if (!ctrl && !alt && !shift)
        {
            switch (key)
            {
                case Key.F5: return "reload";
                case Key.F6: return "address";
                case Key.F11: return "fullscreen";
                case Key.F12: return "devtools";
                case Key.Escape: return "stop";
            }
        }
        return null;
    }

    private static int DigitOf(Key key) => key switch
    {
        >= Key.D1 and <= Key.D9 => key - Key.D0,
        >= Key.NumPad1 and <= Key.NumPad9 => key - Key.NumPad0,
        _ => 0,
    };

    /// <summary>Hem araç çubuğundan hem sayfa içinden gelen kısayolların ortak girişi.</summary>
    private void HandleShortcut(string command)
    {
        switch (command)
        {
            case "newtab": _ = AddTabAsync(null); break;
            case "closetab": if (Current is { } t) _ = RequestCloseAsync(t); break;
            case "address": AddressBox.Focus(); break;
            case "reload": CurrentCore?.Reload(); break;
            case "hardreload": HardReload(); break;
            case "newwindow": new MainWindow(isPrivate: false).Show(); break;
            case "closewindow": Close(); break;
            case "reopentab": ReopenClosedTab(); break;
            case "openfile": OpenLocalFile(); break;
            case "print": CurrentCore?.ShowPrintUI(VetraPrintDialogKind.Browser); break;
            case "palette": ShowPalette(); break;
            case "reader": _ = OpenReaderAsync(); break;
            case "savepage": _ = SavePageAsync(); break;
            case "viewsource": ViewSource(); break;
            case "savepdf": _ = SavePdfAsync(); break;
            case "devtools": CurrentCore?.OpenDevToolsWindow(); break;
            case "fullscreen": SetFullscreen(!_fullscreen); break;
            case "home": GoHome(); break;
            case "stop":
                // Esc: önce açık olan küçük şeyleri kapatır (öneriler, bulma çubuğu), sonra yüklemeyi durdurur / tam ekrandan çıkar.
                if (SuggestPopup.IsOpen) SuggestPopup.IsOpen = false;
                else if (FindBar.Visibility == Visibility.Visible) { HideFindBar(); Current?.View.Focus(); }
                else StopOrExitFullscreen();
                break;
            case "cleardata": ShowSettings(); break;
            case "back": if (CurrentCore?.CanGoBack == true) CurrentCore.GoBack(); break;
            case "forward": if (CurrentCore?.CanGoForward == true) CurrentCore.GoForward(); break;
            case "bookmark": ToggleBookmark(); break;
            case "bookmarks": ShowBookmarks(); break;
            case "bookmarksbar": ToggleBookmarksBar(); break;
            case "importbookmarks": ImportBookmarksHtml(); break;
            case "exportbookmarks": ExportBookmarksHtml(); break;
            case "history": ShowHistory(); break;
            case "allowhttp": AllowHttpOnce(); break;
            case "settings": ShowSettings(); break;
            case "privatewindow": OpenPrivateWindow(); break;
            case "nexttab": CycleTab(+1); break;
            case "prevtab": CycleTab(-1); break;
            case "find": ShowFindBar(); break;
            case "downloads": ShowDownloadsPage(); break;
            case "zoomin": ChangeZoom(+0.1); break;
            case "zoomout": ChangeZoom(-0.1); break;
            case "zoomreset": ChangeZoom(0); break;
            case "screenshot": _ = SaveScreenshotAsync(); break;
            case "fullscreenshot": _ = SaveFullPageScreenshotAsync(); break;
            case "forcedark": ToggleForceDarkCurrentSite(); break;
            case "qr": _ = ShowQrPopupAsync(AddrQrBtn.IsVisible ? (FrameworkElement)AddrQrBtn : MenuBtn); break;
            case "picker": _ = StartElementPickerAsync(); break;
            case "sidenotes":
                if (!_prefs.ShowSideRail) { _prefs.ShowSideRail = true; _prefs.Save(); ApplySideRailVisibility(); }
                OpenNotesDrawer();
                break;
            case "togglesiderail":
                _prefs.ShowSideRail = !_prefs.ShowSideRail;
                _prefs.Save();
                ApplySideRailVisibility();
                break;
            case "copyurl":
                if (IsWebAddress(CurrentCore?.Source))
                {
                    try { Clipboard.SetText(CurrentCore!.Source); ShowToast("Adres kopyalandı."); } catch { }
                }
                break;
            default:
                // "tab1".."tab9": Ctrl+1..9. "ws1".."ws9": Ctrl+Alt+1..9.
                if (command.Length == 4 && command.StartsWith("tab", StringComparison.Ordinal) && char.IsAsciiDigit(command[3]))
                    SelectTabByNumber(command[3] - '0');
                else if (command.Length == 3 && command.StartsWith("ws", StringComparison.Ordinal) && char.IsAsciiDigit(command[2]))
                    SwitchWorkspaceByIndex(command[2] - '0');
                break;
        }
    }

    /// <summary>Ctrl+1..8: etkin çalışma alanındaki o sıradaki sekme, Ctrl+9: son sekme.</summary>
    private void SelectTabByNumber(int number)
    {
        var visible = _tabs.Where(t => !t.IsHiddenByWorkspace).ToList();
        if (visible.Count == 0 || number < 1) return;
        var index = number >= 9 ? visible.Count - 1 : number - 1;
        if (index < visible.Count) TabList.SelectedItem = visible[index];
    }

    // ---------------------------------------------------------------- Tam ekran (F11 ve sayfadaki video/oyun tam ekranı)

    private bool _fullscreen;
    private bool _htmlFullscreen;
    private WindowState _stateBeforeFullscreen;
    private Rect _boundsBeforeFullscreen;

    /// <summary>Tam ekranda sekme şeridi ve araç çubuğu gizlenir, pencere görev çubuğunu da kaplar.</summary>
    private void SetFullscreen(bool on)
    {
        if (on == _fullscreen) return;
        _fullscreen = on;

        var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
        if (on)
        {
            _stateBeforeFullscreen = WindowState;
            _boundsBeforeFullscreen = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;

            TabStrip.Visibility = Visibility.Collapsed;
            ToolbarBar.Visibility = Visibility.Collapsed;
            LoadingBar.Visibility = Visibility.Collapsed;
            InfoBar.Visibility = Visibility.Collapsed;
            UpdateBar.Visibility = Visibility.Collapsed;
            BookmarksBar.Visibility = Visibility.Collapsed;
            VTabPanel.Visibility = Visibility.Collapsed;
            VTabSplitter.Visibility = Visibility.Collapsed;
            VTabTopHeader.Visibility = Visibility.Collapsed;
            SideRail.Visibility = Visibility.Collapsed;
            CloseSideDrawer();
            if (chrome is not null) chrome.ResizeBorderThickness = new Thickness(0);

            WindowState = WindowState.Normal;
            RootGrid.Margin = new Thickness(0);
            var monitor = WindowStyling.GetMonitorBounds(this);
            Left = monitor.Left; Top = monitor.Top; Width = monitor.Width; Height = monitor.Height;
            Topmost = true; // görev çubuğunun üstünde kalsın
        }
        else
        {
            Topmost = false;
            TabStrip.Visibility = Visibility.Visible;
            ToolbarBar.Visibility = Visibility.Visible;
            ApplyBookmarksBar();
            ApplyVerticalTabs();
            ApplySideRailVisibility();
            if (_infoPrimary is not null || _infoSecondary is not null) InfoBar.Visibility = Visibility.Visible;
            RefreshUpdateBar();
            if (chrome is not null) chrome.ResizeBorderThickness = new Thickness(6);

            Left = _boundsBeforeFullscreen.Left; Top = _boundsBeforeFullscreen.Top;
            Width = _boundsBeforeFullscreen.Width; Height = _boundsBeforeFullscreen.Height;
            WindowState = _stateBeforeFullscreen;
            OnWindowStateChanged();
            UpdateLoadingUi();
        }
    }

    /// <summary>Sayfadan gelen (anahtarı doğrulanmış) mesajlar: "komut" ya da "komut|veri".</summary>
    private void HandleMessage(string body, bool isStartPageMessage)
    {
        var sep = body.IndexOf('|');
        var command = sep < 0 ? body : body[..sep];
        if (command == "addsite") { if (isStartPageMessage) AddShortcutFromStartPage(); return; }
        if (command == "cz") { if (isStartPageMessage) OnStartCustomize(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "w") { if (isStartPageMessage) OnStartWidget(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "suggest") { if (isStartPageMessage) _ = SendStartPageSuggestionsAsync(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "tilemenu") { if (isStartPageMessage) ShowTileMenu(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "vtr")
        {
            if (!isStartPageMessage && Current is { InPageTranslated: true } vt && CurrentCore is { } vc) _ = OnTranslateBatchAsync(vt, vc, sep < 0 ? "" : body[(sep + 1)..]);
            return;
        }
        if (command.StartsWith("vault-", StringComparison.Ordinal) && !_prefs.UsePasswords) return; // kapatılmadan önce açılmış sayfa
        if (command == "vault-form") { OnLoginFormDetected(); return; }
        if (command == "vault-focus") { ShowFillPopup(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "vault-blur") { HideFillPopupSoon(); return; }
        if (command == "vault-key") { OnFillPopupKey(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "vault-user") { OnUsernameStep(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "vault-save") { OnCredentialsSubmitted(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "pick") { if (!isStartPageMessage) HandlePickedSelector(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "allowphishing") { AllowPhishingOnce(); return; }
        if (command == "phishingback") { PhishingGoBack(); return; }
        if (command == "glance") { _ = OpenGlanceAsync(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "gesture") { HandleGesture(sep < 0 ? "" : body[(sep + 1)..]); return; }
        if (command == "search")
        {
            if (!isStartPageMessage) return;
            var text = sep < 0 ? "" : body[(sep + 1)..];
            if (text.Length > 2000) text = text[..2000];
            var target = Omnibox.Resolve(text);
            if (target is not null) CurrentCore?.Navigate(target);
            return;
        }
        HandleShortcut(command);
    }

    private void OpenLocalFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Dosya aç"),
            Filter = Loc.T("Vetra'nın açabildikleri|*.pdf;*.html;*.htm;*.mhtml;*.txt;*.png;*.jpg;*.jpeg;*.gif;*.webp;*.svg;*.mp4;*.webm;*.mp3;*.ogg;*.wav|Tüm dosyalar|*.*"),
        };
        if (dialog.ShowDialog(this) == true && Omnibox.LocalFile(dialog.FileName) is { } url) _ = AddTabAsync(url);
    }

    private void HandleGesture(string seq)
    {
        switch (seq)
        {
            case "L":
                if (CurrentCore?.CanGoBack == true) CurrentCore.GoBack();
                break;
            case "R":
                if (CurrentCore?.CanGoForward == true) CurrentCore.GoForward();
                break;
            case "D":
                _ = AddTabAsync(null);
                break;
            case "DR":
                if (Current is { } t) _ = RequestCloseAsync(t);
                break;
            case "U":
                if (CurrentCore is { } c) _ = c.ExecuteScriptAsync("window.scrollTo({top:0,behavior:'smooth'})");
                break;
        }
    }

    private void CycleTab(int step)
    {
        var visible = _tabs.Where(t => !t.IsHiddenByWorkspace).ToList();
        if (visible.Count < 2) return;
        var cur = Current is not null ? visible.IndexOf(Current) : -1;
        var next = cur < 0 ? 0 : (cur + step + visible.Count) % visible.Count;
        TabList.SelectedItem = visible[next];
    }
}
