using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Vetra;

/// <summary>Modernleştirilmiş geçmiş ve yer imleri sayfası: tarih grupları, site logoları, hızlı filtre ve satır bazlı silme.</summary>
public partial class ListPage : UserControl
{
    public string Title { get; }
    public event Action? CloseRequested;

    private readonly Func<IReadOnlyList<PageEntry>> _source;
    private readonly Action<string> _open;
    private readonly Action<PageEntry> _remove;
    private readonly Action _clear;
    private readonly string _clearQuestion;
    private readonly bool _showDateGroups;
    private string _range = "all";

    private sealed class ListRow
    {
        public bool IsHeader { get; init; }
        public bool IsEntry => !IsHeader;
        public string HeaderText { get; init; } = "";
        public PageEntry? Entry { get; init; }
        /// <summary>Aynı gün aynı adrese yapılan tüm ziyaretler (satır bir kez gösterilir, silince hepsi silinir).</summary>
        public List<PageEntry> Entries { get; init; } = new();
        public string Title { get; init; } = "";
        public string Subtitle { get; set; } = "";
        public string? Url { get; init; }
        public string TimeText { get; init; } = "";
        public ImageSource? Icon { get; init; }
        public string Initial { get; init; } = "?";
        public Brush AvatarBrush { get; init; } = Brushes.Gray;
        public string DeleteTip { get; init; } = "Sil";
    }

