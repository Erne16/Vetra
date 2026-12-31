using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Vetra;

/// <summary>
/// Ayarlar'daki ana sayfa önizlemesi: gerçek sayfanın küçük bir resmi. Seçimler değiştikçe yeniden çizilir; kişinin notları, işleri
/// ve kısayollarının adları gösterilmez, yerlerine çizgiler konur.
/// </summary>
public sealed class HomePreview : Border
{
    private const double W = 1180, H = 470;
    private readonly Grid _stage = new() { Width = W, Height = H };
    private (string Key, ImageSource? Image) _photo;

    public HomePreview()
    {
        CornerRadius = new CornerRadius(14);
        Child = new Viewbox { Child = _stage, Stretch = Stretch.Uniform };
        SizeChanged += (_, _) => Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), 14, 14);
        System.Windows.Automation.AutomationProperties.SetName(this, Loc.T("Ana sayfanın önizlemesi"));
    }

    public void Draw(Prefs p)
    {
        _stage.Children.Clear();
        var palette = ThemeManager.PaletteFor(p.ThemeName);
        var photo = Photo(p);
        var over = photo is not null;
        var solid = ThemeManager.SolidStartBackground(p);
        var ground = solid ?? ThemeManager.Parse(palette.Frame, palette.Frame);
        var light = !over && (solid is { } s ? ThemeManager.Contrast(s, Colors.Black) > ThemeManager.Contrast(s, Colors.White) : palette.Light);
        Brush fg = Solid(over ? Colors.White : solid is null ? ThemeManager.Parse(palette.Fg, palette.Fg) : light ? Color.FromRgb(20, 20, 20) : Colors.White);
        var accent = ThemeManager.StartAccent(p);
        Brush accentBrush = Solid(accent);
        Brush field = Solid(over ? Color.FromArgb(0xB3, 20, 22, 27) : solid is null ? ThemeManager.Parse(palette.Field, palette.Field) : light ? Color.FromArgb(20, 0, 0, 0) : Color.FromArgb(26, 255, 255, 255));

        // Zemin
        if (photo is not null)
        {
            var image = new Image { Source = photo, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            if (p.StartBgBlur > 0) image.Effect = new System.Windows.Media.Effects.BlurEffect { Radius = p.StartBgBlur * 1.2 };
            _stage.Children.Add(new Border { ClipToBounds = true, Child = image });
            _stage.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb((byte)(Math.Clamp(p.StartBgDim, 0, 70) * 2.55), 0, 0, 0)) });
        }
        else if (solid is not null) _stage.Children.Add(new Border { Background = Solid(ground) });
        else
        {
            var glow = Color.FromRgb((byte)((ground.R * 4 + accent.R) / 5), (byte)((ground.G * 4 + accent.G) / 5), (byte)((ground.B * 4 + accent.B) / 5));
            _stage.Children.Add(new Border { Background = new RadialGradientBrush(glow, ground) { Center = new Point(.5, 0), GradientOrigin = new Point(.5, 0), RadiusX = .7, RadiusY = 1 } });
        }

        // Ortadaki sütun, sayfadakiyle aynı sırada
        var column = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        void Add(FrameworkElement e, double gap = 14) { e.HorizontalAlignment = HorizontalAlignment.Center; e.Margin = new Thickness(0, column.Children.Count == 0 ? 0 : gap, 0, 0); column.Children.Add(e); }
        if (p.StartShowClock) Add(Clock(p, fg, accentBrush));
        if (p.StartShowGreeting) Add(new TextBlock { Text = Greeting(p), Foreground = fg, FontSize = 21, FontWeight = FontWeights.Light }, 6);
        if (p.StartShowLogo)
        {
            var brand = new StackPanel { Orientation = Orientation.Horizontal };
            var (main, wing) = ThemeManager.StartLogo(p, over); // sayfadakiyle aynı renkler
            var logo = new Canvas { Width = 350, Height = 320 };
            Polygon Half(string color, params double[] xy) => new() { Fill = Solid(ThemeManager.Parse(color, "#FFFFFF")), Points = new PointCollection(xy.Chunk(2).Select(c => new Point(c[0] - 80, c[1] - 96))) };
            logo.Children.Add(Half(main, 92, 104, 180, 104, 256, 296.5, 212, 408));
            logo.Children.Add(Half(wing, 332, 104, 420, 104, 300, 408, 212, 408));
            brand.Children.Add(new Viewbox { Child = logo, Height = 34 });
            brand.Children.Add(new TextBlock { Text = "Vetra", Foreground = fg, FontSize = 29, FontWeight = FontWeights.Light, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            Add(brand);
        }
        if (p.StartShowSearch)
            Add(new Border
            {
                Width = 470, Height = 42, CornerRadius = new CornerRadius(21), Background = field,
                Child = new TextBlock { Text = Loc.Fmt("{0} ile ara ya da adres yaz", SearchEngines.NameFor(p)), Foreground = fg, Opacity = .7, FontSize = 14, Margin = new Thickness(24, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center },
            });
        if (p.StartShowShortcuts || p.StartShowTopSites) Add(Tiles(p, fg));
        var boxes = StartCustomize.BoxOrder(p).Select(id => StartCustomize.Boxes.First(b => b.Id == id)).Where(b => b.Get(p)).ToList();
        if (boxes.Count > 0) Add(Boxes(p, boxes, fg, field, accentBrush, over), 16);
        if (column.Children.Count == 0) Add(new TextBlock { Text = Loc.T("Sayfa boş. Aşağıdan bir şeyler açın."), Foreground = fg, Opacity = .7, FontSize = 17 });

        var scale = p.StartSize switch { "s" => .88, "l" => 1.12, _ => 1.0 };
        column.LayoutTransform = new ScaleTransform(scale, scale);
        // Sığmayan içerik kesilmesin, küçülsün.
        _stage.Children.Add(new Viewbox { Child = column, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(24, 20, 24, 20) });
    }

    private static SolidColorBrush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private ImageSource? Photo(Prefs p)
    {
        if (p.StartBackground is not ("wallpaper" or "image")) return null;
        var key = p.StartBackground + "|" + (p.StartBackground == "image" ? (File.Exists(StartPage.BackgroundImagePath) ? File.GetLastWriteTimeUtc(StartPage.BackgroundImagePath).Ticks : 0) : StartPage.WallpaperFor(p, DateTime.Now));
        if (_photo.Key == key) return _photo.Image;
        ImageSource? image = null;
        try
        {
            var bytes = p.StartBackground == "image" ? File.ReadAllBytes(StartPage.BackgroundImagePath) : StartPage.BuiltinWallpaperBytes(StartPage.WallpaperFor(p, DateTime.Now));
            if (bytes is not null) image = Load(bytes, 1000);
        }
        catch { /* fotoğraf yok ya da okunamadı: temanın rengi çizilir */ }
        _photo = (key, image);
        return image;
    }

    public static ImageSource Load(byte[] bytes, int width)
    {
        using var input = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = width;
        image.StreamSource = input;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static string Greeting(Prefs p)
    {
        var hour = DateTime.Now.Hour;
        var hello = Loc.T(hour < 5 ? "İyi geceler" : hour < 12 ? "Günaydın" : hour < 18 ? "İyi günler" : "İyi akşamlar");
        return p.StartName.Length > 0 ? hello + ", " + p.StartName : hello;
    }

    private static FrameworkElement Clock(Prefs p, Brush fg, Brush accent)
    {
        var now = DateTime.Now;
        if (p.StartClockStyle == "analog")
        {
            var face = new Canvas { Width = 66, Height = 66 };
            face.Children.Add(new Ellipse { Width = 66, Height = 66, Stroke = fg, StrokeThickness = 2, Opacity = .5 });
            Line Hand(double angle, double length, Brush brush, double thick)
            {
                var a = (angle - 90) * Math.PI / 180;
                return new Line { X1 = 33, Y1 = 33, X2 = 33 + Math.Cos(a) * length, Y2 = 33 + Math.Sin(a) * length, Stroke = brush, StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            }
            face.Children.Add(Hand((now.Hour % 12 + now.Minute / 60.0) * 30, 16, fg, 4));
            face.Children.Add(Hand(now.Minute * 6, 24, accent, 3));
            return face;
        }
        var text = now.ToString(p.StartClock24h ? "HH:mm" : "h:mm", System.Globalization.CultureInfo.InvariantCulture) + (p.StartClockSeconds ? now.ToString(":ss") : "") + (p.StartClock24h ? "" : now.Hour >= 12 ? " PM" : " AM");
        var clock = new TextBlock
        {
            Text = text, FontSize = 46, Foreground = p.StartClockStyle == "neon" ? accent : fg, HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = p.StartClockStyle switch { "bold" => FontWeights.Bold, "mono" or "neon" => FontWeights.Light, _ => FontWeights.ExtraLight },
        };
        if (p.StartClockStyle == "mono") clock.FontFamily = new FontFamily("Consolas");
        if (p.StartClockStyle == "neon") clock.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 0, Color = ((SolidColorBrush)accent).Color };
        if (!p.StartClockDate && p.StartClockStyle != "date") return clock;
        var stack = new StackPanel();
        stack.Children.Add(clock);
        stack.Children.Add(new TextBlock { Text = now.ToString("d MMMM dddd", System.Globalization.CultureInfo.GetCultureInfo(Loc.IsEnglish ? "en-GB" : "tr-TR")), Foreground = fg, Opacity = .8, FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center });
        return stack;
    }

    private static FrameworkElement Tiles(Prefs p, Brush fg)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var radius = p.StartTileShape switch { "round" => 19.0, "square" => 3.0, _ => 11.0 };
        foreach (var color in new[] { "#4C8BF5", "#7C6BFF", "#3FB97C", "#E08B3C", "#E05A6D" })
        {
            var tile = new StackPanel { Width = 66 };
            tile.Children.Add(new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(radius), Background = Solid((Color)ColorConverter.ConvertFromString(color)) });
            if (p.StartTileLabels) tile.Children.Add(Bar(fg, 34, .55, new Thickness(0, 8, 0, 0), HorizontalAlignment.Center));
            row.Children.Add(tile);
        }
        return row;
    }

    private static Border Bar(Brush fg, double width, double opacity, Thickness margin, HorizontalAlignment align = HorizontalAlignment.Left)
        => new() { Width = width, Height = 5, CornerRadius = new CornerRadius(2.5), Background = fg, Opacity = opacity, Margin = margin, HorizontalAlignment = align };

    private static FrameworkElement Boxes(Prefs p, IReadOnlyList<StartCustomize.Toggle> boxes, Brush fg, Brush field, Brush accent, bool over)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var box in boxes.Take(5))
        {
            var small = box.Id is StartWidgets.Countdown or StartWidgets.Focus;
            var body = new StackPanel { Margin = new Thickness(14, 11, 14, 10) };
            body.Children.Add(new TextBlock { Text = Loc.T(box.Label), Foreground = fg, Opacity = .85, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 9), TextTrimming = TextTrimming.CharacterEllipsis });
            if (small) body.Children.Add(box.Id == StartWidgets.Focus
                ? new Ellipse { Width = 44, Height = 44, Stroke = accent, StrokeThickness = 5 }
                : new TextBlock { Text = "12", Foreground = fg, FontSize = 32, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center });
            else foreach (var width in new[] { 120.0, 150, 90 })
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 9) };
                line.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = accent, Opacity = width == 120 ? 1 : .45 });
                line.Children.Add(Bar(fg, width, .5, new Thickness(9, 2, 0, 0)));
                body.Children.Add(line);
            }
            row.Children.Add(new Border
            {
                Width = small ? 104 : 212, Height = 104, CornerRadius = new CornerRadius(13), Margin = new Thickness(5, 0, 5, 0), Child = body,
                Background = p.StartBoxLook switch { "clear" => Brushes.Transparent, "outline" => over ? Solid(Color.FromArgb(0x50, 20, 22, 27)) : Brushes.Transparent, "solid" => over ? Solid(Color.FromRgb(0x1C, 0x1E, 0x24)) : field, _ => field },
                BorderBrush = p.StartBoxLook == "outline" ? fg : null, BorderThickness = new Thickness(p.StartBoxLook == "outline" ? 1.5 : 0),
            });
        }
        return row;
    }
}
