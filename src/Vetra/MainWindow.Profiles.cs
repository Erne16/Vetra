using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Vetra;

public partial class MainWindow
{
    private static string ProfileDisplayName(UserProfile profile)
        => profile.Id == ProfileStore.DefaultId && profile.Name == "Varsayılan"
            ? Loc.T("Varsayılan")
            : profile.Name;

    private static Brush ParseProfileBrush(string? hex, Brush fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }
        catch { return fallback; }
    }

    private void RefreshProfileBadge()
    {
        ProfileBtn.Visibility = Visibility.Collapsed; // profil düğmesi kaldırıldı (kullanıcı isteği); yalnızca başlık güncellenir
        if (_isPrivate || _appMode) return;

        var active = ProfileStore.GetActive();
        var displayName = ProfileDisplayName(active);
        var fallback = (Brush)FindResource("Accent");
        ProfileBadge.Background = ParseProfileBrush(active.Color, fallback);
        ProfileInitial.Text = displayName.Length > 0
            ? char.ToUpper(displayName[0], CultureInfo.CurrentCulture).ToString()
            : "V";
        ProfileBtn.ToolTip = Loc.Fmt("Profil: {0}", displayName);
        VTabTopTitle.Text = active.Id == ProfileStore.DefaultId ? "Vetra" : $"Vetra · {displayName}";
        UpdateWindowTitle();
    }

    private void Profile_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = ProfileBtn,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Custom,
        };
        menu.CustomPopupPlacementCallback = (popup, target, _) => new[]
        {
            new System.Windows.Controls.Primitives.CustomPopupPlacement(
                new Point(target.Width - popup.Width + 10, target.Height + 2),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Vertical),
        };
        menu.SetValue(Grid.IsSharedSizeScopeProperty, true);

        System.Windows.Shapes.Path Glyph(string icon) => new()
        {
            Data = (Geometry)FindResource(icon),
            Width = 15, Height = 15, Stretch = Stretch.Uniform,
            Fill = (Brush)FindResource("FgMuted"),
        };

        Border Dot(string hex) => new()
        {
            Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
            Background = ParseProfileBrush(hex, (Brush)FindResource("Accent")),
        };

        var profiles = ProfileStore.Load();
        var active = ProfileStore.GetActive();
        var activeName = ProfileDisplayName(active);

        menu.Items.Add(new MenuItem
        {
            Header = $"{activeName} ({Loc.T("etkin")})",
            Icon = Dot(active.Color),
            IsEnabled = false,
            MinWidth = 240,
        });
        menu.Items.Add(new Separator { Margin = new Thickness(10, 4, 10, 4) });

        var others = profiles.Where(p => p.Id != active.Id).ToList();
        foreach (var p in others)
        {
            var id = p.Id;
            var item = new MenuItem
            {
                Header = ProfileDisplayName(p),
                Icon = Dot(p.Color),
                MinWidth = 240,
            };
            item.Click += (_, _) => ProfileStore.Launch(id);
            menu.Items.Add(item);
        }
        if (others.Count > 0) menu.Items.Add(new Separator { Margin = new Thickness(10, 4, 10, 4) });

        MenuItem ActionItem(string icon, string header, Action action)
        {
            var item = new MenuItem
            {
                Header = Loc.T(header),
                Icon = Glyph(icon),
                MinWidth = 240,
            };
            item.Click += (_, _) => action();
            return item;
        }

        menu.Items.Add(ActionItem("IconPlus", "Yeni profil…", CreateProfileAndLaunch));
        menu.Items.Add(ActionItem("IconSettings", "Profili düzenle…", EditActiveProfile));
        if (AppData.CurrentProfileId != ProfileStore.DefaultId)
            menu.Items.Add(ActionItem("IconClose", "Bu profili sil…", DeleteActiveProfile));

        menu.Opened += (_, _) => Anim.FadeIn(menu, -6, 150);
        menu.IsOpen = true;
    }

    private void CreateProfileAndLaunch()
    {
        if (ShowProfileDialog("Yeni profil", "", ProfileStore.Colors[0].Hex) is not { } res) return;
        var profile = ProfileStore.Create(res.Name, res.Hex);
        ProfileStore.Launch(profile.Id);
    }

    private void EditActiveProfile()
    {
        var active = ProfileStore.GetActive();
        if (ShowProfileDialog("Profili düzenle", ProfileDisplayName(active), active.Color) is not { } res) return;
        ProfileStore.Update(active.Id, res.Name, res.Hex);
        RefreshProfileBadge();
    }

    private void DeleteActiveProfile()
    {
        if (AppData.CurrentProfileId == ProfileStore.DefaultId) return;
        var active = ProfileStore.GetActive();
        var answer = Msg.Show(this,
            Loc.Fmt("\"{0}\" profili ve tüm yer imleri, geçmişi, ayarları ve oturumları silinsin mi? Bu işlem geri alınamaz.", active.Name),
            Loc.T("Profili sil"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        ProfileStore.Delete(active.Id);
        Close();
    }

    private (string Name, string Hex)? ShowProfileDialog(string title, string initialName, string initialColor)
    {
        Brush Res(string k) => (Brush)FindResource(k);
        var box = new TextBox { Text = initialName, Margin = new Thickness(0, 6, 0, 14), MaxLength = 40 };
        var selectedHex = string.IsNullOrWhiteSpace(initialColor) ? ProfileStore.Colors[0].Hex : initialColor;
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 16) };
        var borders = new List<(Border B, string Hex)>();
        void SelectColor(string hex)
        {
            selectedHex = hex;
            foreach (var (b, h) in borders)
                b.BorderBrush = h.Equals(hex, StringComparison.OrdinalIgnoreCase) ? Res("Fg") : Brushes.Transparent;
        }
        foreach (var (cname, hex) in ProfileStore.Colors)
        {
            var h = hex;
            var sw = new Border
            {
                Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
                Margin = new Thickness(0, 0, 8, 0),
                BorderThickness = new Thickness(2),
                Background = ParseProfileBrush(h, Res("Accent")),
                Cursor = Cursors.Hand,
                ToolTip = Loc.T(cname),
            };
            sw.MouseLeftButtonUp += (_, _) => SelectColor(h);
            borders.Add((sw, h));
            swatches.Children.Add(sw);
        }
        SelectColor(selectedHex);

        var ok = new Button { Content = Loc.T("Tamam"), IsDefault = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 4, 8, 0) };
        var cancel = new Button { Content = Loc.T("Vazgeç"), IsCancel = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 4, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = Loc.T("Profil adı"), Foreground = Res("FgMuted") });
        panel.Children.Add(box);
        panel.Children.Add(new TextBlock { Text = Loc.T("Profil rengi"), Foreground = Res("FgMuted") });
        panel.Children.Add(swatches);
        panel.Children.Add(buttons);

        (string Name, string Hex)? output = null;
        var w = new Window
        {
            Title = Loc.T(title),
            Content = panel,
            Width = 360,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Style = (Style)FindResource("AppWindow"),
        };
        ok.Click += (_, _) =>
        {
            var name = box.Text.Trim();
            if (name.Length == 0) return;
            output = (name, selectedHex);
            w.DialogResult = true;
        };
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return w.ShowDialog() == true ? output : null;
    }
}
