using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Sekme çubuğunun boş yerine sağ tık (Chrome / Brave gibi)

    private const int WM_NCRBUTTONUP = 0x00A5;
    private const int WM_CONTEXTMENU = 0x007B;
    private const int WM_ENDSESSION = 0x0016;
    private const int HTCAPTION = 2;

    private void InstallTabStripHook()
    {
        if (PresentationSource.FromVisual(this) is HwndSource src) src.AddHook(TabStripHook);
    }

    private IntPtr TabStripHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Başlık alanının boş yerine sağ tık: Windows'un "Geri yükle / Taşı / Boyutlandır" menüsü yerine tarayıcı menüsü.
        if (msg == WM_NCRBUTTONUP && wParam.ToInt32() == HTCAPTION || msg == WM_CONTEXTMENU && IsCursorOverTabStrip())
        {
            handled = true;
            Dispatcher.BeginInvoke(ShowTabStripMenu);
        }
        if (msg == WM_ENDSESSION && wParam != IntPtr.Zero) OnWindowsSessionEnd();
        return IntPtr.Zero;
    }

    private bool IsCursorOverTabStrip()
    {
        try { return TabStrip.IsVisible && TabStrip.IsMouseOver; } catch { return false; }
    }

    private void ShowTabStripMenu()
    {
        var menu = new ContextMenu { PlacementTarget = TabStrip, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        menu.SetValue(Grid.IsSharedSizeScopeProperty, true);
        void Item(string icon, string header, Action action, bool enabled = true)
        {
            var glyph = new System.Windows.Shapes.Path
            {
                Data = (System.Windows.Media.Geometry)FindResource(icon), Width = 15, Height = 15, Stretch = System.Windows.Media.Stretch.Uniform,
                Fill = (System.Windows.Media.Brush)FindResource("FgMuted"),
            };
            var item = new MenuItem { Header = Loc.T(header), Icon = glyph, IsEnabled = enabled, MinWidth = 260 };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        Item("IconPlus", "Yeni sekme", () => _ = AddTabAsync(null));
        Item("IconRefresh", "Kapatılan sekmeyi yeniden aç", ReopenClosedTab, _closedTabs.Count > 0);
        menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        Item("IconStar", "Tüm sekmeleri yer imlerine ekle", BookmarkAllTabs, _tabs.Any(t => IsWebAddress(t.View.CoreWebView2?.Source)));
        Item("IconSidebar", _prefs.VerticalTabs ? "Sekmeleri üstte göster" : "Sekmeleri solda göster", ToggleVerticalTabs);
        Item("IconBookmarks", _prefs.ShowBookmarksBar ? "Yer imleri çubuğunu gizle" : "Yer imleri çubuğunu göster", ToggleBookmarksBar);
        menu.Opened += (_, _) => Anim.FadeIn(menu, -4, 140);
        menu.IsOpen = true;
    }

    private void BookmarkAllTabs()
    {
        var added = 0;
        foreach (var t in _tabs.ToList())
        {
            var url = t.View.CoreWebView2?.Source;
            if (!IsWebAddress(url) || t.NoTrace || _bookmarks.Contains(url!)) continue;
            _bookmarks.Toggle(url!, string.IsNullOrWhiteSpace(t.Title) ? url! : t.Title);
            added++;
        }
        UpdateStar();
        if (_prefs.ShowBookmarksBar) RebuildBookmarksBar();
        ShowToast(Loc.Fmt("{0} sekme yer imlerine eklendi", added));
    }
}
