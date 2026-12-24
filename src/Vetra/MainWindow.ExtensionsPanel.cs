using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Araç çubuğundaki uzantılar paneli

    /// <summary>Uzantının kendi penceresini (yoksa ayar sayfasını) uzantılar düğmesinin altında açar.</summary>
    private async Task OpenExtensionPopupAsync(InstalledExtension ext)
    {
        if (Extensions.PageOf(ext.Folder) is not { } page) return;
        var id = string.IsNullOrWhiteSpace(ext.WebViewId) || ext.WebViewId.Length != 32
            ? Extensions.ComputeExtensionId(ext.Folder)
            : ext.WebViewId;
        var view = new VetraWebView { Width = 380, Height = 480 };
        var popup = new PopupWindow(this, ExtensionsBtn, view, 382, hostsBrowser: true);
        var closed = popup.ShowAsync(); // önce pencere: motor ancak görünen bir pencerenin içinde başlar
        try
        {
            await Task.WhenAny(closed, view.EnsureCoreAsync(_env));
            if (closed.IsCompleted || view.CoreWebView2 is not { } core) return;
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (!IsWebAddress(e.Uri)) return;
                popup.CloseOnce();
                _ = AddTabAsync(e.Uri);
            };
            core.DownloadStarting += (_, e) =>
            {
                popup.KeepOpen = true; // uyarı ya da "nereye kaydedilsin" penceresi açılınca uzantı penceresi kapanmasın
                try { OnDownloadStarting(core, e, quiet: true); }
                finally { popup.KeepOpen = false; }
            };
            // Sayfa odaktayken Esc WPF'e ulaşmaz.
            core.PreviewShortcut = (key, _, _, _) =>
            {
                if (key != System.Windows.Input.Key.Escape) return false;
                Dispatcher.BeginInvoke(() => popup.CloseOnce());
                return true;
            };
            core.Navigate($"chrome-extension://{id}/{page.TrimStart('/')}");
            await Task.WhenAny(closed, FitToPageAsync(core, view, popup));
            await closed;
        }
        catch { popup.CloseOnce(); }
        finally { try { view.Dispose(); } catch { } }
    }

    /// <summary>Pencereyi uzantı sayfasının kendi boyutuna getirir (Chrome'daki sınırlarla); sayfa sonradan dolabildiği için birkaç kez bakılır.</summary>
    private static async Task FitToPageAsync(VetraWebCore core, VetraWebView view, PopupWindow popup)
    {
        foreach (var wait in new[] { 250, 350, 700, 1500 })
        {
            await Task.Delay(wait);
            var size = await core.ExecuteScriptAsync("""
                (function () {
                  var b = document.body; if (!b || !b.childElementCount) return '';
                  var r = b.getBoundingClientRect(), s = getComputedStyle(b);
                  return Math.ceil(Math.max(b.scrollWidth, r.width + parseFloat(s.marginLeft) + parseFloat(s.marginRight))) + 'x' + Math.ceil(r.bottom + scrollY + parseFloat(s.marginBottom));
                })()
                """);
            var parts = size.Trim('"').Split('x');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var h)) continue;
            view.Width = Math.Clamp(w, 200, 800);
            view.Height = Math.Clamp(h, 80, 600);
            popup.Width = view.Width + 2;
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
                var row = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(4, 4, 12, 4), Margin = new Thickness(0, 0, 0, 6) };
                var grid = new Grid();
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
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                info.Children.Add(new TextBlock { Text = name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextTrimming = TextTrimming.CharacterEllipsis });
                var state = new TextBlock { FontSize = 12, Foreground = Res("FgMuted") };
                info.Children.Add(state);

                // Simge ve ad: tıklayınca uzantının kendi penceresi açılır (varsa ve uzantı açıksa).
                var face = new DockPanel();
                DockPanel.SetDock(tile, Dock.Left);
                face.Children.Add(tile); face.Children.Add(info);
                var hasPage = live is not null && Extensions.PageOf(ext.Folder) is not null;
                var open = new Button { Style = (Style)FindResource("RowButton"), Content = face, Padding = new Thickness(8, 5, 8, 5) };
                System.Windows.Automation.AutomationProperties.SetName(open, Loc.Fmt("{0} uzantısını aç", name));
                open.Click += (_, _) => { popup?.CloseOnce(); _ = OpenExtensionPopupAsync(ext); };
                grid.Children.Add(open);
                void ShowState()
                {
                    state.Text = Loc.T(live is null ? "Yüklenemedi ya da bu pencerede kullanılamıyor." : ext.Enabled ? "Açık" : "Kapalı");
                    open.IsEnabled = hasPage && ext.Enabled;
                }
                ShowState();
                var toggle = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = ext.Enabled, IsEnabled = live is not null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(toggle, name);
                Grid.SetColumn(toggle, 1);
                async void Set(bool on)
                {
                    ext.Enabled = on; _prefs.Save();
                    ShowState();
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
