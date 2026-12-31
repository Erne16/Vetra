using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace Vetra;

/// <summary>Tema (renk paleti, vurgu rengi, düzen yoğunluğu, biçim ve yazı tipi) yönetimi.</summary>
public static class ThemeManager
{
    public sealed record Palette(string Frame, string Toolbar, string Field, string Raised, string Hover, string Pressed,
                                 string Border, string Fg, string FgMuted, string FgDim, bool Light);

    public sealed record ThemeDef(string Id, string Label, string DefaultAccent, Palette Palette);

    private static readonly Palette Dark = new("#17181C", "#202228", "#2A2C34", "#262830", "#2F323A", "#393D47", "#343741", "#E8EAED", "#A0A6B1", "#6B7280", false);
    private static readonly Palette Black = new("#060608", "#0E0E12", "#18181E", "#141418", "#202128", "#2B2C34", "#262830", "#ECEEF1", "#A0A6B1", "#6B7280", false);
    private static readonly Palette LightP = new("#E6E9EE", "#FFFFFF", "#EEF0F4", "#FFFFFF", "#E3E6EB", "#D5D9E0", "#D3D7DE", "#1B1D21", "#555B66", "#8A909A", true);

    private static readonly Palette Nord = new("#242933", "#2E3440", "#3B4252", "#353C4A", "#434C5E", "#4C566A", "#434C5E", "#ECEFF4", "#B6C0D1", "#7B88A1", false);
    private static readonly Palette Dracula = new("#1E1F29", "#282A36", "#343746", "#2F313D", "#44475A", "#52556B", "#44475A", "#F8F8F2", "#B8BDD4", "#7D83A6", false);
    private static readonly Palette Catppuccin = new("#181825", "#1E1E2E", "#2A2B3C", "#242535", "#36384E", "#45475A", "#3B3D52", "#CDD6F4", "#A6ADC8", "#747B99", false);
    private static readonly Palette Tokyo = new("#16161E", "#1A1B26", "#24283B", "#1F2232", "#2F3549", "#3B4261", "#2F3549", "#C0CAF5", "#9AA5CE", "#636DA6", false);
    private static readonly Palette Gruvbox = new("#1D2021", "#282828", "#3C3836", "#32302F", "#504945", "#665C54", "#504945", "#EBDBB2", "#BDAE93", "#928374", false);
    private static readonly Palette OneDark = new("#1E222A", "#282C34", "#353B45", "#2F343D", "#3E4451", "#4B5263", "#3E4451", "#ABB2BF", "#8A92A3", "#5C6370", false);
    private static readonly Palette Monokai = new("#1E1F1C", "#272822", "#383830", "#2F302A", "#44453B", "#525348", "#44453B", "#F8F8F2", "#B5B5A3", "#75715E", false);
    private static readonly Palette Midnight = new("#110E1B", "#191528", "#241F38", "#201B33", "#2C2645", "#373056", "#322B4D", "#EFEAFE", "#ACA3C7", "#746B91", false);
    private static readonly Palette Graphite = new("#161618", "#202024", "#2B2B30", "#25252A", "#35353B", "#424249", "#35353C", "#F4F4F5", "#A1A1AA", "#71717A", false);
    private static readonly Palette Espresso = new("#14100E", "#1F1815", "#2D231E", "#261E19", "#3A2D27", "#483830", "#3D2F29", "#F5ECE5", "#BEA99B", "#857063", false);
    private static readonly Palette Slate = new("#0F172A", "#1E293B", "#293548", "#233044", "#334155", "#475569", "#334155", "#F1F5F9", "#94A3B8", "#64748B", false);
    private static readonly Palette Carbon = new("#111111", "#1A1A1A", "#262626", "#202020", "#303030", "#3D3D3D", "#333333", "#F5F5F5", "#A3A3A3", "#6E6E6E", false);

    private static readonly Palette Cyber = new("#090A14", "#111326", "#1A1E38", "#161A31", "#23284A", "#2D335E", "#2B3260", "#EAF6FF", "#8EA4C8", "#5C6E91", false);
    private static readonly Palette Crimson = new("#12090D", "#1C0E15", "#2B1520", "#24121B", "#381B29", "#472234", "#3D1E2D", "#FCECF1", "#C49BA8", "#875E6B", false);
    private static readonly Palette Synthwave = new("#170F24", "#231736", "#32214D", "#2B1C42", "#412B63", "#51367A", "#462E6B", "#FAF0FF", "#C2A6D9", "#8569A1", false);
    private static readonly Palette Matrix = new("#07100A", "#0D1B12", "#152B1D", "#112418", "#1D3B28", "#264D34", "#1E3D29", "#E2FCE9", "#84C298", "#518562", false);
    private static readonly Palette Forest = new("#0D1612", "#14211B", "#1D2E26", "#192922", "#243930", "#2D473C", "#273E34", "#E6F4EC", "#97B5A5", "#617D6E", false);
    private static readonly Palette Rose = new("#191724", "#1F1D2E", "#26233A", "#232034", "#312D4A", "#3E395C", "#393552", "#E0DEF4", "#908CAA", "#6E6A86", false);
    private static readonly Palette Amber = new("#16120E", "#201A14", "#2B231B", "#271F18", "#362B20", "#423528", "#3D3125", "#F5EDE2", "#B8A896", "#827363", false);
    private static readonly Palette Ocean = new("#0A121F", "#111C2E", "#192840", "#152236", "#213350", "#2A4063", "#243857", "#E8F1FC", "#93A9C6", "#5F7594", false);

