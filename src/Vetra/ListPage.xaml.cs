using System.Windows.Controls;
using System.Windows;
using System.Windows.Input;

namespace Vetra;

/// <summary>Geçmiş ve yer imleri için ortak liste penceresi: ara, aç, sil, temizle.</summary>
public partial class ListPage : UserControl
{
    public string Title { get; }
    public event Action? CloseRequested;

    private readonly Func<IReadOnlyList<PageEntry>> _source;
    private readonly Action<string> _open;
    private readonly Action<PageEntry> _remove;
    private readonly Action _clear;
    private readonly string _clearQuestion;

    public ListPage(string title, Func<IReadOnlyList<PageEntry>> source, Action<string> open,
                      Action<PageEntry> remove, Action clear, string clearQuestion)
    {
        InitializeComponent();
        Title = title;
        _source = source;
        _open = open;
        _remove = remove;
        _clear = clear;
        _clearQuestion = clearQuestion;
        Rebuild();
        Loaded += (_, _) => FilterBox.Focus();
    }

    private void Rebuild()
    {
        var q = FilterBox.Text.Trim();
        var all = _source();
        var shown = string.IsNullOrEmpty(q)
            ? all.ToList()
            : all.Where(e => e.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                             e.Url.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        Items.ItemsSource = shown;
        CountText.Text = shown.Count == all.Count ? Loc.Fmt("{0} kayıt", all.Count) : Loc.Fmt("{0} / {1} kayıt", shown.Count, all.Count);
    }

    private void OpenSelected()
    {
        if (Items.SelectedItem is PageEntry entry)
        {
            _open(entry.Url);
        }
    }

    private void DeleteSelected()
    {
        if (Items.SelectedItem is not PageEntry entry) return;
        var index = Items.SelectedIndex;
        _remove(entry);
        Rebuild();
        if (Items.Items.Count > 0) Items.SelectedIndex = Math.Min(index, Items.Items.Count - 1);
    }

    private void FilterBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => Rebuild();
    private void Items_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();
    private void Delete_Click(object sender, RoutedEventArgs e) => DeleteSelected();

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
        if (e.Key == Key.Escape) { CloseRequested?.Invoke(); e.Handled = true; }
        else if (e.Key == Key.Enter && Items.SelectedItem is not null) { OpenSelected(); e.Handled = true; }
        else if (e.Key == Key.Delete && Items.IsKeyboardFocusWithin) { DeleteSelected(); e.Handled = true; }
        else if (e.Key == Key.Down && FilterBox.IsKeyboardFocusWithin && Items.Items.Count > 0)
        {
            Items.SelectedIndex = Math.Max(Items.SelectedIndex, 0);
            (Items.ItemContainerGenerator.ContainerFromIndex(Items.SelectedIndex) as FrameworkElement)?.Focus();
            e.Handled = true;
        }
    }
}
