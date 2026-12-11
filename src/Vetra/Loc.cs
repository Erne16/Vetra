using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace Vetra;

/// <summary>
/// Arayüz dili (Türkçe / İngilizce). Türkçe metnin kendisi anahtardır: sözlükte karşılığı varsa İngilizcesi gösterilir, yoksa Türkçesi kalır.
/// Böylece eksik bir çeviri arayüzü bozmaz. Sözlük gömülü "Strings.en.tsv" dosyasıdır (satır: Türkçe TAB İngilizce; satır sonu için \n yazılır).
/// XAML ve koddan kurulan pencerelerdeki sabit metinler, öğe yüklenirken (Loaded) çevrilir; değişimi uygulamak için yeniden başlatma gerekir.
/// </summary>
public static class Loc
{
    private static Dictionary<string, string> _en = new();
    public static string Lang { get; private set; } = "tr";
    public static bool IsEnglish => Lang == "en";

    /// <summary>"auto" → Windows arayüz dili Türkçe ise Türkçe, değilse İngilizce; "tr" / "en" doğrudan.</summary>
    public static string Resolve(string? pref, string? uiCulture = null)
    {
        if (pref is "tr" or "en") return pref;
        var two = (uiCulture ?? System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName).ToLowerInvariant();
        return two == "tr" ? "tr" : "en";
    }

    public static Dictionary<string, string> Parse(string tsv)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in tsv.Replace("\r", "").Split('\n'))
        {
            if (raw.Length == 0 || raw[0] == '#') continue;
            var i = raw.IndexOf('\t');
            if (i <= 0 || i == raw.Length - 1) continue;
            d[Unescape(raw[..i])] = Unescape(raw[(i + 1)..]);
        }
        return d;
    }

    private static string Unescape(string s) => s.Replace("\\n", "\n").Replace("\\t", "\t");

    public static void Init(string? pref)
    {
        Lang = Resolve(pref);
        if (Lang != "en") return;
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Strings.en.tsv");
            if (s is null) return;
            using var r = new StreamReader(s);
            _en = Parse(r.ReadToEnd());
        }
        catch { /* sözlük okunamazsa Türkçe kalır */ }
    }

    public static void SetDictionary(Dictionary<string, string> en, string lang = "en") { _en = en; Lang = lang; _prefixKeys = null; } // testler için

    /// <summary>Türkçe metnin geçerli dildeki karşılığı (yoksa aynısı).</summary>
    private static List<string>? _prefixKeys;

    public static string T(string tr)
    {
        if (Lang != "en" || string.IsNullOrEmpty(tr)) return tr;
        if (_en.TryGetValue(tr, out var en)) return en;
        // "Başlık: ayrıntı" gibi sonradan değer eklenen iletiler: sondaki ": " ile biten anahtar önek olarak çevrilir.
        _prefixKeys ??= _en.Keys.Where(k => k.Length >= 6 && (k.EndsWith(": ", StringComparison.Ordinal) || k.EndsWith(":", StringComparison.Ordinal) || k.EndsWith("( ", StringComparison.Ordinal))).ToList();
        foreach (var p in _prefixKeys)
            if (tr.Length > p.Length && tr.StartsWith(p, StringComparison.Ordinal)) return _en[p] + tr[p.Length..];
        return tr;
    }

    /// <summary>Biçim dizesi (Türkçe, {0} yer tutuculu) geçerli dile çevrilip doldurulur. Çeviri bozuksa Türkçesi kullanılır.</summary>
    public static string Fmt(string tr, params object?[] args)
    {
        try { return string.Format(T(tr), args); }
        catch (FormatException) { return string.Format(tr, args); }
    }

    // ---------------------------------------------------------------- Arayüz ağacı

    private static bool _installed;
    public static string? LastError;

    /// <summary>
    /// Pencereler, kullanıcı denetimleri (sayfalar, paneller) yüklenince ve açılır menüler açılınca bütün sabit metinleri çevirir.
    /// (WPF, Loaded olayını her öğe için değil yalnızca bu türler için güvenilir verir; bu yüzden ağaç elle gezilir.)
    /// Bağlı (binding) değerlere dokunmaz.
    /// </summary>
    public static void Install()
    {
        if (_installed || Lang != "en") return;
        _installed = true;
        RoutedEventHandler onLoaded = (s, _) => TranslateTree((DependencyObject)s);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, onLoaded);
        EventManager.RegisterClassHandler(typeof(UserControl), FrameworkElement.LoadedEvent, onLoaded);
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, onLoaded);
    }

    public static void TranslateTree(DependencyObject root)
    {
        try
        {
            var seen = new HashSet<DependencyObject>();
            Walk(root, seen);
        }
        catch (Exception ex) { LastError = ex.ToString(); }
    }

    private static void Walk(DependencyObject d, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(d)) return;
        if (d is FrameworkElement e) TranslateOne(e);
        if (d is System.Windows.Controls.Primitives.Popup p && p.Child is { } pc) Walk(pc, seen);
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject c) Walk(c, seen);
        if (d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D)
        {
            var n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(d);
            for (var i = 0; i < n; i++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(d, i), seen);
        }
    }

    private static void TranslateOne(FrameworkElement e)
    {
        switch (e)
        {
            case SettingRow sr:
                if (!string.IsNullOrEmpty(sr.Title)) sr.Title = T(sr.Title);
                if (!string.IsNullOrEmpty(sr.Description)) sr.Description = T(sr.Description);
                break;
            case TextBlock tb when !BindingOperations.IsDataBound(tb, TextBlock.TextProperty) && tb.Inlines.Count <= 1: tb.Text = T(tb.Text); break;
            case Window w: w.Title = T(w.Title); break;
            case ComboBox cb when cb.ItemsSource is null && cb.Items.Count > 0 && cb.Items.OfType<string>().Any():
                {
                    var sel = cb.SelectedIndex;
                    var items = cb.Items.Cast<object>().Select(i => i is string s ? T(s) : i).ToList();
                    if (!items.SequenceEqual(cb.Items.Cast<object>())) { cb.Items.Clear(); foreach (var i in items) cb.Items.Add(i); cb.SelectedIndex = sel; }
                    break;
                }
        }
        if (e is ContentControl cc && cc.Content is string c && !BindingOperations.IsDataBound(cc, ContentControl.ContentProperty)) cc.Content = T(c);
        if (e is HeaderedContentControl hc && hc.Header is string h) hc.Header = T(h);
        if (e is HeaderedItemsControl hi && hi.Header is string hs) hi.Header = T(hs);
        if (e.ToolTip is string tip) e.ToolTip = T(tip);
        var name = System.Windows.Automation.AutomationProperties.GetName(e);
        if (!string.IsNullOrEmpty(name)) System.Windows.Automation.AutomationProperties.SetName(e, T(name));
    }
}
