using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Geçmiş düğmesi: önce küçük pencere, oradan "Tümünü göster"

    private void History_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(HistoryBtn)) return;
        ShowHistoryPanel();
    }

    private void ShowHistoryPanel()
    {
        Brush Res(string key) => (Brush)FindResource(key);
        PopupWindow? popup = null;
        var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };

        var header = new DockPanel { LastChildFill = false, Margin = new Thickness(2, 0, 0, 10) };
        header.Children.Add(new TextBlock { Text = Loc.T("Geçmiş"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), VerticalAlignment = VerticalAlignment.Center });
        var all = new Button { Content = Loc.T("Tümünü göster"), Padding = new Thickness(12, 5, 12, 5) };
        DockPanel.SetDock(all, Dock.Right);
        all.Click += (_, _) => { popup?.CloseOnce(); ShowHistory(); };
        header.Children.Add(all);
        root.Children.Add(header);

        var search = new TextBox { Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 0, 10) };
        System.Windows.Automation.AutomationProperties.SetName(search, Loc.T("Geçmişte ara"));
        root.Children.Add(search);

        var list = new StackPanel();
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 400, Content = list };
        root.Children.Add(scroll);

        var iconBtn = new Button { Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        root.Children.Add(iconBtn);

        List<string> missing = new();
        void Fill()
        {
            list.Children.Clear();
            var q = search.Text.Trim();
            var rows = _history.Items
                .Where(h => q.Length == 0 || h.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || h.Url.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                .OrderByDescending(h => h.Time)
                .GroupBy(h => h.Url).Select(g => g.First())
                .Take(15).ToList();
            missing = SiteIcons.Missing(rows.Select(r => r.Url), 30);
            iconBtn.Visibility = missing.Count > 0 && !_isPrivate ? Visibility.Visible : Visibility.Collapsed;
            iconBtn.Content = Loc.Fmt("Eksik simgeleri indir ({0})", missing.Count);
            if (rows.Count == 0)
            {
                list.Children.Add(new TextBlock { Text = Loc.T(q.Length > 0 ? "Eşleşen kayıt yok." : "Henüz geçmiş yok."), Foreground = Res("FgMuted"), Margin = new Thickness(4, 18, 4, 18), HorizontalAlignment = HorizontalAlignment.Center });
                return;
            }
            var today = DateTime.Now.Date;
            string? bucket = null;
            foreach (var h in rows)
            {
                var b = DateGroups.Header(h.Time, today);
                if (b != bucket)
                {
                    bucket = b;
                    list.Children.Add(new TextBlock { Text = b, Foreground = Res("FgDim"), FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, list.Children.Count == 0 ? 0 : 10, 0, 4) });
                }
                var url = h.Url;
                var host = HostOf(url) ?? url;
                if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
                var title = string.IsNullOrWhiteSpace(h.Title) ? host : h.Title;
                var row = new Border { Padding = new Thickness(10, 8, 8, 8), Margin = new Thickness(0, 0, 0, 6), CornerRadius = new CornerRadius(10), Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), Cursor = Cursors.Hand, ToolTip = url };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var avatar = SiteAvatar.Create(url, title, 34);
                avatar.Margin = new Thickness(0, 0, 12, 0);
                avatar.VerticalAlignment = VerticalAlignment.Center;
                grid.Children.Add(avatar);
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(texts, 1);
                texts.Children.Add(new TextBlock { Text = title, Foreground = Res("Fg"), FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
                texts.Children.Add(new TextBlock { Text = host, Foreground = Res("FgMuted"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
                grid.Children.Add(texts);
                var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                Grid.SetColumn(right, 2);
                var when = new TextBlock { Text = h.Time.ToLocalTime().ToString("HH:mm"), Foreground = Res("FgDim"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
                var del = new Button { Style = (Style)FindResource("RowDeleteButton"), ToolTip = Loc.T("Geçmişten sil"), Visibility = Visibility.Collapsed,
                    Content = new System.Windows.Shapes.Path { Data = (Geometry)FindResource("IconClose"), Fill = Res("FgMuted"), Width = 11, Height = 11, Stretch = Stretch.Uniform } };
                del.Click += (_, e) =>
                {
                    e.Handled = true;
                    foreach (var x in _history.Items.Where(x => x.Url == url).ToList()) _history.Remove(x);
                    Fill();
                };
                right.Children.Add(when); right.Children.Add(del);
                grid.Children.Add(right);
                row.Child = grid;
                row.MouseEnter += (_, _) => { row.Background = Res("BgPressed"); del.Visibility = Visibility.Visible; when.Visibility = Visibility.Collapsed; };
                row.MouseLeave += (_, _) => { row.Background = Res("BgField"); del.Visibility = Visibility.Collapsed; when.Visibility = Visibility.Visible; };
                row.MouseLeftButtonUp += (_, _) => { popup?.CloseOnce(); _ = AddTabAsync(url); };
                list.Children.Add(row);
            }
        }
        iconBtn.Click += async (_, _) =>
        {
            iconBtn.IsEnabled = false;
            iconBtn.Content = Loc.T("İndiriliyor…");
            await SiteIcons.FetchManyAsync(missing);
            iconBtn.IsEnabled = true;
            Fill();
        };
        search.TextChanged += (_, _) => Fill();
        Fill();
        search.Loaded += (_, _) => search.Focus();

        popup = new PopupWindow(this, HistoryBtn, root, 460);
        _ = popup.ShowAsync();
    }
}
