using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Path = System.Windows.Shapes.Path;

namespace Vetra;

/// <summary>
/// Ayarlar > Ana sayfa. Sayfadaki "Özelleştir" paneliyle aynı listelerden (<see cref="StartCustomize"/>) kurulur ve seçimler aynı yerden
/// geçer: oraya eklenen düzen, kutu ya da biçim burada da kendiliğinden görünür.
/// </summary>
public partial class SettingsPage
{
    private const int HomePageIndex = 14;
    private readonly HomePreview _homePreview = new();
    private readonly StackPanel _homeAuto = new();
    private TextBox _homeName = null!;
    private StartLayout? _homeBefore; // düzen seçilmeden önceki hâl; bir sonraki seçimde unutulur

    /// <summary>Yeni bir sekmede ana sayfayı açar.</summary>
    public Action? OpenHome { get; set; }

    private void BuildHomePage()
    {
        // ---- Önizleme
        var open = new Button { Content = Loc.T("Ana sayfayı aç"), Padding = new Thickness(16, 8, 16, 8), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, 14) };
        open.Click += (_, _) => OpenHome?.Invoke();
        var preview = new Grid();
        preview.Children.Add(_homePreview);
        preview.Children.Add(open);
        HomePreviewHost.Child = preview;
        _refreshers.Add(() => _homePreview.Draw(_prefs));

        // ---- Hazır düzenler
        foreach (var preset in StartCustomize.Presets)
            Pick(HomePresets, preset.Label, preset.Text, () => StartCustomize.Snapshot(_prefs).ToHashSet().SetEquals(preset.On), () => HomeChoice("preset", preset.Id));
        var mine = Pick(HomePresets, "Benim düzenim", "Sakladığınız hâl", () => _prefs.StartMine is not null && StartCustomize.IsMine(_prefs), () => HomeChoice("mine", ""), "mine");
        _refreshers.Add(() =>
        {
            mine.IsEnabled = _prefs.StartMine is not null;
            mine.Opacity = mine.IsEnabled ? 1 : .5;
            HomeMineBtn.Content = Loc.T(_prefs.StartMine is null ? "Şimdiki hâli “Benim düzenim” olarak sakla" : "Şimdiki hâli onun yerine sakla");
            HomeUndoBtn.Visibility = _homeBefore is null ? Visibility.Collapsed : Visibility.Visible;
            HomeMineBtn.Visibility = StartCustomize.IsMine(_prefs) ? Visibility.Collapsed : Visibility.Visible;
        });

        // ---- Arka plan
        Scene("Temanın rengi", () => ThemeBrush(), () => _prefs.StartBackground == "gradient", () => HomeChoice("bg", "gradient"));
        Scene("Düz renk", () => new SolidColorBrush(ThemeManager.Parse(_prefs.StartBackgroundColor, "#17181C")), () => _prefs.StartBackground == "solid", () => { _prefs.StartBackground = "solid"; SaveAndNotify(); RefreshFromPrefs(); });
        foreach (var (id, label) in StartPage.BuiltinWallpapers)
            Scene(label, () => Picture(StartPage.BuiltinWallpaperBytes(id)), () => _prefs.StartBackground == "wallpaper" && !_prefs.StartWallpaperDaily && _prefs.StartWallpaper == id, () => HomeChoice("bg", id));
        Scene("Kendi fotoğrafım", () => File.Exists(StartPage.BackgroundImagePath) ? Picture(File.ReadAllBytes(StartPage.BackgroundImagePath)) : null, () => _prefs.StartBackground == "image",
            () => { if (File.Exists(StartPage.BackgroundImagePath)) HomeChoice("bg", "image"); else PickPhoto_Click(this, new RoutedEventArgs()); }, live: true);
        Scene("Her gün başka", Strips,
            () => _prefs.StartBackground == "wallpaper" && _prefs.StartWallpaperDaily, () => { if (!(_prefs.StartBackground == "wallpaper" && _prefs.StartWallpaperDaily)) HomeChoice("daily", ""); }, "IconRefresh");

        var accent = SwitchRow("Rengi fotoğraftan al", "Düğmeler ve takvimdeki gün, arka plandaki fotoğrafın rengine bürünür.", () => _prefs.StartAutoAccent, "autoaccent", "", "autoaccent");
        _homeAuto.Children.Add(Line());
        _homeAuto.Children.Add(accent);
        HomeAccentHost.Children.Add(_homeAuto);
        HomeAccentHost.Children.Add(Line());
        var colors = new WrapPanel { Width = 210 };
        AccentSwatches(colors);
        var color = new SettingRow { Title = Loc.T("Vetra'nın rengi"), Description = Loc.T("Bu renk Vetra'nın her yerinde kullanılır."), Content = colors };
        _refreshers.Add(() => color.Badge = NewText("accent"));
        HomeAccentHost.Children.Add(color);

