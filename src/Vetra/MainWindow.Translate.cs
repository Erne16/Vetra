using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Çeviri (Google Çeviri ile, yalnızca istenince)

    private string TranslateTarget => string.IsNullOrWhiteSpace(_prefs.TranslateTarget) ? "tr" : _prefs.TranslateTarget;

    /// <summary>
    /// Görünen sayfayı Google Çeviri üzerinden Türkçe açar. Sayfa adresi yalnızca bu komut seçildiğinde Google'a gider;
    /// WebView2 Edge'in yerleşik çevirmenini içermediği için kendi çeviri motorumuz yoktur.
    /// </summary>
    private void TranslatePage()
    {
        if (CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        if (core.Source.Contains(".translate.goog", StringComparison.OrdinalIgnoreCase)) return; // zaten çevrilmiş
        var target = $"https://translate.google.com/translate?sl=auto&tl={TranslateTarget}&u={Uri.EscapeDataString(core.Source)}";
        AppNet.LogManual("Sayfa çevirisi (Google Çeviri)", target); // günlükte yalnızca alan adı/yol görünür, çevrilen adres değil
        core.Navigate(target);
    }

    private void TranslateText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        if (text.Length > 3000) text = text[..3000];
        var target = $"https://translate.google.com/?sl=auto&tl={TranslateTarget}&op=translate&text={Uri.EscapeDataString(text)}";
        AppNet.LogManual("Metin çevirisi (Google Çeviri)", target);
        _ = AddTabAsync(target);
    }

    /// <summary>Bağlantıya sağ tık: "tek kullanımlık sekmede aç" ve "gizli pencerede aç".</summary>
    private void AddLinkMenuItems(CoreWebView2ContextMenuRequestedEventArgs e)
    {
        if (_env is null) return;
        try
        {
            var target = e.ContextMenuTarget;
            if (!target.HasLinkUri || !IsWebAddress(target.LinkUri)) return;
            var link = target.LinkUri;
            var priv = _env.CreateContextMenuItem(Loc.T("Bağlantıyı gizli pencerede aç"), null, CoreWebView2ContextMenuItemKind.Command);
            priv.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => new MainWindow(isPrivate: true, startUrl: link).Show());
            e.MenuItems.Insert(0, priv);

            if (!_isPrivate)
            {
                var disp = _env.CreateContextMenuItem(Loc.T("Bağlantıyı tek kullanımlık sekmede aç"), null, CoreWebView2ContextMenuItemKind.Command);
                disp.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = AddTabAsync(link, disposable: true));
                e.MenuItems.Insert(0, disp);
            }
        }
        catch { }
    }

    /// <summary>Sağ tık menüsüne: seçili metin varsa "çevir", yoksa "sayfayı çevir".</summary>
    private void AddTranslateMenuItems(CoreWebView2 core, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        if (_env is null) return;
        try
        {
            var target = e.ContextMenuTarget;
            CoreWebView2ContextMenuItem item;
            if (target.HasSelection && !string.IsNullOrWhiteSpace(target.SelectionText))
            {
                var text = target.SelectionText.Trim();
                var shown = text.Length > 24 ? text[..24] + "…" : text;
                var searchItem = _env.CreateContextMenuItem(Loc.Fmt("“{0}” için {1} ile ara", shown, SearchEngines.NameFor(_prefs)), null, CoreWebView2ContextMenuItemKind.Command);
                searchItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() =>
                {
                    if (Omnibox.Resolve(text) is { } dest) _ = AddTabAsync(dest);
                });
                e.MenuItems.Insert(0, searchItem);

                item = _env.CreateContextMenuItem(Loc.Fmt("“{0}” metnini {1} diline çevir", shown, Languages.NameOf(TranslateTarget)), null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => TranslateText(text));
            }
            else if (target.Kind == CoreWebView2ContextMenuTargetKind.Page && IsWebAddress(core.Source))
            {
                if (_prefs.Profile.HasAny)
                {
                    var fillItem = _env.CreateContextMenuItem(Loc.T("Formu bilgilerimle doldur"), null, CoreWebView2ContextMenuItemKind.Command);
                    fillItem.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = FillProfileAsync());
                    e.MenuItems.Insert(0, fillItem);
                }
                item = _env.CreateContextMenuItem(Loc.Fmt("Sayfayı {0} diline çevir", Languages.NameOf(TranslateTarget)), null, CoreWebView2ContextMenuItemKind.Command);
                item.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(TranslatePage);
            }
            else return;
            e.MenuItems.Insert(0, _env.CreateContextMenuItem("", null, CoreWebView2ContextMenuItemKind.Separator));
            e.MenuItems.Insert(0, item);
        }
        catch { /* menü değiştirilemezse varsayılan menü kalır */ }
    }

    // ---------------------------------------------------------------- Otomatik çeviri

    /// <summary>
    /// Sayfa yüklenince dili okunur (sayfanın kendi bildirdiği dil). Hedef dilden farklıysa adres çubuğunda çeviri simgesi
    /// belirir (üstte çubuk çıkmaz). Yalnızca "her zaman çevir" listesindeki diller kendiliğinden çevrilir; çeviri ayarı
    /// kapalıysa hiçbir şey olmaz.
    /// </summary>
    private async Task OfferTranslationAsync(BrowserTab tab, CoreWebView2 core)
    {
        try
        {
            tab.PageLanguage = null;
            var url = core.Source;
            if (!IsWebAddress(url)) { if (tab == Current) UpdateTranslateIcon(); return; }
            if (IsTranslatedUrl(url)) { if (tab == Current) UpdateTranslateIcon(); return; }

            var raw = await core.ExecuteScriptAsync("(document.documentElement.lang || '').toLowerCase()");
            var lang = raw.Trim('"');
            if (lang.Length >= 2) lang = lang[..2];
            if (core.Source != url) return;
            tab.PageLanguage = lang.Length == 2 && lang.All(char.IsAsciiLetterLower) && lang != TranslateTarget && !_prefs.NeverTranslateLanguages.Contains(lang) ? lang : null;
            if (tab == Current) UpdateTranslateIcon();

            // Kendiliğinden çeviri sayfa adresini Google'a gönderir: Mutlak Sessizlik Modu'nda yapılmaz (yalnızca simge görünür).
            if (tab.PageLanguage is { } l && _prefs.OfferTranslate && !AppNet.SilentMode && _prefs.AlwaysTranslateLanguages.Contains(l) && tab == Current)
                TranslatePage();
        }
        catch { /* çeviri isteğe bağlıdır */ }
    }

    private static bool IsTranslatedUrl(string? url)
        => url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.EndsWith(".translate.goog", StringComparison.OrdinalIgnoreCase);

    /// <summary>"www-ornek-com.translate.goog/yol?_x_tr_sl=…" adresinden özgün adresi geri çıkarır.</summary>
    private static string? OriginalOfTranslated(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || !u.Host.EndsWith(".translate.goog", StringComparison.OrdinalIgnoreCase)) return null;
        var label = u.Host[..^".translate.goog".Length];
        var host = string.Join("-", label.Split("--").Select(part => part.Replace('-', '.')));
        var query = string.Join("&", u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("_x_tr_")));
        return $"https://{host}{u.AbsolutePath}{(query.Length > 0 ? "?" + query : "")}{u.Fragment}";
    }

    /// <summary>Adres çubuğundaki çeviri simgesi: sayfa başka dildeyse görünür, çevrilmiş sayfada vurgu renginde.</summary>
    private void UpdateTranslateIcon()
    {
        var src = CurrentCore?.Source;
        var translated = IsTranslatedUrl(src);
        var show = _prefs.OfferTranslate && (translated || Current?.PageLanguage is not null);
        AddrTranslateBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (translated) AddrTranslateIcon.Fill = (System.Windows.Media.Brush)FindResource("Accent");
        else AddrTranslateIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
    }

    private void AddrTranslate_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(AddrTranslateBtn) || CurrentCore is not { } core) return;
        var src = core.Source;
        var to = Languages.NameOf(TranslateTarget);
        var root = new StackPanel { Margin = new Thickness(16) };
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        PopupWindow? popup = null;
        Button Btn(string text, Action action, bool primary = false)
        {
            var b = new Button { Content = text, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, IsDefault = primary };
            b.Click += (_, _) => { popup?.CloseOnce(); action(); };
            return b;
        }

        if (IsTranslatedUrl(src))
        {
            root.Children.Add(new TextBlock { Text = Loc.Fmt("Sayfa {0} diline çevrildi (Google Çeviri).", to), TextWrapping = TextWrapping.Wrap, Foreground = Res("Fg") });
            if (OriginalOfTranslated(src) is { } original) root.Children.Add(Btn("Orijinalini göster", () => core.Navigate(original), true));
        }
        else if (Current?.PageLanguage is { } lang)
        {
            var from = Languages.NameOf(lang);
            var always = _prefs.AlwaysTranslateLanguages.Contains(lang);
            root.Children.Add(new TextBlock { Text = Loc.Fmt("Bu sayfa {0}.", from), TextWrapping = TextWrapping.Wrap, Foreground = Res("Fg"), FontSize = 14 });
            root.Children.Add(Btn(Loc.Fmt("{0} diline çevir", to), TranslatePage, true));
            root.Children.Add(Btn(always ? Loc.Fmt("{0} artık kendiliğinden çevrilmesin", from) : Loc.Fmt("{0} her zaman kendiliğinden çevrilsin", from), () =>
            {
                if (always) _prefs.AlwaysTranslateLanguages.Remove(lang);
                else { _prefs.AlwaysTranslateLanguages.Add(lang); _prefs.NeverTranslateLanguages.Remove(lang); TranslatePage(); }
                _prefs.Save();
            }));
            root.Children.Add(Btn(Loc.Fmt("{0} sayfalarda simgeyi gösterme", from), () =>
            {
                if (!_prefs.NeverTranslateLanguages.Contains(lang)) _prefs.NeverTranslateLanguages.Add(lang);
                _prefs.AlwaysTranslateLanguages.Remove(lang);
                _prefs.Save();
                Current!.PageLanguage = null;
                UpdateTranslateIcon();
            }));
        }
        else return;
        root.Children.Add(new TextBlock { Text = Loc.T("Çeviri ayarları: Ayarlar > Çeviri"), Foreground = Res("FgDim"), FontSize = 12, Margin = new Thickness(0, 12, 0, 0) });
        popup = new PopupWindow(this, AddrTranslateBtn, root, 320);
        _ = popup.ShowAsync();
    }
}
