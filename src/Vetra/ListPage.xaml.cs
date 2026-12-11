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
        public string Title { get; init; } = "";
        public string Subtitle { get; init; } = "";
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
                    _ => true,
                };
                if (!inRange) return false;
            }
            if (q.Length == 0) return true;
            return e.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                   e.Url.Contains(q, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        var deleteTip = Loc.T("Sil");
        var rows = new List<ListRow>(filtered.Count + 4);
        string? currentBucket = null;
        foreach (var e in filtered)
        {
            if (_showDateGroups)
            {
                var bucket = DateBucket(e.Time, today);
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
            rows.Add(new ListRow
            {
                Entry = e,
                Title = displayTitle,
                Subtitle = host.Length > 0 ? $"{host} · {e.Url}" : e.Url,
                TimeText = timeText,
                Icon = SiteIcons.ImageFor(e.Url),
                Initial = seed.Length > 0 ? char.ToUpperInvariant(seed[0]).ToString() : "?",
                AvatarBrush = BrushFor(seed),
                DeleteTip = deleteTip,
            });
        }

        Items.ItemsSource = rows;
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
        if (Items.SelectedItem is not ListRow { Entry: { } entry }) return;
        var index = Items.SelectedIndex;
        _remove(entry);
        Rebuild();
        if (Items.Items.Count > 0)
        {
            var next = Math.Min(index, Items.Items.Count - 1);
            if (Items.Items[next] is ListRow { IsHeader: true } && next + 1 < Items.Items.Count) next++;
            Items.SelectedIndex = next;
        }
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

    private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ListRow { Entry: { } entry } })
            _open(entry.Url);
    }

    private void RowDelete_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: PageEntry entry })
        {
            _remove(entry);
            Rebuild();
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_source().Count == 0) return;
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
