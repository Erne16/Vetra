using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Araç çubuğundaki uzantılar paneli

    private void RebuildExtensionsToolbar()
    {
        PinnedExtensionsBar.Children.Clear();
        if (_isPrivate || _appMode || !_prefs.ShowExtensionsButton) return;

        foreach (var ext in _prefs.Extensions.Where(e => e.Enabled && Directory.Exists(e.Folder)).Take(8))
        {
            var eCopy = ext;
            var name = ext.Name.Length > 0 ? ext.Name : Path.GetFileName(ext.Folder);
            FrameworkElement content;
            if (Extensions.IconPathOf(ext.Folder) is { } iconPath)
            {
                try
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(iconPath, UriKind.Absolute);
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    var img = new Image { Source = bmp, Width = 18, Height = 18 };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    content = img;
                }
                catch
                {
                    content = new TextBlock { Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?", FontSize = 11.5, FontWeight = FontWeights.SemiBold };
                }
            }
            else
            {
                content = new TextBlock { Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?", FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            }

            var btn = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 30, Height = 30, Padding = new Thickness(0), Margin = new Thickness(1, 0, 1, 0),
                ToolTip = name, Content = content,
            };
            System.Windows.Automation.AutomationProperties.SetName(btn, name);
            btn.Click += (_, _) => { if (!PopupWindow.JustClosed(btn)) _ = OpenExtensionPopupAsync(btn, eCopy); };
            PinnedExtensionsBar.Children.Add(btn);
        }
    }

    private async Task OpenExtensionPopupAsync(Button anchor, InstalledExtension ext)
    {
        var page = Extensions.PageOf(ext.Folder);
        if (page is null)
        {
            await ShowExtensionsPanelAsync();
            return;
        }
        var id = string.IsNullOrWhiteSpace(ext.WebViewId) || ext.WebViewId.Length != 32
            ? Extensions.ComputeExtensionId(ext.Folder)
            : ext.WebViewId;
        var url = $"chrome-extension://{id}/{page.TrimStart('/')}";
        var view = new VetraWebView { Width = 380, Height = 520 };
        var popup = new PopupWindow(this, anchor, view, 380);
        try
        {
            await view.EnsureCoreAsync(_env);
            view.CoreWebView2?.Navigate(url);
            await popup.ShowAsync();
        }
        finally
        {
            try { view.Dispose(); } catch { }
        }
    }

    private async void Extensions_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(ExtensionsBtn)) return;
        await ShowExtensionsPanelAsync();
    }

    private async Task ShowExtensionsPanelAsync()
    {
        Brush Res(string key) => (Brush)FindResource(key);
        var core = _tabs.Select(t => t.View.CoreWebView2).FirstOrDefault(c => c is not null);
        IReadOnlyList<VetraBrowserExtension> present = Array.Empty<VetraBrowserExtension>();
        try { if (core is not null) present = await core.Profile.GetBrowserExtensionsAsync(); } catch { }

        PopupWindow? popup = null;
        var root = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };

        var header = new DockPanel { LastChildFill = false, Margin = new Thickness(2, 0, 0, 10) };
        header.Children.Add(new TextBlock { Text = Loc.T("Uzantılar"), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), VerticalAlignment = VerticalAlignment.Center });
        var manage = new Button { Content = Loc.T("Yönet"), Padding = new Thickness(12, 5, 12, 5) };
        DockPanel.SetDock(manage, Dock.Right);
        manage.Click += (_, _) => { popup?.CloseOnce(); OpenExtensionsSettings(); };
        header.Children.Add(manage);
        root.Children.Add(header);

        // Mağaza sayfasındaysak: tek tıkla ekleme
        if (core is not null && Current?.View.CoreWebView2 is { } cur && Extensions.StorePageOf(cur.Source) is { } page &&
            !_prefs.Extensions.Any(x => x.Folder.EndsWith(page.Id, StringComparison.OrdinalIgnoreCase)))
        {
            var card = new Border { Background = Res("InfoBg"), BorderBrush = Res("InfoBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 10) };
            var inner = new StackPanel();
            inner.Children.Add(new TextBlock { Text = Loc.T("Bu mağaza sayfasındaki uzantıyı Vetra'ya ekleyebilirsiniz. (Mağazanın kendi “ekle” düğmesi Vetra'da çalışmaz.)"), TextWrapping = TextWrapping.Wrap, Foreground = Res("Fg"), FontSize = 12.5 });
            var add = new Button { Content = Loc.T("Vetra'ya ekle"), Style = (Style)FindResource("PrimaryButton"), Padding = new Thickness(16, 7, 16, 7), Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            add.Click += (_, _) => { popup?.CloseOnce(); _storeOffered = null; OfferStoreInstall(cur); };
            inner.Children.Add(add);
            card.Child = inner;
            root.Children.Add(card);
        }

        Border? restartBanner = null;
        if (_prefs.Extensions.Count > 0)
        {
            restartBanner = new Border
            {
                Visibility = Visibility.Collapsed,
                Background = Res("InfoBg"),
                BorderBrush = Res("InfoBorder"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 10),
            };
            var rb = new DockPanel { LastChildFill = true };
            var rbtn = new Button
            {
                Content = Loc.T("Şimdi yeniden başlat"),
                Style = (Style)FindResource("PrimaryButton"),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(rbtn, Dock.Right);
            rbtn.Click += (_, _) => { popup?.CloseOnce(); App.Restart(); };
            rb.Children.Add(rbtn);
            rb.Children.Add(new TextBlock
            {
                Text = Loc.T("Uzantı değişikliği yeniden başlatınca geçerli olur."),
                TextWrapping = TextWrapping.Wrap,
                Foreground = Res("Fg"),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            });
            restartBanner.Child = rb;
            root.Children.Add(restartBanner);
        }

        if (_prefs.Extensions.Count == 0)
        {
            var empty = new StackPanel { Margin = new Thickness(0, 14, 0, 10), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(new System.Windows.Shapes.Path { Data = (Geometry)FindResource("IconPuzzle"), Fill = Res("FgDim"), Width = 32, Height = 32, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });
            empty.Children.Add(new TextBlock { Text = Loc.T("Henüz uzantı yok."), Foreground = Res("FgMuted"), HorizontalAlignment = HorizontalAlignment.Center });
            root.Children.Add(empty);
        }
        else
        {
            var list = new StackPanel();
            foreach (var ext in _prefs.Extensions.ToList())
            {
                var live = present.FirstOrDefault(p => p.Id == ext.WebViewId);
                var row = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 0, 0, 6) };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var name = ext.Name.Length > 0 ? ext.Name : Path.GetFileName(ext.Folder);
                FrameworkElement tileChild = new TextBlock { Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?", Foreground = Res("Fg"), FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (Extensions.IconPathOf(ext.Folder) is { } rowIcon)
                {
                    try
                    {
                        var bmp = new System.Windows.Media.Imaging.BitmapImage();
                        bmp.BeginInit();
                        bmp.UriSource = new Uri(rowIcon, UriKind.Absolute);
                        bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                        bmp.EndInit();
                        bmp.Freeze();
                        var img = new Image { Source = bmp, Width = 22, Height = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                        tileChild = img;
                    }
                    catch { }
                }
                var tile = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), Background = Res("BgPressed"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, Child = tileChild };
                grid.Children.Add(tile);
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(info, 1);
                info.Children.Add(new TextBlock { Text = name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
                info.Children.Add(new TextBlock { Text = live is null ? Loc.T("Yüklenemedi ya da bu pencerede kullanılamıyor.") : (ext.Enabled ? Loc.T("Açık") : Loc.T("Kapalı")), FontSize = 12, Foreground = Res("FgMuted") });
                grid.Children.Add(info);
                var toggle = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = ext.Enabled, IsEnabled = live is not null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(toggle, name);
                Grid.SetColumn(toggle, 2);
                async void Set(bool on)
                {
                    ext.Enabled = on; _prefs.Save();
                    RebuildExtensionsToolbar();
                    var applied = false;
                    try { applied = live is not null && await live.EnableAsync(on); } catch { }
                    if (restartBanner is not null && !applied) restartBanner.Visibility = Visibility.Visible;
                }
                toggle.Checked += (_, _) => Set(true);
                toggle.Unchecked += (_, _) => Set(false);
                grid.Children.Add(toggle);
                row.Child = grid;
                list.Children.Add(row);
            }
            root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 320, Content = list });
        }

        // Mağazalar
        var stores = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        Button Store(string label, string url)
        {
            var b = new Button { Content = Loc.T(label), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0) };
            b.Click += (_, _) => { popup?.CloseOnce(); _ = AddTabAsync(url); };
            return b;
        }
        stores.Children.Add(Store("Chrome Web Mağazası", "https://chromewebstore.google.com/category/extensions"));
        stores.Children.Add(Store("Edge Eklentileri", "https://microsoftedge.microsoft.com/addons/Microsoft-Edge-Extensions-Home"));
        root.Children.Add(stores);

        popup = new PopupWindow(this, ExtensionsBtn, root, 400);
        await popup.ShowAsync();
    }
}
