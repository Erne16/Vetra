using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Vetra;

/// <summary>Görsel renk seçici: renk tonu şeridi + doygunluk/parlaklık alanı. Kod yazmadan renk seçilir.</summary>
public static class ColorPicker
{
    public static Task ShowAsync(Window owner, FrameworkElement anchor, string initialHex, Action<string> picked)
    {
        var start = ThemeManager.Parse(initialHex, "#7C9CFF");
        RgbToHsv(start, out var hue, out var sat, out var val);

        const double W = 240, H = 150;
        var root = new StackPanel { Margin = new Thickness(16) };

        // Doygunluk / parlaklık alanı
        var hueFill = new SolidColorBrush(HsvToRgb(hue, 1, 1));
        var area = new Grid { Width = W, Height = H, Cursor = Cursors.Cross, ClipToBounds = true };
        area.Children.Add(new Rectangle { Fill = hueFill, RadiusX = 8, RadiusY = 8 });
        area.Children.Add(new Rectangle { RadiusX = 8, RadiusY = 8, Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
        area.Children.Add(new Rectangle { RadiusX = 8, RadiusY = 8, Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        var areaThumb = new Ellipse { Width = 16, Height = 16, Stroke = Brushes.White, StrokeThickness = 2.5, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
        area.Children.Add(areaThumb);
        root.Children.Add(area);

        // Renk tonu şeridi
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (var i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(HsvToRgb(i * 60 % 360, 1, 1), i / 6.0));
        var hueBar = new Grid { Width = W, Height = 16, Margin = new Thickness(0, 12, 0, 0), Cursor = Cursors.Hand };
        hueBar.Children.Add(new Rectangle { Fill = rainbow, RadiusX = 8, RadiusY = 8 });
        var hueThumb = new Ellipse { Width = 18, Height = 18, Margin = new Thickness(0, -1, 0, -1), Stroke = Brushes.White, StrokeThickness = 2.5, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
        hueBar.Children.Add(hueThumb);
        root.Children.Add(hueBar);

        // Önizleme ve uygula
        var row = new DockPanel { Margin = new Thickness(0, 14, 0, 0), LastChildFill = false };
        var preview = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(17), BorderThickness = new Thickness(1), BorderBrush = (Brush)Application.Current.FindResource("Border") };
        var hexText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Foreground = (Brush)Application.Current.FindResource("FgMuted") };
        var apply = new Button { Content = "Uygula", Padding = new Thickness(18, 7, 18, 7), IsDefault = true };
        System.Windows.Automation.AutomationProperties.SetName(apply, "Rengi uygula");
        DockPanel.SetDock(preview, Dock.Left); DockPanel.SetDock(hexText, Dock.Left); DockPanel.SetDock(apply, Dock.Right);
        row.Children.Add(preview); row.Children.Add(hexText); row.Children.Add(apply);
        root.Children.Add(row);

        string Current() => Hex(HsvToRgb(hue, sat, val));
        void Refresh()
        {
            hueFill.Color = HsvToRgb(hue, 1, 1);
            areaThumb.Margin = new Thickness(sat * W - 8, (1 - val) * H - 8, 0, 0);
            hueThumb.Margin = new Thickness(hue / 360 * W - 9, -1, 0, -1);
            var c = HsvToRgb(hue, sat, val);
            preview.Background = new SolidColorBrush(c);
            hexText.Text = Hex(c);
        }

        void PickArea(Point p) { sat = Math.Clamp(p.X / W, 0, 1); val = Math.Clamp(1 - p.Y / H, 0, 1); Refresh(); }
        void PickHue(Point p) { hue = Math.Clamp(p.X / W, 0, 0.9999) * 360; Refresh(); }
        area.MouseLeftButtonDown += (_, e) => { area.CaptureMouse(); PickArea(e.GetPosition(area)); };
        area.MouseMove += (_, e) => { if (area.IsMouseCaptured) PickArea(e.GetPosition(area)); };
        area.MouseLeftButtonUp += (_, _) => area.ReleaseMouseCapture();
        hueBar.MouseLeftButtonDown += (_, e) => { hueBar.CaptureMouse(); PickHue(e.GetPosition(hueBar)); };
        hueBar.MouseMove += (_, e) => { if (hueBar.IsMouseCaptured) PickHue(e.GetPosition(hueBar)); };
        hueBar.MouseLeftButtonUp += (_, _) => hueBar.ReleaseMouseCapture();

        var popup = new PopupWindow(owner, anchor, root, W + 32 + 24);
        apply.Click += (_, _) => { picked(Current()); popup.CloseOnce(); };
        Refresh();
        return popup.ShowAsync();
    }

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color HsvToRgb(double h, double s, double v)
    {
        var c = v * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = v - c;
        var (r, g, b) = (h % 360) switch
        {
            < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x),
            < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    public static void RgbToHsv(Color color, out double h, out double s, out double v)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b)); var min = Math.Min(r, Math.Min(g, b)); var d = max - min;
        h = d == 0 ? 0 : max == r ? 60 * ((g - b) / d % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        s = max == 0 ? 0 : d / max;
        v = max;
    }
}
