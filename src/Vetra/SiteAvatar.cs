using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Vetra;

/// <summary>Sitenin simgesi (varsa) ya da sitenin adının baş harfiyle renkli bir kutu; geçmiş penceresinde ve listelerde kullanılır.</summary>
public static class SiteAvatar
{
    private static readonly Brush[] Palette = new[] { "#4C8BF5", "#7C6BFF", "#3FB97C", "#E08B3C", "#E05A6D", "#38A3C7" }
        .Select(hex => { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return (Brush)b; }).ToArray();

    public static FrameworkElement Create(string url, string? fallbackText, double size = 30, ImageSource? image = null)
    {
        var host = Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.Host : "";
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        var radius = Math.Round(size * 0.28);
        if ((image ?? SiteIcons.ImageFor(url)) is { } icon)
        {
            return new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(radius),
                Background = (Brush)Application.Current.FindResource("BgField"),
                Child = new Image { Source = icon, Width = size * 0.62, Height = size * 0.62, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        }
        var seed = host.Length > 0 ? host : fallbackText ?? "?";
        var h = 17;
        foreach (var ch in seed) h = unchecked(h * 31 + ch);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = Palette[(int)((uint)h % (uint)Palette.Length)],
            Child = new TextBlock
            {
                Text = seed.Length > 0 ? char.ToUpperInvariant(seed[0]).ToString() : "?", Foreground = Brushes.White, FontWeight = FontWeights.SemiBold,
                FontSize = size * 0.45, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }
}