    private static readonly Palette Sepia = new("#EAE2D3", "#F7F2E7", "#EFE7D8", "#FAF6EE", "#E3D9C6", "#D6C9B2", "#D5C9B4", "#2B241B", "#6E604E", "#998A76", true);
    private static readonly Palette Sakura = new("#F3E4EA", "#FFF8FA", "#F7ECF0", "#FFFFFF", "#EEDCE4", "#E4CBD6", "#E5CFD9", "#2A1A22", "#755665", "#A38292", true);
    private static readonly Palette Latte = new("#E6E9EF", "#EFF1F5", "#DCE0E8", "#FFFFFF", "#D4D8E2", "#C6CBD7", "#CCD0DA", "#4C4F69", "#6C6F85", "#8C8FA1", true);
    private static readonly Palette Mint = new("#E4F2EC", "#F5FBF8", "#E9F5F0", "#FFFFFF", "#DAEBE4", "#C8E0D6", "#CAE0D6", "#142B22", "#47695B", "#7A998C", true);
    private static readonly Palette Sky = new("#E5EFFA", "#F5F9FF", "#E9F1FC", "#FFFFFF", "#DCE7F7", "#CBD9F0", "#CEDCF0", "#182436", "#4D607A", "#7F93AD", true);
    private static readonly Palette Sand = new("#EFE9DF", "#FAF6EF", "#F0EAE0", "#FFFDF9", "#E5DDD0", "#D9CEBE", "#DDD4C4", "#2C2419", "#6E6150", "#9C8E7B", true);

    /// <summary>Kullanıcının üç rengiyle ("custom" teması) oluşturulan palet; diğer tonlar bu üç renkten türetilir.</summary>
    public static Palette BuildCustomPalette(string? bgHex, string? surfaceHex, string? textHex)
    {
        var bg = Parse(IsValidHex(bgHex) ? bgHex : "#1B1D26", "#1B1D26");
        var surface = Parse(IsValidHex(surfaceHex) ? surfaceHex : "#252836", "#252836");
        var text = Parse(IsValidHex(textHex) ? textHex : "#E8EAF2", "#E8EAF2");
        var light = Luma(bg) > 0.55;
        var dir = light ? Colors.Black : Colors.White;
        string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        return new Palette(Hex(bg), Hex(surface), Hex(Mix(surface, dir, 0.07)), Hex(Mix(surface, dir, 0.03)), Hex(Mix(surface, dir, 0.13)),
                           Hex(Mix(surface, dir, 0.20)), Hex(Mix(bg, dir, 0.16)), Hex(text), Hex(Mix(text, bg, 0.35)), Hex(Mix(text, bg, 0.62)), light);
    }

    /// <summary>Ayarlardaki sekme genişliği (en geniş sekme, piksel); sekme şeridi bunu okur.</summary>
    public static double TabMaxWidth { get; private set; } = 230;
    public static event Action? TabMaxWidthChanged;

    private static Palette _custom = BuildCustomPalette(null, null, null);

    public static readonly (string Id, string Label, double Max)[] TabWidths = { ("narrow", "Dar", 150), ("normal", "Normal", 230), ("wide", "Geniş", 320) };
    public static readonly int[] UiScales = { 90, 100, 110, 125, 150 };

    public static readonly ThemeDef[] Themes =
    {
        new("custom", "Özel tema", "#7C9CFF", _custom),
        new("system", "Bilgisayarınkine uy", "#7C9CFF", Dark),
        new("dark", "Koyu", "#7C9CFF", Dark),
        new("black", "Gece", "#7C9CFF", Black),
        new("light", "Açık", "#4F6FEF", LightP),

        new("nord", "Nord", "#88C0D0", Nord),
        new("dracula", "Dracula", "#BD93F9", Dracula),
        new("catppuccin", "Mocha", "#CBA6F7", Catppuccin),
        new("tokyo", "Tokyo Night", "#7AA2F7", Tokyo),
        new("gruvbox", "Gruvbox", "#FE8019", Gruvbox),
        new("onedark", "One Dark", "#61AFEF", OneDark),
        new("monokai", "Monokai", "#A6E22E", Monokai),
        new("midnight", "Gece Moru", "#A78BFA", Midnight),
        new("graphite", "Grafit", "#D4D4D8", Graphite),
        new("espresso", "Espresso", "#D4A373", Espresso),
        new("slate", "Arduvaz", "#60A5FA", Slate),
        new("carbon", "Karbon", "#FF6B35", Carbon),

        new("cyber", "Neon", "#00E5FF", Cyber),
        new("crimson", "Kızıl", "#FF2A5F", Crimson),
        new("synthwave", "Synthwave", "#FF5EDF", Synthwave),
        new("matrix", "Matris", "#22C55E", Matrix),
        new("forest", "Orman", "#34D399", Forest),
        new("rose", "Gül", "#EB6F92", Rose),
        new("amber", "Kehribar", "#F5A623", Amber),
        new("ocean", "Okyanus", "#38BDF8", Ocean),

        new("sepia", "Kağıt (Sepya)", "#C25E28", Sepia),
        new("sakura", "Sakura", "#D64572", Sakura),
        new("latte", "Latte", "#7287FD", Latte),
        new("mint", "Nane", "#108A60", Mint),
        new("sky", "Gökyüzü", "#2563EB", Sky),
        new("sand", "Kum", "#B45309", Sand),
    };

    public static readonly (string Name, string Hex)[] Accents =
    {
        ("Mavi", "#7C9CFF"), ("Camgöbeği", "#00E5FF"), ("Mor", "#B392F0"), ("Pembe", "#F28BB8"),
        ("Kızıl", "#FF2A5F"), ("Kırmızı", "#F28B82"), ("Turuncu", "#F5A86B"), ("Sarı", "#F5C26B"),
        ("Limon", "#A6E22E"), ("Yeşil", "#34D399"), ("Turkuaz", "#38BDF8"), ("Gümüş", "#CBD5E1"),
    };

