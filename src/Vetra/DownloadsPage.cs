using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Vetra;

/// <summary>İndirmeler sayfası (Ctrl+J): arama, durum filtreleri, tarih grupları; her satırda aç / klasörde göster / kaldır / sil.</summary>
public sealed class DownloadsPage : UserControl
{
    public event Action? CloseRequested;

    private readonly TextBox _filter = new();
    private readonly TextBlock _placeholder = new();
    private readonly StackPanel _list = new();
    private readonly StackPanel _empty = new();
    private readonly TextBlock _count = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private string _state = "all";
    private string _signature = "";
    private readonly Dictionary<DownloadItem, FrameworkElement> _rows = new(); // liste yenilenince açık doğrulama kutusu kapanmasın

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    public DownloadsPage()
    {
        DownloadsPanel.LoadRecords();
        Background = Res("BgFrame");
        Foreground = Res("Fg");
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        PreviewKeyDown += OnPreviewKeyDown;

        var outer = new Grid { MaxWidth = 960, Margin = new Thickness(28, 24, 28, 20) };
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // Başlık ve eylemler
        var head = new DockPanel { Margin = new Thickness(2, 0, 2, 16) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        var folder = new Button { Content = Loc.T("Klasörü aç"), Padding = new Thickness(15, 7, 15, 7) };
        folder.Click += (_, _) => DownloadsPanel.OpenFolder(DownloadsPanel.Items.LastOrDefault()?.Path);
        var clear = new Button { Content = Loc.T("Listeyi temizle"), Padding = new Thickness(15, 7, 15, 7), Margin = new Thickness(8, 0, 0, 0) };
        clear.Click += (_, _) =>
        {
            if (!DownloadsPanel.Items.Any(i => !i.IsActive)) return;
            var answer = Msg.Show(Window.GetWindow(this), "Bitmiş indirmelerin listesi temizlensin mi? Dosyalar silinmez.", "İndirmeler", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Yes) DownloadsPanel.ClearFinished();
        };
        buttons.Children.Add(folder); buttons.Children.Add(clear);
        head.Children.Add(buttons);
        var titleRow = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titleRow.Children.Add(new TextBlock { Text = Loc.T("İndirmeler"), FontSize = 28, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), VerticalAlignment = VerticalAlignment.Center });
        _count.FontSize = 12.5; _count.Margin = new Thickness(0, 2, 0, 0); _count.Foreground = Res("FgMuted");
        titleRow.Children.Add(_count);
        head.Children.Add(titleRow);
        outer.Children.Add(head);

        // Arama kutusu ve durum filtreleri
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        Grid.SetRow(top, 1);
        var box = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)Application.Current.FindResource("ControlCornerRadius"), Height = 36 };
        var bg = new Grid();
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bg.Children.Add(new Path { Data = (Geometry)Application.Current.FindResource("IconSearch"), Fill = Res("FgDim"), Width = 16, Height = 16, Stretch = Stretch.Uniform, Margin = new Thickness(14, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        var inner = new Grid();
        Grid.SetColumn(inner, 1);
        _filter.Style = (Style)Application.Current.FindResource("BareTextBox");
        _filter.FontSize = 14; _filter.VerticalContentAlignment = VerticalAlignment.Center; _filter.Padding = new Thickness(4, 0, 8, 0);
        System.Windows.Automation.AutomationProperties.SetName(_filter, Loc.T("İndirmelerde ara"));
        _filter.TextChanged += (_, _) => { _placeholder.Visibility = _filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; Rebuild(); };
        _placeholder.Text = Loc.T("Ara…"); _placeholder.Foreground = Res("FgDim"); _placeholder.FontSize = 14; _placeholder.Margin = new Thickness(6, 0, 0, 0); _placeholder.VerticalAlignment = VerticalAlignment.Center; _placeholder.IsHitTestVisible = false;
        inner.Children.Add(_filter); inner.Children.Add(_placeholder);
        bg.Children.Add(inner);
        box.Child = bg;
        top.Children.Add(box);

        var pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-12, 8, 0, 0) };
        void Pill(string label, string tag, bool on = false)
        {
            var rb = new RadioButton { Content = Loc.T(label), Tag = tag, GroupName = "DlState", IsChecked = on, Style = (Style)Application.Current.FindResource("FilterPill") };
            rb.Checked += (_, _) => { if (_state != tag) { _state = tag; if (IsLoaded) Rebuild(); } };
            pills.Children.Add(rb);
        }
        Pill("Tümü", "all", true); Pill("Devam eden", "active"); Pill("Tamamlanan", "done"); Pill("İnemeyen", "failed");
        top.Children.Add(pills);
        outer.Children.Add(top);

        // Liste
        var host = new Grid();
        Grid.SetRow(host, 2);
        host.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Padding = new Thickness(0, 0, 8, 0) });
        _empty.VerticalAlignment = VerticalAlignment.Center; _empty.HorizontalAlignment = HorizontalAlignment.Center; _empty.Visibility = Visibility.Collapsed;
        _empty.Children.Add(new Path { Data = (Geometry)Application.Current.FindResource("IconDownload"), Fill = Res("FgDim"), Width = 38, Height = 38, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) });
        _empty.Children.Add(new TextBlock { Text = Loc.T("İndirme bulunamadı."), FontSize = 14, Foreground = Res("FgMuted"), HorizontalAlignment = HorizontalAlignment.Center });
        host.Children.Add(_empty);
        outer.Children.Add(host);
        Content = outer;

        Loaded += (_, _) =>
        {
            DownloadsPanel.Items.CollectionChanged += OnItemsChanged;
            _watch.Tick += OnWatch; _watch.Start();
            Rebuild();
            _filter.Focus();
        };
        Unloaded += (_, _) =>
        {
            DownloadsPanel.Items.CollectionChanged -= OnItemsChanged;
            _watch.Tick -= OnWatch; _watch.Stop();
        };
    }

    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Rebuild();

    /// <summary>Bir indirme bitince ya da dosya silinince (filtre sonucu değişebilir) liste yenilenir.</summary>
    private void OnWatch(object? sender, EventArgs e)
    {
        var sig = string.Join('|', DownloadsPanel.Items.Select(i => (i.IsActive ? "a" : i.IsDone ? (i.FileExists ? "d" : "m") : "f")));
        if (sig == _signature) return;
        Rebuild();
    }

    private void Rebuild()
    {
        var q = _filter.Text.Trim();
        var all = DownloadsPanel.Items.ToList();
        _signature = string.Join('|', all.Select(i => (i.IsActive ? "a" : i.IsDone ? (i.FileExists ? "d" : "m") : "f")));
        var shown = all.Where(i =>
            (_state switch { "active" => i.IsActive, "done" => i.IsDone, "failed" => i.IsFailed, _ => true }) &&
            (q.Length == 0 || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || i.Url.Contains(q, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(i => i.Time).ToList();

        foreach (var card in _list.Children.OfType<Border>()) (card.Child as Panel)?.Children.Clear(); // satırlar yeniden kullanılır
        _list.Children.Clear();
        StackPanel? group = null;
        var today = DateTime.Now.Date;
        string? bucket = null;
        foreach (var item in shown)
        {
            var b = DateGroups.Header(item.Time, today);
            if (b != bucket)
            {
                bucket = b;
                _list.Children.Add(new TextBlock { Text = b, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), Margin = new Thickness(2, 14, 2, 8) });
                group = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
                _list.Children.Add(new Border { Style = (Style)Application.Current.FindResource("Card"), Child = group });
            }
            if (!_rows.TryGetValue(item, out var row)) _rows[item] = row = DownloadRow.Create(item, () => Window.GetWindow(this));
            group!.Children.Add(row);
        }
        foreach (var gone in _rows.Keys.Except(all).ToList()) _rows.Remove(gone);
        _empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _count.Text = shown.Count == all.Count ? Loc.Fmt("{0} dosya", all.Count) : Loc.Fmt("{1} dosyadan {0} tanesi", shown.Count, all.Count);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (!string.IsNullOrEmpty(_filter.Text)) { _filter.Clear(); e.Handled = true; return; }
        CloseRequested?.Invoke();
        e.Handled = true;
    }
}
