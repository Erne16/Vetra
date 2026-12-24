using System.Windows;
using System.Windows.Controls;

namespace Vetra;

/// <summary>
/// Bölünmüş ekran: iki sekme yan yana gösterilir. Her biri tam özellikli ayrı bir sekmedir (adres çubuğu, bul, yakınlaştırma,
/// doldurma hep "etkin" sekmeye uygulanır); bir bölmeye tıklamak o sekmeyi etkin yapar.
/// </summary>
public partial class MainWindow
{
    private GridSplitter? _splitter;

    private void ApplySplitLayout()
    {
        var current = Current;
        var partner = current?.SplitPartner;
        var splitting = current is { Page: null } && partner is { Page: null } && _tabs.Contains(partner);

        _splitter ??= new GridSplitter
        {
            Width = 6, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, ResizeDirection = GridResizeDirection.Columns,
            Background = (System.Windows.Media.Brush)FindResource("Border"), ShowsPreview = false, Cursor = System.Windows.Input.Cursors.SizeWE,
        };
        if (!ContentHost.Children.Contains(_splitter))
        {
            Grid.SetColumn(_splitter, 1);
            ContentHost.Children.Add(_splitter);
        }
        _splitter.Visibility = splitting ? Visibility.Visible : Visibility.Collapsed;
        // Öbür yarı uyutulmuş ya da henüz yüklenmemiş olabilir; uyandırılmazsa boş kalır, tıklanmaz ve yazılmaz.
        if (splitting && partner!.LazyUrl is not null) _ = EnsureTabLoadedAsync(partner);

        foreach (var tab in _tabs)
        {
            FrameworkElement el = tab.Page is not null ? tab.Page : tab.View;
            if (!splitting || (tab != current && tab != partner))
            {
                Grid.SetColumn(el, 0); Grid.SetColumnSpan(el, 3);
                continue;
            }
            var leftFirst = _tabs.IndexOf(current!) < _tabs.IndexOf(partner!);
            var isLeft = (tab == current) == leftFirst;
            Grid.SetColumn(el, isLeft ? 0 : 2); Grid.SetColumnSpan(el, 1);
        }
        if (!splitting)
        {
            ContentHost.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            ContentHost.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        }
    }

    /// <summary>Etkin sekmenin yanına yeni bir sekme açar (ya da bölünme açıksa kapatır).</summary>
    private async Task ToggleSplitAsync()
    {
        if (Current is not { Page: null } tab) return;
        if (tab.SplitPartner is { } p)
        {
            p.SplitPartner = null; tab.SplitPartner = null;
            p.LastActiveUtc = DateTime.UtcNow; // az önce ekrandaydı, hemen uyutulmasın
            foreach (var t in _tabs) t.View.Visibility = t == Current ? Visibility.Visible : Visibility.Collapsed;
            ApplySplitLayout();
            return;
        }
        await AddTabAsync(null, container: tab.ContainerName);
        var created = Current; // AddTabAsync yeni sekmeyi seçer
        if (created is null || created == tab) return;
        tab.SplitPartner = created; created.SplitPartner = tab;
        tab.View.Visibility = Visibility.Visible;
        ApplySplitLayout();
    }

    private void SplitWithTab(BrowserTab other)
    {
        if (Current is not { Page: null } cur || other.Page is not null || cur == other) return;
        if (cur.SplitPartner is { } oldCur) { oldCur.SplitPartner = null; oldCur.LastActiveUtc = DateTime.UtcNow; }
        if (other.SplitPartner is { } oldOther) oldOther.SplitPartner = null;
        cur.SplitPartner = other;
        other.SplitPartner = cur;
        foreach (var t in _tabs) t.View.Visibility = t == cur || t == other ? Visibility.Visible : Visibility.Collapsed;
        ApplySplitLayout();
    }

    private async Task OpenUrlInSplitAsync(string url)
    {
        var originTab = Current;
        if (originTab is not { Page: null }) { await AddTabAsync(url); return; }
        await AddTabAsync(url, originTab.IsDisposable, originTab.ContainerName, originTab.DisposableProfile);
        if (Current is { } created && created != originTab)
        {
            if (originTab.SplitPartner is { } old) old.SplitPartner = null;
            originTab.SplitPartner = created;
            created.SplitPartner = originTab;
            originTab.View.Visibility = Visibility.Visible;
            ApplySplitLayout();
        }
    }

    /// <summary>Bölmeye tıklanınca o sekme etkin olur (adres çubuğu ve kısayollar ona geçer).</summary>
    private void HookSplitFocus(BrowserTab tab)
    {
        if (tab.View.CoreWebView2 is not { } core) return;
        core.GotFocus += (_, _) =>
        {
            // Bildirim geç gelebilir; klavye bu arada öbür yarıya döndüyse sekme değiştirilmez.
            if (Current is { } c && c != tab && c.SplitPartner == tab && tab.View.HasNativeFocus) TabList.SelectedItem = tab;
        };
    }
}