    private static readonly Brush[] AvatarPalette = new[]
    {
        "#4C8BF5", "#7C6BFF", "#3FB97C", "#E08B3C", "#E05A6D", "#38A3C7",
    }.Select(hex =>
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return (Brush)b;
    }).ToArray();

    public ListPage(string title, Func<IReadOnlyList<PageEntry>> source, Action<string> open,
                      Action<PageEntry> remove, Action clear, string clearQuestion, bool showDateGroups = false)
    {
        InitializeComponent();
        Title = Loc.T(title);
        _source = source;
        _open = open;
        _remove = remove;
        _clear = clear;
        _clearQuestion = Loc.T(clearQuestion);
        _showDateGroups = showDateGroups;
        TitleText.Text = Title;
        if (_showDateGroups) DateFilterBar.Visibility = Visibility.Visible;
        if (_showDateGroups) ClearBtn.Content = Loc.T("Geçmişi temizle");
        BuildContextMenu();
        Rebuild();
        Loaded += (_, _) => FilterBox.Focus();
    }

    private static Brush BrushFor(string key)
    {
        var h = 17;
        foreach (var ch in key) h = unchecked(h * 31 + ch);
        return AvatarPalette[(int)((uint)h % (uint)AvatarPalette.Length)];
    }

    private static string HostOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return "";
        return u.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? u.Host[4..] : u.Host;
    }

    private string DateBucket(DateTime time, DateTime today)
    {
        var d = time.ToLocalTime().Date;
        if (d == today) return Loc.T("Bugün");
        if (d == today.AddDays(-1)) return Loc.T("Dün");
        if (d >= today.AddDays(-6)) return Loc.T("Bu hafta");
        return Loc.T("Daha önce");
    }

    private void Rebuild()
    {
        var q = FilterBox.Text.Trim();
        ClearFilterBtn.Visibility = q.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var all = _source();
        var today = DateTime.Now.Date;
        var filtered = all.Where(e =>
        {
            if (_showDateGroups)
            {
                var d = e.Time.ToLocalTime().Date;
                var inRange = _range switch
                {
                    "today" => d == today,
                    "yesterday" => d == today.AddDays(-1),
                    "week" => d >= today.AddDays(-6),
                    "month" => d >= today.AddDays(-29),
                    _ => true,
                };
                if (!inRange) return false;
            }
            if (q.Length == 0) return true;
            return e.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                   e.Url.Contains(q, StringComparison.OrdinalIgnoreCase);
        }).ToList();
        if (_showDateGroups) filtered = filtered.OrderByDescending(e => e.Time).ToList();   // geçmiş: en yeni üstte, gün grupları bölünmez

        var deleteTip = Loc.T("Sil");
        var rows = new List<ListRow>(filtered.Count + 4);
        string? currentBucket = null;
        // Geçmişte aynı gün aynı adrese yapılan tekrar ziyaretler tek satırda toplanır ("3 kez").
        var seen = new Dictionary<string, ListRow>();
        foreach (var e in filtered)
        {
            if (_showDateGroups)
            {
                var dayKey = e.Time.ToLocalTime().Date.ToString("yyyyMMdd") + "|" + e.Url;
                if (seen.TryGetValue(dayKey, out var dup)) { dup.Entries.Add(e); continue; }
                var bucket = DateGroups.Header(e.Time, today);
                if (bucket != currentBucket)
                {
                    currentBucket = bucket;
                    rows.Add(new ListRow { IsHeader = true, HeaderText = bucket });
                }
            }
            var host = HostOf(e.Url);
            var displayTitle = string.IsNullOrWhiteSpace(e.Title) ? (host.Length > 0 ? host : e.Url) : e.Title;
            var localTime = e.Time.ToLocalTime();
            var timeText = localTime.Date == today ? localTime.ToString("HH:mm") : localTime.ToString("dd.MM.yyyy HH:mm");
            var seed = host.Length > 0 ? host : displayTitle;
            var row = new ListRow
            {
                Entry = e,
                Entries = new List<PageEntry> { e },
                Title = displayTitle,
                Subtitle = host.Length > 0 ? host : e.Url,
                Url = e.Url,
                TimeText = timeText,
                Icon = SiteIcons.ImageFor(e.Url),
                Initial = seed.Length > 0 ? char.ToUpperInvariant(seed[0]).ToString() : "?",
                AvatarBrush = BrushFor(seed),
                DeleteTip = deleteTip,
            };
            rows.Add(row);
            if (_showDateGroups) seen[e.Time.ToLocalTime().Date.ToString("yyyyMMdd") + "|" + e.Url] = row;
        }
        foreach (var r in rows.Where(r => r.Entries.Count > 1))
            r.Subtitle = r.Subtitle + " · " + Loc.Fmt("{0} kez", r.Entries.Count);

        Items.ItemsSource = rows;
        if (_showDateGroups)
        {
            var missing = SiteIcons.Missing(filtered.Select(e => e.Url), 40);
            FetchIconsBtn.Visibility = missing.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            FetchIconsBtn.Content = Loc.Fmt("Eksik simgeleri indir ({0})", missing.Count);
            _missingIcons = missing;
        }
        EmptyState.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = filtered.Count == all.Count
            ? Loc.Fmt("{0} kayıt", all.Count)
            : Loc.Fmt("{0} / {1} kayıt", filtered.Count, all.Count);
    }

    private void OpenSelected()
    {
        if (Items.SelectedItem is ListRow { Entry: { } entry }) _open(entry.Url);
    }

    private void DeleteSelected()
    {
        var selected = Items.SelectedItems.OfType<ListRow>().Where(r => r.IsEntry).ToList();
        if (selected.Count == 0) return;
        var index = Items.SelectedIndex;
        foreach (var r in selected) foreach (var en in r.Entries) _remove(en);
        Rebuild();
        if (Items.Items.Count > 0)
        {
            var next = Math.Min(index, Items.Items.Count - 1);
            if (Items.Items[next] is ListRow { IsHeader: true } && next + 1 < Items.Items.Count) next++;
            Items.SelectedIndex = next;
        }
    }

    /// <summary>Satır sağ tık menüsü: aç, adresi kopyala, bu siteden tüm kayıtları sil, seçilenleri sil.</summary>
    private void BuildContextMenu()
    {
        var menu = new ContextMenu();
        MenuItem Add(string header, Action action, Func<bool>? enabled = null)
        {
            var mi = new MenuItem { Header = Loc.T(header), MinWidth = 220 };
            mi.Click += (_, _) => action();
            menu.Opened += (_, _) => mi.IsEnabled = enabled?.Invoke() ?? true;
            menu.Items.Add(mi);
            return mi;
        }
        Func<IEnumerable<ListRow>> sel = () => Items.SelectedItems.OfType<ListRow>().Where(r => r.IsEntry);
        Add("Aç", () => { foreach (var r in sel().Take(10)) _open(r.Entry!.Url); }, () => sel().Any());
        Add("Adresi kopyala", () => { try { Clipboard.SetText(string.Join("\n", sel().Select(r => r.Entry!.Url))); } catch { } }, () => sel().Any());
        menu.Items.Add(new Separator());
        Add("Bu siteden tüm kayıtları sil", () =>
        {
            var hosts = sel().Select(r => HostOf(r.Entry!.Url)).Where(h => h.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var targets = _source().Where(p => hosts.Contains(HostOf(p.Url))).ToList();
            if (targets.Count == 0) return;
            var ok = Msg.Show(Window.GetWindow(this), Loc.Fmt("{0} sitesinden {1} kayıt silinsin mi?", string.Join(", ", hosts), targets.Count), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (ok != MessageBoxResult.Yes) return;
            foreach (var t in targets) _remove(t);
            Rebuild();
        }, () => sel().Any(r => HostOf(r.Entry!.Url).Length > 0));
        Add("Seçilenleri sil", DeleteSelected, () => sel().Any());
        Items.ContextMenu = menu;
        // Sağ tık, üzerindeki satırı seçer (zaten seçili değilse); böylece menü doğru satıra uygulanır.
        Items.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject src && ItemsControl.ContainerFromElement(Items, src) is ListBoxItem { IsSelected: false } lbi && lbi.DataContext is ListRow { IsEntry: true })
            {
                Items.SelectedItems.Clear();
                lbi.IsSelected = true;
            }
        };
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e) => Rebuild();

    private void ClearFilter_Click(object sender, RoutedEventArgs e)
    {
        FilterBox.Clear();
        FilterBox.Focus();
    }

    private void DateFilter_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && _range != tag)
        {
            _range = tag;
            if (IsLoaded) Rebuild();
        }
    }

    private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e) { } // tek tıklama zaten açıyor; çift açılmasın

    private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Ctrl/Shift ile tıklamak çoklu seçimdir, sayfa açmaz.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
        if (sender is FrameworkElement { DataContext: ListRow { Entry: { } entry } })
            _open(entry.Url);
    }

    private void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { DataContext: ListRow row })
        {
            foreach (var en in row.Entries) _remove(en);
            Rebuild();
        }
    }

    private List<string> _missingIcons = new();

    private async void FetchIcons_Click(object sender, RoutedEventArgs e)
    {
        FetchIconsBtn.IsEnabled = false;
        FetchIconsBtn.Content = Loc.T("İndiriliyor…");
        await SiteIcons.FetchManyAsync(_missingIcons);
        FetchIconsBtn.IsEnabled = true;
        Rebuild();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_source().Count == 0) return;
        if (_showDateGroups && sender is Button btn)
        {
            // Geçmiş: zaman aralığı seçilir (son 1 saat, bugün, son 7 gün, tümü).
            var menu = new ContextMenu { PlacementTarget = btn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            void Range(string header, Func<PageEntry, bool> match)
            {
                var mi = new MenuItem { Header = Loc.T(header), MinWidth = 200 };
                mi.Click += (_, _) =>
                {
                    var targets = _source().Where(match).ToList();
                    if (targets.Count == 0) return;
                    var ok = Msg.Show(Window.GetWindow(this), Loc.Fmt("{0} kayıt silinsin mi? Bu işlem geri alınamaz.", targets.Count), Title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (ok != MessageBoxResult.Yes) return;
                    foreach (var t in targets) _remove(t);
                    Rebuild();
                };
                menu.Items.Add(mi);
            }
            var now = DateTime.Now;
            Range("Son 1 saat", p => p.Time.ToLocalTime() >= now.AddHours(-1));
            Range("Bugün", p => p.Time.ToLocalTime().Date == now.Date);
            Range("Son 7 gün", p => p.Time.ToLocalTime().Date >= now.Date.AddDays(-6));
            menu.Items.Add(new Separator());
            Range("Tüm geçmiş", _ => true);
            menu.IsOpen = true;
            return;
        }
        var answer = Msg.Show(Window.GetWindow(this), _clearQuestion, Title, MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer == MessageBoxResult.Yes)
        {
            _clear();
            Rebuild();
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (!string.IsNullOrEmpty(FilterBox.Text)) { FilterBox.Clear(); e.Handled = true; return; }
            CloseRequested?.Invoke();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && Items.SelectedItem is ListRow { Entry: not null })
        {
            OpenSelected();
            e.Handled = true;
        }
        else if (e.Key == Key.Delete && Items.IsKeyboardFocusWithin)
        {
            DeleteSelected();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && FilterBox.IsKeyboardFocusWithin && Items.Items.Count > 0)
        {
            var firstEntry = Enumerable.Range(0, Items.Items.Count).FirstOrDefault(i => Items.Items[i] is ListRow { IsEntry: true });
            Items.SelectedIndex = firstEntry;
            (Items.ItemContainerGenerator.ContainerFromIndex(firstEntry) as FrameworkElement)?.Focus();
            e.Handled = true;
        }
    }
}