        // ---- Karşılama
        HomeGreetingHost.Children.Add(SwitchRow(StartCustomize.Parts.First(p => p.Id == "greeting")));
        _homeName = new TextBox { Width = 210, MaxLength = 30 };
        System.Windows.Automation.AutomationProperties.SetName(_homeName, Loc.T("Adınız (isteğe bağlı)"));
        void SaveName() { if (!_refreshing && _homeName.Text.Trim() != _prefs.StartName) HomeChoice("name", _homeName.Text); }
        _homeName.LostFocus += (_, _) => SaveName();
        _homeName.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) SaveName(); };
        var name = new StackPanel();
        name.Children.Add(Line());
        name.Children.Add(new SettingRow { Title = Loc.T("Size nasıl seslenelim?"), Description = Loc.T("İsteğe bağlı. Adınız yalnızca bu bilgisayarda durur."), Content = _homeName });
        HomeGreetingHost.Children.Add(name);
        _refreshers.Add(() => { _homeName.Text = _prefs.StartName; name.Visibility = _prefs.StartShowGreeting ? Visibility.Visible : Visibility.Collapsed; });

        // ---- Kutular
        foreach (var box in StartCustomize.Boxes) HomeBoxes.Children.Add(BoxCard(box));
        HomeLookHost.Children.Add(ChoiceRow("Kutuların görünümü", "Fotoğraf üstünde en rahat okunan buzlu camdır.", StartCustomize.Looks, () => _prefs.StartBoxLook, "look", "look"));

        // ---- Kısayollar
        HomeShortcutHost.Children.Add(SwitchRow(StartCustomize.Parts.First(p => p.Id == "shortcuts")));
        HomeShortcutHost.Children.Add(Line());
        HomeShortcutHost.Children.Add(SwitchRow(StartCustomize.Parts.First(p => p.Id == "top")));
        HomeShortcutHost.Children.Add(Line());
        HomeShortcutHost.Children.Add(ChoiceRow("Simgelerin biçimi", "", StartCustomize.Shapes, () => _prefs.StartTileShape, "shape", "shape"));
        HomeShortcutHost.Children.Add(Line());
        HomeShortcutHost.Children.Add(SwitchRow("Adları görünsün", "Kapalıyken yalnızca simgeler görünür.", () => _prefs.StartTileLabels, "labels", "", "labels"));

        // ---- Sayfanın kalanı: yukarıda yeri olmayan her parça
        foreach (var part in StartCustomize.Parts.Where(p => p.Id is not ("greeting" or "clock" or "shortcuts" or "top")))
        {
            HomePartsHost.Children.Add(SwitchRow(part));
            HomePartsHost.Children.Add(Line());
        }
        HomePartsHost.Children.Add(ChoiceRow("Boyut", "Ana sayfadaki her şeyin büyüklüğü.", StartCustomize.Sizes, () => _prefs.StartSize, "size", null));

        _refreshers.Add(() => NavHomeNew.Visibility = StartCustomize.ButtonBadge(_prefs).Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        Changed += () => _homePreview.Draw(_prefs);
    }

    /// <summary>Ana sayfa ayarı: paneldekiyle aynı denetimden geçer, sonra kaydedilir.</summary>
    private void HomeChoice(string action, string value)
    {
        var before = action is "preset" or "mine" ? StartCustomize.Capture(_prefs) : null;
        if (!StartCustomize.Apply(_prefs, action, value)) return;
        _homeBefore = before;
        SaveAndNotify();
        RefreshFromPrefs();
    }

    private void HomeUndo_Click(object sender, RoutedEventArgs e)
    {
        if (_homeBefore is not { } before) return;
        StartCustomize.Use(_prefs, before);
        _homeBefore = null;
        SaveAndNotify();
        RefreshFromPrefs();
    }

    private void HomeMine_Click(object sender, RoutedEventArgs e) => HomeChoice("mine-save", "");

    // ------------------------------------------------------------------ Parçalar

    private static Border Line() => new() { Style = (Style)Application.Current.FindResource("CardSeparator") };

    private SettingRow SwitchRow(StartCustomize.Toggle toggle) => SwitchRow(toggle.Label, toggle.Text, () => toggle.Get(_prefs), "toggle", toggle.Id, null);

    private SettingRow SwitchRow(string title, string text, Func<bool> get, string action, string value, string? newId)
    {
        var row = new SettingRow { Title = Loc.T(title), Description = Loc.T(text), Content = Switch(title, get, action, value) };
        if (newId is not null) _refreshers.Add(() => row.Badge = NewText(newId));
        return row;
    }

    private CheckBox Switch(string title, Func<bool> get, string action, string value)
    {
        var box = new CheckBox { Style = (Style)Application.Current.FindResource("ToggleSwitch"), VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.T(title));
        _refreshers.Add(() => box.IsChecked = get());
        void Changed(object s, RoutedEventArgs e) { if (!_refreshing && box.IsChecked != get()) HomeChoice(action, value); }
        box.Checked += Changed;
        box.Unchecked += Changed;
        return box;
    }

    private string NewText(string id) => StartCustomize.IsNew(_prefs, id, DateTime.UtcNow) ? Loc.T("Yeni") : "";

    /// <summary>Yan yana, birbirinin yerine geçen seçenekler.</summary>
    private SettingRow ChoiceRow(string title, string text, (string Id, string Label)[] options, Func<string> get, string action, string? newId)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (id, label) in options)
        {
            var option = new RadioButton { Style = (Style)Application.Current.FindResource("Segment"), Content = Loc.T(label), GroupName = "ana-" + action, Margin = new Thickness(group.Children.Count == 0 ? 0 : 6, 0, 0, 0) };
            _refreshers.Add(() => option.IsChecked = get() == id);
            option.Checked += (_, _) => { if (!_refreshing) HomeChoice(action, id); };
            group.Children.Add(option);
        }
        var row = new SettingRow { Title = Loc.T(title), Description = Loc.T(text), Content = group };
        if (newId is not null) _refreshers.Add(() => row.Badge = NewText(newId));
        return row;
    }

    private Button Card(UIElement content, string name, Func<bool> on, Action click, Thickness padding)
    {
        var edge = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(2), Padding = padding, Child = content };
        var card = new Button { Style = (Style)Application.Current.FindResource("BareButton"), Content = edge, Margin = new Thickness(5) };
        System.Windows.Automation.AutomationProperties.SetName(card, name);
        card.Click += (_, _) => click();
        _refreshers.Add(() =>
        {
            var chosen = on();
            edge.SetResourceReference(Border.BorderBrushProperty, chosen ? "Accent" : "Border");
            System.Windows.Automation.AutomationProperties.SetItemStatus(card, chosen ? Loc.T("Seçili") : "");
        });
        return card;
    }

    private Button Pick(Panel host, string title, string text, Func<bool> on, Action click, string? newId = null)
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        head.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 14, FontWeight = FontWeights.SemiBold });
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(head);
        var hint = new TextBlock { Text = Loc.T(text), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        body.Children.Add(hint);
        if (newId is not null)
        {
            var badge = new Border { Style = (Style)Application.Current.FindResource("NewBadge"), Margin = new Thickness(8, 0, 0, 0), Child = new TextBlock { Text = Loc.T("Yeni") } };
            head.Children.Add(badge);
            _refreshers.Add(() => badge.Visibility = NewText(newId).Length > 0 ? Visibility.Visible : Visibility.Collapsed);
        }
        var card = Card(body, Loc.T(title), on, click, new Thickness(10, 14, 10, 14));
        ((Border)card.Content).SetResourceReference(Border.BackgroundProperty, "BgToolbar");
        host.Children.Add(card);
        return card;
    }

    private static Brush ThemeBrush()
    {
        var palette = ThemeManager.PaletteFor(AppState.Settings.ThemeName);
        return new LinearGradientBrush(ThemeManager.Parse(palette.Raised, palette.Raised), ThemeManager.Parse(palette.Frame, palette.Frame), 90);
    }

    /// <summary>"Her gün başka": dört manzaradan birer dilim.</summary>
    private static Brush? Strips()
    {
        try
        {
            var all = new DrawingGroup();
            for (var i = 0; i < 4; i++)
            {
                var strip = new DrawingGroup { ClipGeometry = new RectangleGeometry(new Rect(i * 45, 0, 45, 82)) };
                strip.Children.Add(new ImageDrawing(HomePreview.Load(StartPage.BuiltinWallpaperBytes(StartPage.BuiltinWallpapers[i * 2 + 1].Id)!, 180), new Rect(i * 45 - 50, -10, 180, 101)));
                all.Children.Add(strip);
            }
            return new DrawingBrush(all) { Viewbox = new Rect(0, 0, 180, 82), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.UniformToFill };
        }
        catch { return null; }
    }

    private static Brush? Picture(byte[]? bytes)
    {
        try { return bytes is null ? null : new ImageBrush(HomePreview.Load(bytes, 280)) { Stretch = Stretch.UniformToFill }; }
        catch { return null; }
    }

    /// <summary>Arka plan kartı: resmin altında adı yazar.</summary>
    /// <param name="live">Resmi her yenilemede yeniden okunur (kişinin fotoğrafı değişebilir).</param>
    private void Scene(string label, Func<Brush?> paint, Func<bool> on, Action click, string? icon = null, bool live = false)
    {
        var picture = new Border { Height = 82, CornerRadius = new CornerRadius(8) };
        picture.SetResourceReference(Border.BackgroundProperty, "BgField");
        if (icon is not null || live)
            picture.Child = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Background = new SolidColorBrush(Color.FromArgb(0xB0, 20, 22, 27)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Child = new Path { Data = (Geometry)FindResource(icon ?? "IconCamera"), Fill = Brushes.White, Width = 15, Height = 15, Stretch = Stretch.Uniform },
            };
        long stamp = -1;
        _refreshers.Add(() =>
        {
            var now = live && File.Exists(StartPage.BackgroundImagePath) ? File.GetLastWriteTimeUtc(StartPage.BackgroundImagePath).Ticks : 0;
            var changes = label is "Temanın rengi" or "Düz renk";
            if (stamp == now && !changes) return;
            stamp = now;
            if (paint() is { } brush) picture.Background = brush; else picture.SetResourceReference(Border.BackgroundProperty, "BgField");
            if (live && picture.Child is { } mark) mark.Visibility = now == 0 ? Visibility.Visible : Visibility.Collapsed;
        });
        var body = new StackPanel();
        body.Children.Add(picture);
        body.Children.Add(new TextBlock { Text = Loc.T(label), FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis });
        var card = Card(body, Loc.T(label), on, click, new Thickness(4));
        // Seçili olmayan kartın çizgisi görünmez: resimler çerçevesiz, sade durur.
        var edge = (Border)card.Content;
        _refreshers.Add(() => { if (!on()) edge.BorderBrush = Brushes.Transparent; });
        HomeBackgrounds.Children.Add(card);
    }

    private static readonly Dictionary<string, (string Icon, string Tint)> BoxLooks = new()
    {
        [StartWidgets.Todo] = ("IconCheck", "TintGreen"), [StartWidgets.Notes] = ("IconEdit", "TintOrange"), [StartWidgets.Calendar] = ("IconCalendar", "TintRed"), [StartWidgets.WeatherBox] = ("IconCloud", "TintBlue"),
        [StartWidgets.Countdown] = ("IconFlag", "TintPink"), [StartWidgets.Focus] = ("IconTimer", "TintPurple"), [StartWidgets.Closed] = ("IconHistory", "TintSlate"), [StartWidgets.Reading] = ("IconBookmarks", "TintTeal"),
    };

    private Border BoxCard(StartCustomize.Toggle box)
    {
        var (icon, tint) = BoxLooks.GetValueOrDefault(box.Id, ("IconWindow", "TintSlate"));
        var row = new DockPanel { Margin = new Thickness(14, 12, 14, 12) };
        var tile = new Border { Style = (Style)FindResource("IconTile"), Background = (Brush)FindResource(tint), Width = 34, Height = 34, CornerRadius = new CornerRadius(10), Child = new Path { Data = (Geometry)FindResource(icon), Fill = Brushes.White, Width = 18, Height = 18, Stretch = Stretch.Uniform } };
        row.Children.Add(tile);
        var toggle = Switch(box.Label, () => box.Get(_prefs), "toggle", box.Id);
        DockPanel.SetDock(toggle, Dock.Right);
        row.Children.Add(toggle);
        var texts = new StackPanel { Margin = new Thickness(13, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = Loc.T(box.Label), FontSize = 14 });
        var hint = new TextBlock { Text = Loc.T(box.Text), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
        texts.Children.Add(hint);
        row.Children.Add(texts);
        return new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(5), Child = row };
    }
}
