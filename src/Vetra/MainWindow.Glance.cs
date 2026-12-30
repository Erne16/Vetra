using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    private async Task OpenGlanceAsync(string rawUrl)
    {
        if (!_prefs.GlanceEnabled || !IsWebAddress(rawUrl)) return;

        Brush Res(string key) => (Brush)FindResource(key);

        var currentUrl = rawUrl;
        var titleBlock = new TextBlock
        {
            Text = HostOf(rawUrl) ?? rawUrl,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("Fg"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        var openBtn = new Button
        {
            Content = Loc.T("Yeni sekmede aç"),
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 12,
            Margin = new Thickness(0, 0, 6, 0),
        };
        var copyBtn = new Button
        {
            Content = Loc.T("Bağlantıyı kopyala"),
            Padding = new Thickness(10, 4, 10, 4),
            FontSize = 12,
            Margin = new Thickness(0, 0, 6, 0),
        };
        var closeBtn = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Width = 28,
            Height = 28,
            ToolTip = Loc.T("Kapat"),
            Content = new System.Windows.Shapes.Path
            {
                Style = (Style)FindResource("Icon"),
                Data = (Geometry)FindResource("IconClose"),
                Width = 12,
                Height = 12,
            },
        };

        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleBlock, 0);
        barGrid.Children.Add(titleBlock);

        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        rightBtns.Children.Add(openBtn);
        rightBtns.Children.Add(copyBtn);
        rightBtns.Children.Add(closeBtn);
        Grid.SetColumn(rightBtns, 1);
        barGrid.Children.Add(rightBtns);

        var header = new Border
        {
            Background = Res("BgToolbar"),
            BorderBrush = Res("Border"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(14, 8, 10, 8),
            Child = barGrid,
        };

        var web = new VetraWebView { DefaultBackgroundColor = ThemeBackground() };

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(header, 0);
        Grid.SetRow(web, 1);
        layout.Children.Add(header);
        layout.Children.Add(web);

        // WebView2 saydam katmanlı pencerelerde görünmez kalır; saydamlık olmadan tema penceresi kullanılır.
        var win = new Window
        {
            Title = Loc.T("Hızlı önizleme"),
            Content = layout,
            Width = 940,
            Height = 640,
            MinWidth = 520,
            MinHeight = 360,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Style = (Style)FindResource("AppWindow"),
        };

        openBtn.Click += async (_, _) =>
        {
            var target = currentUrl;
            win.Close();
            await AddTabAsync(target);
        };
        copyBtn.Click += (_, _) =>
        {
            try { Clipboard.SetText(currentUrl); } catch { }
            ShowToast(Loc.T("Bağlantı kopyalandı."));
        };
        closeBtn.Click += (_, _) => win.Close();
        win.PreviewKeyDown += (_, ke) =>
        {
            if (ke.Key == Key.Escape) { win.Close(); ke.Handled = true; }
        };
        win.Closed += (_, _) => { try { web.Dispose(); } catch { } };

        win.Show();

        var origin = Current;
        await web.EnsureCoreAsync(_env, ProfileOptions(origin));

        var core = web.Core;
        if (core is null) return;
        await GuardViewAsync(web, core, origin);
        core.Settings.AreDevToolsEnabled = false;
        core.DownloadStarting += (_, ev) => OnDownloadStarting(core, ev);
        core.DocumentTitleChanged += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(core.DocumentTitle))
                titleBlock.Text = core.DocumentTitle;
        };
        core.SourceChanged += (_, _) =>
        {
            if (IsWebAddress(core.Source))
                currentUrl = core.Source;
        };
        core.NewWindowRequested += async (_, ev) =>
        {
            if (IsWebAddress(ev.Uri))
            {
                ev.Handled = true;
                win.Close();
                await AddTabAsync(ev.Uri);
            }
        };
        core.Navigate(rawUrl);
    }
}
