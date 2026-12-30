using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Adres çubuğu önerileri

    /// <summary>Öneri satırı: Title ve Url (alt satır) görünür, Target açılacak adres (SwitchTab doluysa açık sekmeye geçer).</summary>
    private sealed record Suggestion(string Title, string Url, System.Windows.Media.Geometry Icon, string Target, BrowserTab? SwitchTab = null);

    private CancellationTokenSource? _suggestCts;

    private void AddressBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!AddressBox.IsKeyboardFocusWithin) { SuggestPopup.IsOpen = false; return; }
        var text = AddressBox.Text.Trim();
        _suggestCts?.Cancel();
        if (text.Length == 0 || text == CurrentCore?.Source) { SuggestPopup.IsOpen = false; return; }

        var list = LocalSuggestions(text);
        ShowSuggestions(list);

        var cts = _suggestCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            await Task.Delay(120, cts.Token);
            var merged = await WithRemoteSuggestionsAsync(text, cts.Token);
            if (merged is null) return;
            await Dispatcher.InvokeAsync(() =>
            {
                if (cts.IsCancellationRequested || AddressBox.Text.Trim() != text || !AddressBox.IsKeyboardFocusWithin) return;
                ShowSuggestions(merged);
            });
        }, cts.Token);
    }

    /// <summary>
    /// Yerel öneriler + arama motorunun önerileri (gizli pencerede ve ayar kapalıyken motora hiç sorulmaz).
    /// Motordan bir şey gelmezse null (yalnızca yerel liste yeterli).
    /// </summary>
    private async Task<List<Suggestion>?> WithRemoteSuggestionsAsync(string text, CancellationToken token)
    {
        if (_isPrivate || !_prefs.SearchSuggestions || Omnibox.IsAddressLike(text)) return null; // yazılan adresler motora gönderilmez
        var remote = await SearchSuggest.GetAsync(_prefs.SearchEngine, text, token);
        if (token.IsCancellationRequested || remote.Count == 0) return null;
        return await Dispatcher.InvokeAsync(() =>
        {
            var search = (System.Windows.Media.Geometry)FindResource("IconSearch");
            var engine = SearchEngines.NameFor(_prefs);
            // Tarayıcıların alışık olduğu sıra: önce yazdığınız (ara/git), sonra arama önerileri, en sonda yer imi ve geçmiş adresleri.
            var local = LocalSuggestions(text);
            var merged = new List<Suggestion>();
            if (local.Count > 0) merged.Add(local[0]);
            foreach (var r in remote)
            {
                if (merged.Count >= 6) break;
                if (merged.Any(m => m.Title.Equals(r, StringComparison.CurrentCultureIgnoreCase))) continue;
                merged.Add(new Suggestion(r, engine + " ile ara", search, Omnibox.Resolve(r) ?? r));
            }
            foreach (var l in local.Skip(1))
            {
                if (merged.Count >= 10) break;
                merged.Add(l);
            }
            return merged;
        });
    }

    private CancellationTokenSource? _pageSuggestCts;

    /// <summary>Ana sayfadaki arama kutusu için öneriler: aynı liste, sayfaya JSON olarak gönderilir ve kutunun altında gösterilir.</summary>
    private async Task SendStartPageSuggestionsAsync(string text)
    {
        if (text.Length > 300) text = text[..300];
        var core = CurrentCore;
        if (core is null || Current is not { IsStartPage: true }) return;
        _pageSuggestCts?.Cancel();
        var cts = _pageSuggestCts = new CancellationTokenSource();
        var query = text.Trim();

        void Send(List<Suggestion> list)
        {
            if (cts.IsCancellationRequested) return;
            var star = FindResource("IconStar"); var clock = FindResource("IconHistory"); var globe = FindResource("IconGlobe");
            var items = list.Select(x => new
            {
                t = x.Title, s = x.Url, u = x.Target,
                k = ReferenceEquals(x.Icon, star) ? "bookmark" : ReferenceEquals(x.Icon, clock) ? "history" : ReferenceEquals(x.Icon, globe) ? "go" : "search",
            });
            try { core.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new { type = "suggest", q = query, items })); } catch { }
        }

        if (query.Length == 0) { Send(new List<Suggestion>()); return; }
        Send(LocalSuggestions(query));
        try
        {
            await Task.Delay(120, cts.Token);
            var merged = await Task.Run(() => WithRemoteSuggestionsAsync(query, cts.Token), cts.Token);
            if (merged is not null) Send(merged);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Yazılanın kendisi (git / ara), sonra yer imleri ve geçmişten eşleşenler.</summary>
    private List<Suggestion> LocalSuggestions(string text)
    {
        var star = (System.Windows.Media.Geometry)FindResource("IconStar");
        var clock = (System.Windows.Media.Geometry)FindResource("IconHistory");
        var search = (System.Windows.Media.Geometry)FindResource("IconSearch");
        var globe = (System.Windows.Media.Geometry)FindResource("IconGlobe");
        var list = new List<Suggestion>();

        var target = Omnibox.ResolveTyped(text);
        if (target is not null)
        {
            var isSearch = target.StartsWith(SearchEngines.TemplateFor(_prefs).Split("{0}")[0], StringComparison.OrdinalIgnoreCase);
            list.Add(isSearch ? new Suggestion(text, SearchEngines.NameFor(_prefs) + " ile ara", search, target)
                              : new Suggestion(text, target.StartsWith("file:", StringComparison.Ordinal) ? "Dosyayı aç" : "Siteye git", globe, target));
        }

        bool Match(PageEntry p) => p.Url.Contains(text, StringComparison.OrdinalIgnoreCase) || p.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase);
        if (text.Length >= 2)
        {
            var winIcon = (System.Windows.Media.Geometry)FindResource("IconWindow");
            var openMatches = _tabs
                .Where(t => t != Current && t.Page is null &&
                            ((t.Title?.Contains(text, StringComparison.CurrentCultureIgnoreCase) ?? false) ||
                             ((t.TopLevelUrl ?? t.View.CoreWebView2?.Source ?? "").Contains(text, StringComparison.OrdinalIgnoreCase))))
                .Take(2);
            foreach (var t in openMatches)
            {
                var u = t.TopLevelUrl ?? t.View.CoreWebView2?.Source ?? "";
                var host = HostOf(u);
                list.Add(new Suggestion(t.Title, Loc.T("Açık sekmeye geç") + (host is null ? "" : " · " + host), winIcon, u, t));
            }
        }
        foreach (var b in _bookmarks.Items.Where(Match).Take(3)) list.Add(new Suggestion(b.Title.Length > 0 ? b.Title : b.Url, b.Url, star, b.Url));
        if (!_isPrivate)
        {
            var history = _history.Items.Where(Match)
                .GroupBy(h => h.Url, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(x => x.Time))
                .Select(g => g.First());
            foreach (var h in history)
            {
                if (list.Count >= 5) break;
                if (list.Any(x => x.Target.Equals(h.Url, StringComparison.OrdinalIgnoreCase))) continue;
                list.Add(new Suggestion(h.Title.Length > 0 ? h.Title : h.Url, h.Url, clock, h.Url));
            }
        }
        return list;
    }

    /// <summary>
    /// Öneri listesi kendiliğinden kapanmaz (StaysOpen): böylece açıkken sekmeye, kapatma düğmesine ya da başka bir yere
    /// yapılan ilk tıklama "boşa" gitmez. Liste; odak adres çubuğundan çıkınca, sekme değişince ya da pencere arka plana geçince kapanır.
    /// </summary>
    private void CloseSuggestions()
    {
        _suggestCts?.Cancel();
        SuggestPopup.IsOpen = false;
    }

    /// <summary>Sayfaya tıklandı (bkz. PageClicks): öneriler kapanır, yazı imleci adres çubuğundaysa klavye sayfaya geçer.</summary>
    internal void OnPageClicked(IntPtr window)
    {
        CloseSuggestions();
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase box && GetWindow(box) == this && _tabs.FirstOrDefault(t => t.Page is null && t.View.Owns(window)) is { } tab)
            tab.View.Focus();
    }

    private void AddressBox_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        UpdateAddressHighlight();
        Dispatcher.BeginInvoke(() => { if (!AddressBox.IsKeyboardFocusWithin && !SuggestList.IsMouseOver) CloseSuggestions(); },
                               System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ShowSuggestions(List<Suggestion> list)
    {
        SuggestList.ItemsSource = list;
        SuggestList.SelectedIndex = -1;
        SuggestPopup.IsOpen = list.Count > 0 && AddressBox.IsKeyboardFocusWithin;
    }

    private void AddressBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!SuggestPopup.IsOpen) return;
        var count = SuggestList.Items.Count;
        switch (e.Key)
        {
            case Key.Down: SuggestList.SelectedIndex = (SuggestList.SelectedIndex + 1) % count; e.Handled = true; break;
            case Key.Up: SuggestList.SelectedIndex = SuggestList.SelectedIndex <= 0 ? count - 1 : SuggestList.SelectedIndex - 1; e.Handled = true; break;
            case Key.Escape: SuggestPopup.IsOpen = false; e.Handled = true; break;
            case Key.Enter when SuggestList.SelectedItem is Suggestion chosen:
                OpenSuggestion(chosen); e.Handled = true; break;
        }
    }

    private void SuggestList_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(SuggestList, source) is ListBoxItem { DataContext: Suggestion chosen })
            OpenSuggestion(chosen);
    }

    private void OpenSuggestion(Suggestion chosen)
    {
        CloseSuggestions();
        if (chosen.SwitchTab is { } switchTab && _tabs.Contains(switchTab))
        {
            TabList.SelectedItem = switchTab;
            switchTab.View.Focus();
            return;
        }
        if (CurrentCore is { } core) { core.Navigate(chosen.Target); Current!.View.Focus(); }
        else _ = AddTabAsync(chosen.Target);
    }

    private void AddressBox_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AddressBox };
        void Add(string header, Action action, bool enabled = true)
        {
            var mi = new MenuItem { Header = Loc.T(header), IsEnabled = enabled, MinWidth = 200 };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        var hasSel = AddressBox.SelectionLength > 0;
        var hasText = AddressBox.Text.Length > 0;
        var hasClip = Clipboard.ContainsText() && !string.IsNullOrWhiteSpace(Clipboard.GetText());

        Add("Kes", () => AddressBox.Cut(), hasSel);
        Add("Kopyala", () => AddressBox.Copy(), hasSel || hasText);
        Add("Yapıştır", () => AddressBox.Paste(), hasClip);
        Add("Yapıştır ve git", () =>
        {
            if (!Clipboard.ContainsText()) return;
            var target = Omnibox.ResolveTyped(Clipboard.GetText());
            if (target is null) return;
            CloseSuggestions();
            if (CurrentCore is { } core) { core.Navigate(target); Current?.View.Focus(); }
            else _ = AddTabAsync(target);
        }, hasClip);
        menu.Items.Add(new Separator { Margin = new Thickness(8, 3, 8, 3) });
        Add("Tümünü seç", () => { AddressBox.Focus(); AddressBox.SelectAll(); }, hasText);
        AddressBox.ContextMenu = menu;
    }
}