    public static readonly (string Id, string Label, string Hint)[] UiStyles =
    {
        ("vetra", "Standart", "Sekmeler üstte, köşeler yumuşak."),
        ("studio", "Stüdyo", "Sekmeler solda, sayfa çerçeve içinde."),
        ("zen", "Zen", "Solda yalnızca simgeler, adres ortada."),
        ("floating", "Yüzen", "Sekmeler üstte, sayfa çerçeve içinde."),
        ("compact", "Kompakt", "Üst çubuk alçak, sayfaya daha çok yer kalır."),
        ("classic", "Keskin", "Düz çizgiler, köşeli düğmeler."),
        ("gamer", "Oyuncu", "Renkli kenarlar, köşeli yazılar."),
        ("editorial", "Dergi", "Kitap gibi yazılar, bol boşluk."),
    };

    public static readonly (string Id, string Label)[] TabShapes = { ("rounded", "Yuvarlak"), ("pill", "Kapsül"), ("sharp", "Keskin") };
    public static readonly (string Id, string Label)[] AddressStyles = { ("pill", "Kapsül"), ("rounded", "Yuvarlatılmış"), ("square", "Köşeli") };
    public static readonly (string Id, string Label)[] Densities = { ("compact", "Kompakt"), ("normal", "Normal"), ("comfortable", "Rahat") };
    public static readonly (string Id, string Label)[] Fonts =
    {
        ("default", "Normal (Segoe UI)"),
        ("geometric", "Köşeli (Bahnschrift)"),
        ("mono", "Daktilo (Cascadia Mono)"),
        ("serif", "Kitap (Georgia)"),
    };
    public static readonly (string Id, string Label)[] StartGradients =
    {
        ("theme", "Temanın rengi"),
        ("aurora", "Kuzey ışıkları"),
        ("sunset", "Gün batımı"),
        ("mesh", "Yumuşak ağ"),
        ("grid", "Teknik ızgara"),
        ("dots", "Nokta matrisi"),
        ("horizon", "Dalga ufku"),
        ("cyber", "Siber parıltı"),
        ("cosmos", "Kozmik gece"),
        ("stripes", "Minimal çizgiler"),
    };

