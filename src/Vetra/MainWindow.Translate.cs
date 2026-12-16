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

    private string? _pageTranslateJs;

    /// <summary>
    /// Sayfayı yerinde çevirir: site yeniden açılmaz, görünen ve kaydırınca görünen metinler çevrilir (Assets/PageTranslate.js).
    /// Çevrilecek metin yalnızca bu komut seçildiğinde, Google Çeviri'ye gider (adres, çerez ya da kimlik gitmez).
    /// </summary>
    private async void TranslatePage()
    {
        if (Current is not { } tab || CurrentCore is not { } core || !IsWebAddress(core.Source)) return;
        if (tab.InPageTranslated || IsTranslatedUrl(core.Source)) return;
        if (_pageTranslateJs is null)
        {
            using var s = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("PageTranslate.js")!;
            using var r = new StreamReader(s);
            _pageTranslateJs = r.ReadToEnd();
        }
        tab.InPageTranslated = true;
        tab.TranslatedTo = TranslateTarget;
        UpdateTranslateIcon();
        try { await core.ExecuteScriptAsync(_pageTranslateJs.Replace("__T__", tab.Token)); }
        catch { tab.InPageTranslated = false; UpdateTranslateIcon(); }
    }

    private async void RestoreTranslation()
    {
        if (Current is not { } tab || CurrentCore is not { } core) return;
        tab.InPageTranslated = false;
        UpdateTranslateIcon();
        try { await core.ExecuteScriptAsync("window.__vtrRestore && window.__vtrRestore()"); } catch { }
    }

    private bool _translateFailedShown;

    /// <summary>Sayfadan gelen metin grubunu çevirtir ve cevabı sayfaya geri gönderir.</summary>
    private async Task OnTranslateBatchAsync(BrowserTab tab, CoreWebView2 core, string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var id = doc.RootElement.GetProperty("id").GetInt32();
            var texts = doc.RootElement.GetProperty("texts").EnumerateArray().Select(e => e.GetString() ?? "").ToList();
            var translated = await PageTranslator.TranslateAsync(texts, tab.TranslatedTo ?? TranslateTarget);
            if (!tab.InPageTranslated) return;
            core.PostWebMessageAsJson(System.Text.Json.JsonSerializer.Serialize(new { vtr = id, texts = translated }));
            if (translated is null && !_translateFailedShown)
            {
                _translateFailedShown = true;
                ShowToast("Çeviri yapılamadı. İnternet bağlantınızı kontrol edin.");
            }
            else if (translated is not null) _translateFailedShown = false;
        }
        catch { }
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
                var split = _env.CreateContextMenuItem(Loc.T("Bağlantıyı bölünmüş ekranda aç"), null, CoreWebView2ContextMenuItemKind.Command);
                split.CustomItemSelected += (_, _) => Dispatcher.BeginInvoke(() => _ = OpenUrlInSplitAsync(link));
                e.MenuItems.Insert(0, split);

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
        var translated = IsTranslatedUrl(src) || Current?.InPageTranslated == true;
        var show = _prefs.OfferTranslate && (translated || Current?.PageLanguage is not null);
        AddrTranslateBtn.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        AddrTranslateBtn.ToolTip = Loc.T(translated ? "Çeviri açık: ayarlar ve kapatma" : "Sayfayı çevir");
        if (translated) AddrTranslateIcon.Fill = (System.Windows.Media.Brush)FindResource("Accent");
        else AddrTranslateIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
    }

    private void AddrTranslate_Click(object sender, RoutedEventArgs e) => ShowTranslatePopup(AddrTranslateBtn);

    /// <summary>Çeviri penceresi (adres çubuğundaki ve araç çubuğundaki çeviri düğmesi aynı pencereyi açar).</summary>
    private void ShowTranslatePopup(FrameworkElement anchor)
    {
        if (PopupWindow.JustClosed(anchor) || CurrentCore is not { } core) return;
        if (!IsWebAddress(core.Source) && !IsTranslatedUrl(core.Source)) { ShowToast("Bu sayfa çevrilemez."); return; }
        var src = core.Source;
        var to = Languages.NameOf(TranslateTarget);
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        PopupWindow? popup = null;
        var legacyOriginal = IsTranslatedUrl(src) ? OriginalOfTranslated(src) : null;
        var isOn = Current?.InPageTranslated == true || IsTranslatedUrl(src);
        var lang = Current?.PageLanguage;
        var from = lang is not null ? Languages.NameOf(lang) : null;

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock { Text = Loc.T("Sayfa çevirisi"), FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });

        // Durum kartı: dil çifti ve açma / kapama anahtarı
        var card = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 12, 12), Margin = new Thickness(0, 10, 0, 0) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = from is null ? to : from + " → " + to, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Res("Fg") });
        var state = new TextBlock { FontSize = 12, Foreground = Res("FgMuted"), Margin = new Thickness(0, 2, 0, 0) };
        left.Children.Add(state);
        grid.Children.Add(left);
        var toggle = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = isOn, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(toggle, Loc.T("Sayfayı çevir"));
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);
        void Show(bool on) => state.Text = Loc.T(on ? "Çeviri açık. Kapatınca özgün metne döner." : "Çeviri kapalı. Açınca görünen metinler çevrilir.");
        Show(isOn);
        toggle.Checked += (_, _) =>
        {
            Show(true);
            if (Current?.InPageTranslated != true && !IsTranslatedUrl(core.Source)) TranslatePage();
        };
        toggle.Unchecked += (_, _) =>
        {
            Show(false);
            if (Current?.InPageTranslated == true) RestoreTranslation();
            else if (legacyOriginal is not null) { popup?.CloseOnce(); core.Navigate(legacyOriginal); }
        };
        card.Child = grid;
        root.Children.Add(card);

        Button Btn(string text, Action action)
        {
            var b = new Button { Content = text, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => { popup?.CloseOnce(); action(); };
            return b;
        }
        if (lang is not null)
        {
            var always = _prefs.AlwaysTranslateLanguages.Contains(lang);
            root.Children.Add(Btn(always ? Loc.Fmt("{0} artık kendiliğinden çevrilmesin", from!) : Loc.Fmt("{0} her zaman kendiliğinden çevrilsin", from!), () =>
            {
                if (always) _prefs.AlwaysTranslateLanguages.Remove(lang);
                else { _prefs.AlwaysTranslateLanguages.Add(lang); _prefs.NeverTranslateLanguages.Remove(lang); if (Current?.InPageTranslated != true) TranslatePage(); }
                _prefs.Save();
            }));
            root.Children.Add(Btn(Loc.Fmt("{0} sayfalarda simgeyi gösterme", from!), () =>
            {
                if (!_prefs.NeverTranslateLanguages.Contains(lang)) _prefs.NeverTranslateLanguages.Add(lang);
                _prefs.AlwaysTranslateLanguages.Remove(lang);
                _prefs.Save();
                if (Current?.InPageTranslated == true) RestoreTranslation();
                Current!.PageLanguage = null;
                UpdateTranslateIcon();
            }));
        }
        root.Children.Add(new TextBlock { Text = Loc.T("Çevirirken sayfadaki görünen metinler Google Çeviri'ye gönderilir; adres ve çerezler gönderilmez. Ayarlar > Çeviri."), Foreground = Res("FgDim"), FontSize = 12, Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap });
        popup = new PopupWindow(this, anchor, root, 340);
        _ = popup.ShowAsync();
    }
}
