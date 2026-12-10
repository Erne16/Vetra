using System.Windows;
using System.Windows.Media;

namespace Vetra;

/// <summary>Tema (koyu / gece / açık) ve vurgu rengini uygulama kaynaklarına yazar; açık pencerelerde anında geçerli olur.</summary>
public static class ThemeManager
{
    public static readonly (string Id, string Label)[] Themes = { ("dark", "Koyu"), ("black", "Gece (siyah)"), ("light", "Açık") };

    public static readonly (string Name, string Hex)[] Accents =
    {
        ("Mavi", "#7C9CFF"), ("Mor", "#B392F0"), ("Pembe", "#F28BB8"), ("Kırmızı", "#F28B82"),
        ("Turuncu", "#F5A86B"), ("Sarı", "#F5C26B"), ("Yeşil", "#7DD9A0"), ("Turkuaz", "#6BD3D9"),
    };

    /// <summary>Başlangıç sayfası gibi web içeriğinin de kullandığı renkler.</summary>
    public sealed record Palette(string Frame, string Toolbar, string Field, string Raised, string Hover, string Pressed,
                                 string Border, string Fg, string FgMuted, string FgDim, bool Light);

    private static readonly Palette Dark = new("#17181C", "#202228", "#2A2C34", "#262830", "#2F323A", "#393D47", "#343741", "#E8EAED", "#A0A6B1", "#6B7280", false);
    private static readonly Palette Black = new("#0A0A0B", "#121214", "#1B1C20", "#17181B", "#212328", "#2B2E34", "#2A2C31", "#ECEEF1", "#A0A6B1", "#6B7280", false);
    private static readonly Palette LightP = new("#E6E9EE", "#FFFFFF", "#EEF0F4", "#FFFFFF", "#E3E6EB", "#D5D9E0", "#D3D7DE", "#1B1D21", "#555B66", "#8A909A", true);

    public static Palette PaletteFor(string? theme) => theme switch { "black" => Black, "light" => LightP, _ => Dark };

    public static Color Parse(string? hex, string fallback)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex ?? fallback); }
        catch { return (Color)ColorConverter.ConvertFromString(fallback); }
    }

    public static bool IsValidHex(string? hex)
        => hex is { Length: 7 } && hex[0] == '#' && hex.Skip(1).All(Uri.IsHexDigit);

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static void Set(string key, Color color)
        => Application.Current.Resources[key] = new SolidColorBrush(color);

    public static void Apply(Prefs prefs)
    {
        if (Application.Current is null) return;
        var p = PaletteFor(prefs.ThemeName);
        var accent = Parse(IsValidHex(prefs.AccentColor) ? prefs.AccentColor : "#7C9CFF", "#7C9CFF");
        var frame = Parse(p.Frame, p.Frame);
        var field = Parse(p.Field, p.Field);

        Set("BgFrame", frame); Set("BgToolbar", Parse(p.Toolbar, p.Toolbar)); Set("BgField", field);
        Set("BgRaised", Parse(p.Raised, p.Raised)); Set("BgHover", Parse(p.Hover, p.Hover)); Set("BgPressed", Parse(p.Pressed, p.Pressed));
        Set("Border", Parse(p.Border, p.Border));
        Set("Fg", Parse(p.Fg, p.Fg)); Set("FgMuted", Parse(p.FgMuted, p.FgMuted)); Set("FgDim", Parse(p.FgDim, p.FgDim));

        var accentColor = p.Light ? Mix(accent, Colors.Black, 0.12) : accent; // açık zeminde biraz koyulaştır
        Set("Accent", accentColor);
        Set("AccentHover", p.Light ? Mix(accent, Colors.Black, 0.25) : Mix(accent, Colors.White, 0.2));
        Set("AccentFg", Luma(accentColor) > 0.6 ? Color.FromRgb(0x0B, 0x10, 0x20) : Colors.White);
        Set("BgSelected", Mix(field, accentColor, p.Light ? 0.22 : 0.28));
        Set("InfoBg", Mix(frame, accentColor, p.Light ? 0.14 : 0.16));
        Set("InfoBorder", Mix(frame, accentColor, p.Light ? 0.35 : 0.30));
        Set("Warn", p.Light ? Color.FromRgb(0xB7, 0x79, 0x1F) : Color.FromRgb(0xF5, 0xC2, 0x6B));
        Set("Danger", p.Light ? Color.FromRgb(0xC5, 0x22, 0x1F) : Color.FromRgb(0xF2, 0x8B, 0x82));
    }

    /// <summary>Başlangıç sayfası için CSS değişkenleri.</summary>
    public static string StartCss(Prefs prefs, bool overImage)
    {
        var p = PaletteFor(prefs.ThemeName);
        var accent = Parse(IsValidHex(prefs.AccentColor) ? prefs.AccentColor : "#7C9CFF", "#7C9CFF");
        if (overImage)
            return $"--fg:#fff;--fg2:#f1f3f6;--muted:#e2e5ea;--dim:#d0d4db;--field:rgba(20,22,27,.62);--fieldhover:rgba(20,22,27,.78);--tilehover:rgba(255,255,255,.14);--accent:{Hex(accent)};color-scheme:dark";
        var tileHover = p.Light ? "rgba(0,0,0,.06)" : p.Raised;
        return $"--fg:{p.Fg};--fg2:{p.Fg};--muted:{p.FgMuted};--dim:{p.FgDim};--field:{p.Field};--fieldhover:{p.Hover};--tilehover:{tileHover};--accent:{Hex(accent)};color-scheme:{(p.Light ? "light" : "dark")}";
    }
}