    public static bool IsSystemLight()
    {
        try
        {
            var val = Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 0);
            return val is int i && i == 1;
        }
        catch { return false; }
    }

    public static Palette PaletteFor(string? theme) => theme switch
    {
        "custom" => _custom,
        "system" => IsSystemLight() ? LightP : Dark,
        "black" => Black,
        "light" => LightP,
        "nord" => Nord,
        "dracula" => Dracula,
        "catppuccin" => Catppuccin,
        "tokyo" => Tokyo,
        "gruvbox" => Gruvbox,
        "onedark" => OneDark,
        "monokai" => Monokai,
        "midnight" => Midnight,
        "graphite" => Graphite,
        "espresso" => Espresso,
        "slate" => Slate,
        "carbon" => Carbon,
        "cyber" => Cyber,
        "crimson" => Crimson,
        "synthwave" => Synthwave,
        "matrix" => Matrix,
        "forest" => Forest,
        "rose" => Rose,
        "amber" => Amber,
        "ocean" => Ocean,
        "sepia" => Sepia,
        "sakura" => Sakura,
        "latte" => Latte,
        "mint" => Mint,
        "sky" => Sky,
        "sand" => Sand,
        _ => Dark,
    };

    public static void ApplyUiStylePreset(Prefs prefs, string style)
    {
        switch (style)
        {
            case "studio":
                prefs.UiStyle = "studio";
                prefs.VerticalTabs = true;
                prefs.VerticalTabsCompact = false;
                prefs.ContentFrame = true;
                prefs.TabShape = "pill";
                prefs.AddressBarStyle = "rounded";
                prefs.UiDensity = "normal";
                prefs.UiFont = "default";
                break;
            case "zen":
                prefs.UiStyle = "zen";
                prefs.VerticalTabs = true;
                prefs.VerticalTabsCompact = true;
                prefs.ContentFrame = true;
                prefs.TabShape = "pill";
                prefs.AddressBarStyle = "pill";
                prefs.UiDensity = "compact";
                prefs.UiFont = "default";
                break;
            case "floating":
                prefs.UiStyle = "floating";
                prefs.VerticalTabs = false;
                prefs.VerticalTabsCompact = false;
                prefs.ContentFrame = true;
                prefs.TabShape = "pill";
                prefs.AddressBarStyle = "pill";
                prefs.UiDensity = "normal";
                prefs.UiFont = "default";
                break;
            case "compact":
                prefs.UiStyle = "compact";
                prefs.VerticalTabs = false;
                prefs.VerticalTabsCompact = false;
                prefs.ContentFrame = false;
                prefs.TabShape = "rounded";
                prefs.AddressBarStyle = "rounded";
                prefs.UiDensity = "compact";
                prefs.UiFont = "default";
                break;
            case "classic":
                prefs.UiStyle = "classic";
                prefs.VerticalTabs = false;
                prefs.VerticalTabsCompact = false;
                prefs.ContentFrame = false;
                prefs.TabShape = "sharp";
                prefs.AddressBarStyle = "square";
                prefs.UiDensity = "comfortable";
                prefs.UiFont = "default";
                break;
            case "gamer":
                prefs.UiStyle = "gamer";
                prefs.VerticalTabs = false;
                prefs.VerticalTabsCompact = false;
                prefs.ContentFrame = true;
                prefs.TabShape = "sharp";
                prefs.AddressBarStyle = "square";
                prefs.UiDensity = "normal";
                prefs.UiFont = "geometric";
                break;
            case "editorial":
                prefs.UiStyle = "editorial";
                prefs.VerticalTabs = false;
                prefs.VerticalTabsCompact = false;
                prefs.ContentFrame = true;
                prefs.TabShape = "pill";
                prefs.AddressBarStyle = "pill";
                prefs.UiDensity = "comfortable";
                prefs.UiFont = "serif";
                break;
            default:
                prefs.UiStyle = "vetra";
                prefs.VerticalTabs = false;
                prefs.VerticalTabsCompact = false;
                prefs.ContentFrame = false;
                prefs.TabShape = "rounded";
                prefs.AddressBarStyle = "pill";
                prefs.UiDensity = "normal";
                prefs.UiFont = "default";
                break;
        }
    }

    public static string FontFamilyName(string? id) => id switch
    {
        "geometric" => "Bahnschrift, Segoe UI Variable Text, Segoe UI",
        "mono" => "Cascadia Mono, Consolas, Segoe UI",
        "serif" => "Georgia, Cambria, Segoe UI",
        _ => "Segoe UI Variable Text, Segoe UI",
    };

    public static string CssFontStack(string? id) => id switch
    {
        "geometric" => "\"Bahnschrift\",\"Segoe UI Variable Text\",\"Segoe UI\",system-ui,sans-serif",
        "mono" => "\"Cascadia Mono\",\"Consolas\",\"Segoe UI\",monospace",
        "serif" => "\"Georgia\",\"Cambria\",serif",
        _ => "\"Segoe UI Variable Text\",\"Segoe UI\",system-ui,sans-serif",
    };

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

    /// <summary>İki rengin WCAG kontrast oranı (1-21).</summary>
    public static double Contrast(Color a, Color b)
    {
        static double Channel(byte v) { var c = v / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        static double Luminance(Color c) => 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static Color MoreReadable(Color background, Color dark) => Contrast(background, dark) >= Contrast(background, Colors.White) ? dark : Colors.White;

    /// <summary>Vurgu renginin üstündeki yazı ve simge: koyu ile beyazdan daha okunaklı olanı.</summary>
    public static Color OnAccent(Color accent) => MoreReadable(accent, Color.FromRgb(0x0B, 0x10, 0x20));

    private static Color AccentText(Color accent, Color background, bool light)
    {
        for (var i = 0; i < 12 && Contrast(accent, background) < 4.8; i++) accent = Mix(accent, light ? Colors.Black : Colors.White, 0.1);
        return accent;
    }

    /// <summary>Ana sayfanın vurgu rengi: istenmişse fotoğraftan, yoksa Vetra'nınki.</summary>
    public static Color StartAccent(Prefs prefs)
        => prefs.StartAutoAccent && StartPage.PhotoAccent(prefs) is { } fromPhoto ? fromPhoto : Parse(IsValidHex(prefs.AccentColor) ? prefs.AccentColor : "#7C9CFF", "#7C9CFF");

    /// <summary>
    /// Fotoğrafın en belirgin rengi, koyu zeminde okunacak açıklığa getirilmiş olarak. Renksiz (gri, siyah beyaz) fotoğrafta null.
    /// Parlak pikseller ağır sayılır: fotoğrafta göze çarpan ışıktır, geniş ama karanlık gökyüzü değil.
    /// </summary>
    public static Color? DominantAccent(byte[] image)
    {
        try
        {
            using var input = new System.IO.MemoryStream(image);
            var small = new System.Windows.Media.Imaging.BitmapImage();
            small.BeginInit();
            small.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            small.DecodePixelWidth = 72;
            small.StreamSource = input;
            small.EndInit();
            var bgra = new System.Windows.Media.Imaging.FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[bgra.PixelWidth * bgra.PixelHeight * 4];
            bgra.CopyPixels(pixels, bgra.PixelWidth * 4, 0);

            const int bins = 24;
            var weight = new double[bins];
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var (hue, saturation, value) = Hsv(pixels[i + 2], pixels[i + 1], pixels[i]);
                if (saturation < .12 || value < .15) continue;
                weight[(int)(hue / 360 * bins) % bins] += saturation * value * value * value;
            }
            // Komşu dilimler birlikte sayılır; renk iki dilimin sınırına düşünce kaybolmasın.
            double Around(int b) => weight[b] + (weight[(b + 1) % bins] + weight[(b + bins - 1) % bins]) * .6;
            var best = Enumerable.Range(0, bins).MaxBy(Around);
            if (Around(best) < pixels.Length / 4 * .001) return null;
            double turn = 0, total = 0;
            for (var d = -1; d <= 1; d++) { var w = weight[(best + d + bins) % bins]; turn += w * d; total += w; }
            return FromHsl((best + .5 + (total > 0 ? turn / total : 0)) / bins * 360, .68, .72);
        }
        catch { return null; }
    }

    private static (double Hue, double Saturation, double Value) Hsv(byte r, byte g, byte b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), range = max - min;
        if (range == 0) return (0, 0, max / 255);
        var hue = max == r ? (g - b) / range : max == g ? 2 + (b - r) / range : 4 + (r - g) / range;
        return ((hue * 60 + 360) % 360, range / max, max / 255);
    }

    private static Color FromHsl(double hue, double saturation, double lightness)
    {
        byte Channel(double n)
        {
            var k = (n + hue / 30) % 12;
            return (byte)Math.Round(255 * (lightness - saturation * Math.Min(lightness, 1 - lightness) * Math.Max(-1, Math.Min(Math.Min(k - 3, 9 - k), 1))));
        }
        return Color.FromRgb(Channel(0), Channel(8), Channel(4));
    }

    /// <summary>Ana sayfa kutularının renkleri: kutu zemininde okunan vurgu yazısı ve vurgu renginin üstündeki yazı.</summary>
    public static string StartWidgetCss(Prefs prefs, bool overImage)
    {
        var p = PaletteFor(prefs.ThemeName);
        var accent = StartAccent(prefs);
        var background = overImage ? Color.FromRgb(0x30, 0x32, 0x37) : SolidStartBackground(prefs) ?? Parse(p.Field, p.Field);
        var light = MoreReadable(background, Color.FromRgb(0x0A, 0x0A, 0x0A)) != Colors.White;
        return $":root{{--boxbg:{(overImage ? "rgba(20,22,27,.7)" : "var(--field)")};--boxsolid:{(overImage ? "#1C1E24" : "var(--field)")};--boxshade:{(overImage ? "0 0 3px rgba(0,0,0,.85),0 1px 9px rgba(0,0,0,.75)" : "none")};--textshade:{(overImage ? "0 1px 4px rgba(0,0,0,.5)" : "none")};--onaccent:{Hex(OnAccent(accent))};--accenttext:{Hex(AccentText(accent, background, light))};--czaccent:{Hex(AccentText(accent, Parse(p.Toolbar, p.Toolbar), p.Light))}}}\n";
    }

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static void SetBrush(string key, Color color)
        => Application.Current.Resources[key] = new SolidColorBrush(color);

    private static void SetRes(string key, object value)
        => Application.Current.Resources[key] = value;

    public static void Apply(Prefs prefs)
    {
        if (Application.Current is null) return;
        _custom = BuildCustomPalette(prefs.CustomBg, prefs.CustomSurface, prefs.CustomText);
        var newMax = TabWidths.FirstOrDefault(t => t.Id == prefs.TabWidth).Max is > 0 and var tw ? tw : 230;
        if (Math.Abs(newMax - TabMaxWidth) > 0.5) { TabMaxWidth = newMax; TabMaxWidthChanged?.Invoke(); }
        var p = PaletteFor(prefs.ThemeName);
        var accent = Parse(IsValidHex(prefs.AccentColor) ? prefs.AccentColor : "#7C9CFF", "#7C9CFF");
        var frame = Parse(p.Frame, p.Frame);
        var field = Parse(p.Field, p.Field);

        SetBrush("BgFrame", frame); SetBrush("BgToolbar", Parse(p.Toolbar, p.Toolbar)); SetBrush("BgField", field);
        SetBrush("BgRaised", Parse(p.Raised, p.Raised)); SetBrush("BgHover", Parse(p.Hover, p.Hover)); SetBrush("BgPressed", Parse(p.Pressed, p.Pressed));
        SetBrush("Border", Parse(p.Border, p.Border));
        SetBrush("BgPrivateStrip", PrivateStrip(p));
        SetRes("BrandLogo", LogoImage(Parse(p.Toolbar, p.Toolbar)));
        SetBrush("Fg", Parse(p.Fg, p.Fg)); SetBrush("FgMuted", Parse(p.FgMuted, p.FgMuted)); SetBrush("FgDim", Parse(p.FgDim, p.FgDim));

        var accentColor = p.Light ? Mix(accent, Colors.Black, 0.12) : accent; // açık zeminde kontrast için biraz koyulaştır
        SetBrush("Accent", accentColor);
        // Yazı düğmeleri: vurgu rengi zeminde okunana kadar koyulaşır ya da açılır.
        SetBrush("AccentText", AccentText(accentColor, Parse(p.Toolbar, p.Toolbar), p.Light));
        SetBrush("AccentHover", p.Light ? Mix(accent, Colors.Black, 0.25) : Mix(accent, Colors.White, 0.2));
        SetBrush("AccentFg", OnAccent(accentColor));
        SetBrush("BgSelected", Mix(field, accentColor, p.Light ? 0.22 : 0.28));
        SetBrush("InfoBg", Mix(frame, accentColor, p.Light ? 0.14 : 0.16));
        SetBrush("InfoBorder", Mix(frame, accentColor, p.Light ? 0.35 : 0.30));
        SetBrush("Warn", p.Light ? Color.FromRgb(0xB7, 0x79, 0x1F) : Color.FromRgb(0xF5, 0xC2, 0x6B));
        SetBrush("Danger", p.Light ? Color.FromRgb(0xC5, 0x22, 0x1F) : Color.FromRgb(0xF2, 0x8B, 0x82));

        // Yoğunluk ve biçim belirteçleri
        var (tabH, bdH) = prefs.UiDensity switch
        {
            "compact" => (34.0, prefs.TabShape == "pill" ? 26.0 : 30.0),
            "comfortable" => (46.0, prefs.TabShape == "pill" ? 34.0 : 40.0),
            _ => (42.0, prefs.TabShape == "pill" ? 30.0 : 36.0),
        };
        SetRes("TabItemHeight", tabH);
        SetRes("TabBdHeight", bdH);

        switch (prefs.TabShape)
        {
            case "pill":
                SetRes("TabCornerRadius", new CornerRadius(10));
                SetRes("TabBdMargin", new Thickness(2, 0, 2, 4));
                SetRes("TabAccentHeight", 2.0);
                SetRes("TabAccentMargin", new Thickness(14, 7, 14, 0));
                SetRes("VTabCornerRadius", new CornerRadius(12));
                break;
            case "sharp":
                SetRes("TabCornerRadius", new CornerRadius(2, 2, 0, 0));
                SetRes("TabBdMargin", new Thickness(0));
                SetRes("TabAccentHeight", 3.0);
                SetRes("TabAccentMargin", prefs.UiDensity == "compact" ? new Thickness(10, 4, 10, 0) : new Thickness(10, 6, 10, 0));
                SetRes("VTabCornerRadius", new CornerRadius(4));
                break;
            default:
                SetRes("TabCornerRadius", new CornerRadius(10, 10, 0, 0));
                SetRes("TabBdMargin", new Thickness(0));
                SetRes("TabAccentHeight", 2.0);
                SetRes("TabAccentMargin", prefs.UiDensity == "compact" ? new Thickness(12, 4, 12, 0) : new Thickness(12, 6, 12, 0));
                SetRes("VTabCornerRadius", new CornerRadius(8));
                break;
        }

        var sharp = prefs.UiStyle is "classic" or "gamer" || prefs.TabShape == "sharp";
        SetRes("ControlCornerRadius", sharp ? new CornerRadius(2) : new CornerRadius(8));
        SetRes("CardCornerRadius", prefs.UiStyle is "classic" or "gamer" ? new CornerRadius(4) : new CornerRadius(12));
        SetRes("IconBtnCornerRadius", sharp ? new CornerRadius(2) : (prefs.TabShape == "pill" ? new CornerRadius(12) : new CornerRadius(8)));
        SetRes("UiFontFamily", new FontFamily(FontFamilyName(prefs.UiFont)));
    }

    /// <summary>Başlangıç sayfası için CSS değişkenleri.</summary>
    public static string StartCss(Prefs prefs, bool overImage)
    {
        var p = PaletteFor(prefs.ThemeName);
        var accent = StartAccent(prefs);
        if (overImage)
            return $"--fg:#fff;--fg2:#f1f3f6;--muted:#e2e5ea;--dim:#d0d4db;--field:rgba(20,22,27,.62);--fieldhover:rgba(20,22,27,.78);--tilehover:rgba(255,255,255,.14);--accent:{Hex(accent)};color-scheme:dark";
        if (SolidStartBackground(prefs) is { } solid) return SolidStartCss(solid, accent);
        var tileHover = p.Light ? "rgba(0,0,0,.06)" : p.Raised;
        return $"--fg:{p.Fg};--fg2:{p.Fg};--muted:{p.FgMuted};--dim:{p.FgDim};--field:{p.Field};--fieldhover:{p.Hover};--tilehover:{tileHover};--accent:{Hex(accent)};color-scheme:{(p.Light ? "light" : "dark")}";
    }

    /// <summary>Başlangıç sayfası için seçilen düz renk; başka bir arka plan seçiliyse ya da renk geçersizse null.</summary>
    public static Color? SolidStartBackground(Prefs prefs)
        => prefs.StartBackground == "solid" && IsValidHex(prefs.StartBackgroundColor) ? Parse(prefs.StartBackgroundColor, prefs.StartBackgroundColor) : null;

    /// <summary>Düz renk temadan bağımsız seçilir (koyu temada beyaz, açık temada siyah olabilir): bütün tonlar o renkten türetilir.</summary>
    private static string SolidStartCss(Color bg, Color accent)
    {
        var fg = MoreReadable(bg, Color.FromRgb(0x0A, 0x0A, 0x0A));
        var light = fg != Colors.White;
        var field = Mix(bg, fg, 0.06);
        var hover = Mix(bg, fg, 0.11);
        // Soluk yazılar da sayfada ve arama kutusunda okunmalı: 4,5 oranının altında kalan ton, ana yazı rengine yaklaştırılır.
        string Soft(double fade)
        {
            while (fade > 0 && Math.Min(Contrast(Mix(fg, bg, fade), bg), Contrast(Mix(fg, bg, fade), field)) < 4.5) fade -= 0.05;
            return Hex(Mix(fg, bg, Math.Max(0, fade)));
        }
        return $"--fg:{Hex(fg)};--fg2:{Hex(fg)};--muted:{Soft(0.35)};--dim:{Soft(0.5)};--field:{Hex(field)};--fieldhover:{Hex(hover)};--tilehover:{Hex(hover)};--accent:{Hex(accent)};color-scheme:{(light ? "light" : "dark")}";
    }

    /// <summary>Başlangıç sayfasındaki logonun iki rengi: yazıyla aynı ana renk ve kanadın grisi.</summary>
    public static (string Main, string Wing) StartLogo(Prefs prefs, bool overImage)
    {
        if (overImage) return ("#FFFFFF", "#484C52");
        var (main, wing) = LogoColors(SolidStartBackground(prefs) ?? Parse(PaletteFor(prefs.ThemeName).Frame, "#17181C"));
        return (Hex(main), Hex(wing));
    }

    /// <summary>
    /// Logonun, üstünde durduğu zemine göre renkleri: koyu zeminde beyaz ve koyu gri, açık zeminde siyah ve gri. Kanadın grisi zemine çok
    /// yakınsa (Nord, orta tonlar) seçilene kadar ana renge yaklaştırılır.
    /// </summary>
    public static (Color Main, Color Wing) LogoColors(Color surface)
    {
        var main = MoreReadable(surface, Color.FromRgb(0x0A, 0x0A, 0x0A));
        var brand = main == Colors.White ? Color.FromRgb(0x48, 0x4C, 0x52) : Color.FromRgb(0x64, 0x6A, 0x73);
        var wing = brand;
        for (var t = 0.05; Contrast(wing, surface) < 1.8 && t < 1; t += 0.05) wing = Mix(brand, main, t);
        return (main, wing);
    }

    /// <summary>Logo çizimi (başlangıç sayfasındaki SVG ile aynı biçim), verilen zeminin renklerine göre.</summary>
    public static ImageSource LogoImage(Color surface)
    {
        var (main, wing) = LogoColors(surface);
        static Brush Solid(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(80, 80, 352, 352)))); // kare tuval
        group.Children.Add(new GeometryDrawing(Solid(main), null, Geometry.Parse("M92,104 L180,104 256,296.5 212,408 Z")));
        group.Children.Add(new GeometryDrawing(Solid(wing), null, Geometry.Parse("M332,104 L420,104 300,408 212,408 Z")));
        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    /// <summary>Gizli pencerenin sekme şeridi: açık temada açık mor, yoksa sekme yazıları ve logo koyu morun üstünde okunmazdı.</summary>
    public static Color PrivateStrip(Palette p) => p.Light ? Color.FromRgb(0xDD, 0xD3, 0xEF) : Color.FromRgb(0x1F, 0x18, 0x2E);

    /// <summary>Yeni sekme arka plan deseni için çevrimdışı CSS arka plan değeri.</summary>
    public static string StartBackgroundCss(Prefs prefs)
    {
        var p = PaletteFor(prefs.ThemeName);
        var ac = Parse(IsValidHex(prefs.AccentColor) ? prefs.AccentColor : "#7C9CFF", "#7C9CFF");
        var acRgba = $"rgba({ac.R},{ac.G},{ac.B},{(p.Light ? "0.22" : "0.26")})";
        var acSoft = $"rgba({ac.R},{ac.G},{ac.B},{(p.Light ? "0.10" : "0.14")})";
        var hairline = p.Light ? "rgba(0,0,0,.045)" : "rgba(255,255,255,.04)";
        var dotCol = p.Light ? "rgba(0,0,0,.09)" : "rgba(255,255,255,.08)";

        return prefs.StartGradientStyle switch
        {
            "aurora" => $"radial-gradient(950px 520px at 18% 10%,{acRgba} 0%,transparent 65%),radial-gradient(820px 540px at 84% 18%,rgba(16,185,129,{(p.Light ? ".16" : ".20")}) 0%,transparent 62%),radial-gradient(760px 460px at 50% 95%,rgba(139,92,246,{(p.Light ? ".14" : ".18")}) 0%,transparent 60%),{p.Frame}",
            "sunset" => $"radial-gradient(900px 520px at 22% 15%,rgba(245,158,11,{(p.Light ? ".20" : ".22")}) 0%,transparent 62%),radial-gradient(880px 560px at 80% 22%,rgba(236,72,153,{(p.Light ? ".18" : ".22")}) 0%,transparent 64%),linear-gradient(160deg,{p.Raised} 0%,{p.Frame} 72%)",
            "mesh" => $"radial-gradient(640px 480px at 12% 18%,{acRgba} 0%,transparent 65%),radial-gradient(680px 520px at 88% 76%,{acSoft} 0%,transparent 65%),radial-gradient(900px 600px at 50% 45%,{p.Raised} 0%,{p.Frame} 75%)",
            "grid" => $"radial-gradient(900px 460px at 50% 0%,{acSoft} 0%,transparent 65%),linear-gradient({hairline} 1px,transparent 1px),linear-gradient(90deg,{hairline} 1px,transparent 1px),{p.Frame};background-size:auto,32px 32px,32px 32px,auto",
            "dots" => $"radial-gradient(820px 520px at 50% 0%,{acSoft} 0%,transparent 65%),radial-gradient({dotCol} 1.2px,transparent 1.2px),{p.Frame};background-size:auto,24px 24px,auto",
            "horizon" => $"radial-gradient(1200px 420px at 50% 108%,{acRgba} 0%,transparent 65%),linear-gradient(180deg,{p.Frame} 0%,{p.Raised} 100%)",
            "cyber" => $"radial-gradient(700px 460px at 12% 82%,rgba(0,229,255,{(p.Light ? ".16" : ".20")}) 0%,transparent 60%),radial-gradient(720px 480px at 88% 16%,rgba(255,42,140,{(p.Light ? ".15" : ".18")}) 0%,transparent 60%),linear-gradient({hairline} 1px,transparent 1px),linear-gradient(90deg,{hairline} 1px,transparent 1px),{p.Frame};background-size:auto,auto,44px 44px,44px 44px,auto",
            "cosmos" => $"radial-gradient(740px 480px at 26% 24%,rgba(124,156,255,{(p.Light ? ".14" : ".20")}) 0%,transparent 62%),radial-gradient(680px 500px at 78% 70%,rgba(168,85,247,{(p.Light ? ".12" : ".17")}) 0%,transparent 62%),radial-gradient({dotCol} 1px,transparent 1px),{p.Frame};background-size:auto,auto,42px 42px,auto",
            "stripes" => $"radial-gradient(880px 500px at 50% 0%,{acSoft} 0%,transparent 65%),repeating-linear-gradient(-45deg,{hairline} 0,{hairline} 1px,transparent 1px,transparent 18px),{p.Frame}",
            _ => p.Light
                ? $"radial-gradient(1200px 600px at 50% -10%,#FFFFFF 0%,{p.Frame} 62%)"
                : $"radial-gradient(1200px 600px at 50% -10%,{p.Raised} 0%,{p.Frame} 62%)",
        };
    }

    private sealed class ThemeExportDto
    {
        public string? ThemeName { get; set; }
        public string? AccentColor { get; set; }
        public string? UiStyle { get; set; }
        public string? TabShape { get; set; }
        public string? AddressBarStyle { get; set; }
        public string? UiDensity { get; set; }
        public bool? ContentFrame { get; set; }
        public string? UiFont { get; set; }
        public string? CustomBg { get; set; }
        public string? CustomSurface { get; set; }
        public string? CustomText { get; set; }
        public string? TabWidth { get; set; }
        public int? UiScale { get; set; }
        public bool? VerticalTabs { get; set; }
        public bool? VerticalTabsCompact { get; set; }
        public bool? ShowBookmarksBar { get; set; }
        public bool? Animations { get; set; }
        public string? StartBackground { get; set; }
        public string? StartBackgroundColor { get; set; }
        public string? StartGradientStyle { get; set; }
        public string? StartWallpaper { get; set; }
        public bool? StartShowLogo { get; set; }
        public bool? StartShowSearch { get; set; }
        public bool? StartShowShortcuts { get; set; }
        public bool? StartShowTopSites { get; set; }
        public bool? StartShowFooter { get; set; }
        public bool? StartShowClock { get; set; }
        public string? StartClockStyle { get; set; }
        public bool? StartClock24h { get; set; }
        public bool? StartClockSeconds { get; set; }
        public bool? StartClockDate { get; set; }
        public int? StartBgDim { get; set; }
        public int? StartBgBlur { get; set; }
    }

    public static string ExportThemeJson(Prefs prefs) => JsonSerializer.Serialize(new ThemeExportDto
    {
        ThemeName = prefs.ThemeName,
        AccentColor = prefs.AccentColor,
        UiStyle = prefs.UiStyle,
        TabShape = prefs.TabShape,
        AddressBarStyle = prefs.AddressBarStyle,
        UiDensity = prefs.UiDensity,
        ContentFrame = prefs.ContentFrame,
        UiFont = prefs.UiFont,
        CustomBg = prefs.CustomBg, CustomSurface = prefs.CustomSurface, CustomText = prefs.CustomText,
        TabWidth = prefs.TabWidth, UiScale = prefs.UiScale,
        VerticalTabs = prefs.VerticalTabs,
        VerticalTabsCompact = prefs.VerticalTabsCompact,
        ShowBookmarksBar = prefs.ShowBookmarksBar,
        Animations = prefs.Animations,
        StartBackground = prefs.StartBackground,
        StartBackgroundColor = prefs.StartBackgroundColor,
        StartGradientStyle = prefs.StartGradientStyle,
        StartWallpaper = prefs.StartWallpaper,
        StartShowLogo = prefs.StartShowLogo,
        StartShowSearch = prefs.StartShowSearch,
        StartShowShortcuts = prefs.StartShowShortcuts,
        StartShowTopSites = prefs.StartShowTopSites,
        StartShowFooter = prefs.StartShowFooter,
        StartShowClock = prefs.StartShowClock,
        StartClockStyle = prefs.StartClockStyle,
        StartClock24h = prefs.StartClock24h, StartClockSeconds = prefs.StartClockSeconds, StartClockDate = prefs.StartClockDate,
        StartBgDim = prefs.StartBgDim,
        StartBgBlur = prefs.StartBgBlur,
    }, new JsonSerializerOptions { WriteIndented = true });

    public static bool TryImportThemeJson(string json, Prefs target)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > 32_768) return false;
        ThemeExportDto? dto;
        try { dto = JsonSerializer.Deserialize<ThemeExportDto>(json); }
        catch { return false; }
        if (dto is null) return false;

        if (dto.ThemeName is { } tn && Themes.Any(t => t.Id == tn)) target.ThemeName = tn;
        if (IsValidHex(dto.AccentColor)) target.AccentColor = dto.AccentColor!.ToUpperInvariant();
        if (dto.UiStyle is { } us && UiStyles.Any(s => s.Id == us)) target.UiStyle = us;
        if (dto.TabShape is { } ts && TabShapes.Any(s => s.Id == ts)) target.TabShape = ts;
        if (dto.AddressBarStyle is { } ab && AddressStyles.Any(s => s.Id == ab)) target.AddressBarStyle = ab;
        if (dto.UiDensity is { } ud && Densities.Any(s => s.Id == ud)) target.UiDensity = ud;
        if (dto.ContentFrame is { } cf) target.ContentFrame = cf;
        if (dto.UiFont is { } uf && Fonts.Any(s => s.Id == uf)) target.UiFont = uf;
        if (IsValidHex(dto.CustomBg)) target.CustomBg = dto.CustomBg!.ToUpperInvariant();
        if (IsValidHex(dto.CustomSurface)) target.CustomSurface = dto.CustomSurface!.ToUpperInvariant();
        if (IsValidHex(dto.CustomText)) target.CustomText = dto.CustomText!.ToUpperInvariant();
        if (dto.TabWidth is { } tw2 && TabWidths.Any(s => s.Id == tw2)) target.TabWidth = tw2;
        if (dto.UiScale is { } sc2 && UiScales.Contains(sc2)) target.UiScale = sc2;
        if (dto.VerticalTabs is { } vt) target.VerticalTabs = vt;
        if (dto.VerticalTabsCompact is { } vtc) target.VerticalTabsCompact = vtc;
        if (dto.ShowBookmarksBar is { } sb) target.ShowBookmarksBar = sb;
        if (dto.Animations is { } an) target.Animations = an;
        if (dto.StartBackground is "gradient" or "solid" or "wallpaper" or "image") target.StartBackground = dto.StartBackground;
        if (IsValidHex(dto.StartBackgroundColor)) target.StartBackgroundColor = dto.StartBackgroundColor!.ToUpperInvariant();
        if (dto.StartGradientStyle is { } sg && StartGradients.Any(s => s.Id == sg)) target.StartGradientStyle = sg;
        if (dto.StartWallpaper is { } sw && StartPage.BuiltinWallpapers.Any(w => w.Id == sw)) target.StartWallpaper = sw;
        if (dto.StartShowLogo is { } sl) target.StartShowLogo = sl;
        if (dto.StartShowSearch is { } ss) target.StartShowSearch = ss;
        if (dto.StartShowShortcuts is { } sh) target.StartShowShortcuts = sh;
        if (dto.StartShowTopSites is { } st) target.StartShowTopSites = st;
        if (dto.StartShowFooter is { } sf) target.StartShowFooter = sf;
        if (dto.StartShowClock is { } sc) target.StartShowClock = sc;
        if (dto.StartClock24h is { } c24) target.StartClock24h = c24;
        if (dto.StartClockSeconds is { } csec) target.StartClockSeconds = csec;
        if (dto.StartClockDate is { } cdt) target.StartClockDate = cdt;
        if (dto.StartClockStyle is { } scs && StartPage.ClockStyles.Any(c => c.Id == scs)) target.StartClockStyle = scs;
        if (dto.StartBgDim is { } dim) target.StartBgDim = Math.Clamp(dim, 0, 70);
        if (dto.StartBgBlur is { } blur) target.StartBgBlur = Math.Clamp(blur, 0, 20);
        return true;
    }
}
