using System.Windows.Input;

namespace Vetra;

/// <summary>Özelleştirilebilir klavye kısayolları.</summary>
public static class ShortcutMap
{
    public static readonly (string Command, string Label, string DefaultKey)[] Editable =
    {
        ("newtab",         "Yeni sekme",                     "Ctrl+T"),
        ("closetab",       "Sekmeyi kapat",                  "Ctrl+W"),
        ("reopentab",      "Kapatılan sekmeyi yeniden aç",   "Ctrl+Shift+T"),
        ("newwindow",      "Yeni pencere",                   "Ctrl+N"),
        ("privatewindow",  "Yeni gizli pencere",             "Ctrl+Shift+N"),
        ("palette",        "Komut paleti",                   "Ctrl+K"),
        ("find",           "Sayfada bul",                    "Ctrl+F"),
        ("downloads",      "İndirmeler",                     "Ctrl+J"),
        ("history",        "Geçmiş",                         "Ctrl+H"),
        ("bookmarks",      "Yer imleri",                     "Ctrl+Shift+O"),
        ("bookmarksbar",   "Yer imleri çubuğunu göster",     "Ctrl+Shift+B"),
        ("fullscreen",     "Tam ekran",                      "F11"),
        ("forcedark",      "Koyu moda zorla (bu site)",      ""),
        ("qr",             "Bu sayfanın QR kodu",            ""),
        ("fullscreenshot", "Tam sayfa ekran görüntüsü al",   ""),
        ("picker",         "Öğe seç ve gizle (Zapper)",      ""),
    };

    public static string? Format(Key key, bool ctrl, bool shift, bool alt)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin or Key.System or Key.None)
            return null;

        var parts = new List<string>(4);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        parts.Add(KeyName(key));
        return string.Join("+", parts);
    }

    private static string KeyName(Key key) => key switch
    {
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemPlus or Key.Add => "+",
        Key.OemMinus or Key.Subtract => "-",
        >= Key.D0 and <= Key.D9 => ((char)('0' + (key - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => "Num" + (key - Key.NumPad0),
        _ => key.ToString(),
    };

    public static string? ResolveCustom(IReadOnlyDictionary<string, string>? custom, Key key, bool ctrl, bool shift, bool alt)
    {
        if (custom is null || custom.Count == 0) return null;
        var combo = Format(key, ctrl, shift, alt);
        if (combo is null) return null;
        foreach (var (cmd, bound) in custom)
        {
            if (!string.IsNullOrWhiteSpace(bound) && bound.Trim().Equals(combo, StringComparison.OrdinalIgnoreCase))
                return cmd;
        }
        return null;
    }
}
