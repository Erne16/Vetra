using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vetra;

/// <summary>
/// Ayarlar: soldan kategori menüsü, arama kutusu ve kartlar. Değişiklikler anında uygulanır ve kaydedilir
/// (Kaydet/İptal düğmesi yok), tıpkı diğer tarayıcıların ayar sayfalarında olduğu gibi.
/// </summary>
public partial class SettingsPage : UserControl
{
    private static readonly string[] PageTitles = { "Genel", "Gizlilik", "Site izinleri", "İndirmeler", "Hakkında", "Şifreler", "Görünüm", "Uzantılar", "Çeviri", "Geçmiş", "Yer imleri", "Bağlantı", "Sekmeler", "Kenar çubuğu", "Ana sayfa" };
    private static readonly string[] PageSubtitles =
    {
        "Vetra nasıl açılsın, nerede arasın, nasıl gezilsin",
        "Reklamlar, izleyiciler ve sildikleriniz",
        "Siteler kameranızı, konumunuzu ve bildirimleri ne zaman kullanabilsin",
        "Dosyalar nereye insin, ne kadar hızlı insin",
        "Sürüm, güncellemeler ve Vetra'nın kurduğu bağlantılar",
        "Hesaplarınız, adres bilgileriniz ve eşitleme",
        "Vetra'nın renkleri, düzeni ve düğmeleri",
        "Vetra'ya eklediğiniz küçük programlar",
        "Yabancı dildeki sayfalar",
        "Bu bilgisayarda gezdiğiniz sayfalar",
        "Kaydettiğiniz siteler ve klasörler",
        "Vetra internete ne zaman ve nasıl bağlansın",
        "Sekmelerin duruşu, uyuması ve grupları",
        "Sağdaki çubuk, yan sayfalar ve hızlı notlar",
        "Yeni sekme açınca gördüğünüz sayfa",
    };
    private static readonly int[] AutoLockMinutes = { 0, 1, 5, 15, 30, 60 };
    private static readonly string[] AutoLockLabels = { "Hiçbir zaman (önerilmez)", "1 dakika", "5 dakika", "15 dakika", "30 dakika", "1 saat" };
    private static readonly int[] SleepMinutesOptions = { 15, 30, 60, 120, 240 };
    private static readonly string[] SleepMinutesLabels = { "15 dakika", "30 dakika", "1 saat", "2 saat", "4 saat" };
    private static readonly double[] DefaultZoomOptions = { 0.75, 0.80, 0.90, 1.0, 1.10, 1.25, 1.50 };
    private static readonly string[] DefaultZoomLabels = { "%75", "%80", "%90", "%100", "%110", "%125", "%150" };
    private static readonly string[] PermissionLabels = { "Sor", "Engelle", "İzin ver" };

    private readonly Prefs _prefs;
    private readonly Func<bool, bool, bool, Task> _clearNow;
    private readonly List<Action> _refreshers = new();
    private readonly StackPanel[] _pages;
    private readonly HashSet<Expander> _searchExpanded = new();
    private readonly List<(string Id, Border Border)> _uiStyleCards = new();
    private readonly List<(string Id, bool Light, Button Btn, Border Border)> _themeCards = new();
    private string _themeFilter = "all";
    private int _page;
    private bool _refreshing;

    private readonly Action _openVault;

    /// <summary>Sayfayı barındıran sekmenin kapanması istendiğinde (Esc).</summary>
    public event Action? CloseRequested;

    /// <summary>Bir ayar değişti ve kaydedildi (tema, ana sayfa gibi görünümü hemen güncellemek için).</summary>
    public event Action? Changed;

    public SettingsPage(Prefs prefs, Func<bool, bool, bool, Task> clearNow, string engineVersion, Action openVault)
    {
        InitializeComponent();
        _prefs = prefs;
        _clearNow = clearNow;
        _openVault = openVault;
        _pages = new[] { Page0, Page1, Page2, Page3, Page4, Page5, Page6, Page7, Page8, Page9, Page10, Page11, Page12, Page13, Page14 };
        BindToggle(SilentBox, () => prefs.SilentMode, v => { prefs.SilentMode = v; AppState.ApplySilence(); });

        // ---- Çeviri
        BindToggle(ExtUpdateBox, () => prefs.AutoUpdateExtensions, v => prefs.AutoUpdateExtensions = v);
        BindToggle(OfferTranslateBox, () => prefs.OfferTranslate, v => prefs.OfferTranslate = v);
        BindCombo(TranslateTargetCombo, Languages.Targets.Select(t => t.Name).ToArray(),
            () => Math.Max(0, Array.FindIndex(Languages.Targets, t => t.Code == prefs.TranslateTarget)),
            i => prefs.TranslateTarget = Languages.Targets[i].Code);
        foreach (var (_, name) in Languages.Targets) NeverLangCombo.Items.Add(name);
        NeverLangCombo.SelectedIndex = 1;
        _refreshers.Add(RefreshLanguageLists);
        _refreshers.Add(RefreshDownloads);
        _refreshers.Add(() => _ = RefreshExtensionsAsync());

        // ---- Görünüm ve ana sayfa
        BindCombo(LangCombo, new[] { Loc.T("Otomatik (Windows dili)"), "Türkçe", "English" },
            () => prefs.Language switch { "tr" => 1, "en" => 2, _ => 0 },
            i => prefs.Language = i switch { 1 => "tr", 2 => "en", _ => "auto" });
        BuildUiStyleCards();
        BuildThemeGallery();
        BindToggle(AskDefaultBox, () => prefs.AskDefaultBrowser, v => prefs.AskDefaultBrowser = v);
        _refreshers.Add(() =>
        {
            var isDefault = DefaultBrowser.IsDefault();
            DefaultRow.Description = Loc.T(isDefault ? "Vetra şu an varsayılan tarayıcınız." : "Vetra varsayılan tarayıcınız değil. Windows bu seçimi yalnızca kendi ayarlarından yapmaya izin verir; düğme o sayfayı açar.");
            MakeDefaultBtn.Visibility = isDefault ? Visibility.Collapsed : Visibility.Visible;
        });
        BindToggle(SuggestBox, () => prefs.SearchSuggestions, v => prefs.SearchSuggestions = v);
        BindToggle(AutoListsBox, () => prefs.AutoUpdateLists, v => prefs.AutoUpdateLists = v);
        BindToggle(TurkishListBox, () => prefs.TurkishList, v => { prefs.TurkishList = v; ReloadFilters(); });
        BindToggle(CookieListBox, () => prefs.CookieNoticeList, v => { prefs.CookieNoticeList = v; ReloadFilters(); });
        CustomRulesBox.Text = ListUpdater.LoadCustom();
        BindToggle(DisableGpuBox, () => prefs.DisableGpu, v => prefs.DisableGpu = v);
        BindToggle(DrmBox, () => prefs.DrmEnabled, v => { prefs.DrmEnabled = v; _ = ApplyDrmAsync(v); });
        BindToggle(SleepTabsBox, () => prefs.SleepingTabs, v => { prefs.SleepingTabs = v; SleepTimeoutCombo.IsEnabled = v; });
        BindCombo(SleepTimeoutCombo, SleepMinutesLabels,
            () => Math.Max(0, Array.IndexOf(SleepMinutesOptions, prefs.EffectiveSleepMinutes())),
            i => prefs.SleepTabsMinutes = SleepMinutesOptions[i]);
        _refreshers.Add(() => SleepTimeoutCombo.IsEnabled = prefs.SleepingTabs);
        _refreshers.Add(RefreshSleepExcludeList);
        BindCombo(DefaultZoomCombo, DefaultZoomLabels,
            () =>
            {
                var cur = prefs.EffectiveDefaultZoom();
                var idx = Array.FindIndex(DefaultZoomOptions, z => Math.Abs(z - cur) < 0.01);
                return idx >= 0 ? idx : 3;
            },
            i => prefs.DefaultZoom = DefaultZoomOptions[i]);
        BindToggle(PipBox, () => prefs.PipButton, v => prefs.PipButton = v);
        BindToggle(MouseGesturesBox, () => prefs.MouseGestures, v => prefs.MouseGestures = v);
        BindToggle(VerticalTabsBox, () => prefs.VerticalTabs, v => prefs.VerticalTabs = v);
        BindToggle(BookmarksBarBox, () => prefs.ShowBookmarksBar, v => prefs.ShowBookmarksBar = v);
        BindToggle(ContentFrameBox, () => prefs.ContentFrame, v => prefs.ContentFrame = v);
        BindToggle(SideRailBox, () => prefs.ShowSideRail, v => prefs.ShowSideRail = v);
        BindCombo(TabShapeCombo, ThemeManager.TabShapes.Select(s => s.Label).ToArray(),
            () => Math.Max(0, Array.FindIndex(ThemeManager.TabShapes, s => s.Id == prefs.TabShape)),
            i => prefs.TabShape = ThemeManager.TabShapes[i].Id);
        BindCombo(AddressStyleCombo, ThemeManager.AddressStyles.Select(s => s.Label).ToArray(),
            () => Math.Max(0, Array.FindIndex(ThemeManager.AddressStyles, s => s.Id == prefs.AddressBarStyle)),
            i => prefs.AddressBarStyle = ThemeManager.AddressStyles[i].Id);
        BindCombo(DensityCombo, ThemeManager.Densities.Select(s => s.Label).ToArray(),
            () => Math.Max(0, Array.FindIndex(ThemeManager.Densities, s => s.Id == prefs.UiDensity)),
            i => prefs.UiDensity = ThemeManager.Densities[i].Id);
        BindCombo(AutoUpdateCombo, new[] { "Kendiliğinden güncelle", "Yalnızca haber ver", "Kapalı" },
            () => prefs.AutoUpdateMode switch { "notify" => 1, "off" => 2, _ => 0 },
            i => prefs.AutoUpdateMode = i switch { 1 => "notify", 2 => "off", _ => "auto" });
        BindCombo(UiScaleCombo, ThemeManager.UiScales.Select(s => "%" + s).ToArray(),
            () => Math.Max(0, Array.IndexOf(ThemeManager.UiScales, prefs.UiScale)),
            i => prefs.UiScale = ThemeManager.UiScales[i]);
        BindCombo(TabWidthCombo, ThemeManager.TabWidths.Select(s => s.Label).ToArray(),
            () => Math.Max(0, Array.FindIndex(ThemeManager.TabWidths, s => s.Id == prefs.TabWidth)),
            i => prefs.TabWidth = ThemeManager.TabWidths[i].Id);
        BindCombo(FontCombo, ThemeManager.Fonts.Select(s => s.Label).ToArray(),
            () => Math.Max(0, Array.FindIndex(ThemeManager.Fonts, s => s.Id == prefs.UiFont)),
            i => prefs.UiFont = ThemeManager.Fonts[i].Id);
        BindToggle(DecoyBox, () => prefs.DecoyFiles, v => { prefs.DecoyFiles = v; AppState.SetDecoys(v); });
        BindToggle(AttentionBox, () => prefs.AttentionShield, v => prefs.AttentionShield = v);
        BindToggle(AnimationsBox, () => prefs.Animations, v => prefs.Animations = v);
        BindToggle(ShowShieldBox, () => prefs.ShowShieldButton, v => prefs.ShowShieldButton = v);
        BindToggle(ShowVaultBox, () => prefs.ShowVaultButton, v => prefs.ShowVaultButton = v);
        BindToggle(ShowStarBox, () => prefs.ShowBookmarkStar, v => prefs.ShowBookmarkStar = v);
        BindToggle(ShowHomeBox, () => prefs.ShowHomeButton, v => prefs.ShowHomeButton = v);
        BindToggle(ShowHistoryBox, () => prefs.ShowHistoryButton, v => prefs.ShowHistoryButton = v);
        BindToggle(ShowBookmarksBox, () => prefs.ShowBookmarksButton, v => prefs.ShowBookmarksButton = v);
        BindToggle(ShowExtensionsBox, () => prefs.ShowExtensionsButton, v => prefs.ShowExtensionsButton = v);
        BindToggle(ShowDownloadsBox, () => prefs.ShowDownloadsButton, v => prefs.ShowDownloadsButton = v);
        BindToggle(ShowTranslateBox, () => prefs.ShowTranslateButton, v => prefs.ShowTranslateButton = v);
        BindToggle(ShowPipBox, () => prefs.ShowPipButton, v => prefs.ShowPipButton = v);
        BindToggle(ShowScreenshotBox, () => prefs.ShowScreenshotButton, v => prefs.ShowScreenshotButton = v);
        BindToggle(ShowPrivateBox, () => prefs.ShowPrivateButton, v => prefs.ShowPrivateButton = v);
        BindCombo(StartGradientCombo, ThemeManager.StartGradients.Select(s => s.Label).ToArray(),
            () => Math.Max(0, Array.FindIndex(ThemeManager.StartGradients, s => s.Id == prefs.StartGradientStyle)),
            i => prefs.StartGradientStyle = ThemeManager.StartGradients[i].Id);
        BindToggle(StartClockBox, () => prefs.StartShowClock, v => prefs.StartShowClock = v);
        BindToggle(StartClock24Box, () => prefs.StartClock24h, v => prefs.StartClock24h = v);
        BindToggle(StartClockSecBox, () => prefs.StartClockSeconds, v => prefs.StartClockSeconds = v);
        BindToggle(StartClockDateBox, () => prefs.StartClockDate, v => prefs.StartClockDate = v);
        BuildClockGallery();
        _refreshers.Add(UpdateClockGallery);
        BuildHomePage();
        BuildAccentSwatches();
        StartDimSlider.ValueChanged += (_, _) =>
        {
            var v = (int)Math.Round(StartDimSlider.Value);
            StartDimText.Text = "%" + v;
            if (_refreshing) return;
            prefs.StartBgDim = v; prefs.Save(); Changed?.Invoke();
        };
        StartBlurSlider.ValueChanged += (_, _) =>
        {
            var v = (int)Math.Round(StartBlurSlider.Value);
            StartBlurText.Text = (v == 0 ? Loc.T("Yok") : "%" + v * 5);
            if (_refreshing) return;
            prefs.StartBgBlur = v; prefs.Save(); Changed?.Invoke();
        };
        _refreshers.Add(() =>
        {
            AccentPreview.Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(prefs.AccentColor, "#7C9CFF"));
            CustomBgPreview.Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(prefs.CustomBg, "#1B1D26"));
            CustomSurfacePreview.Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(prefs.CustomSurface, "#252836"));
            CustomTextPreview.Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(prefs.CustomText, "#E8EAF2"));
            StartColorPreview.Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(prefs.StartBackgroundColor, "#17181C"));
            StartDimSlider.Value = Math.Clamp(prefs.StartBgDim, 0, 70);
            StartDimText.Text = "%" + (int)StartDimSlider.Value;
            StartBlurSlider.Value = Math.Clamp(prefs.StartBgBlur, 0, 20);
            StartBlurText.Text = ((int)StartBlurSlider.Value == 0 ? Loc.T("Yok") : "%" + (int)StartBlurSlider.Value * 5);
            UpdateStartBgVisibility();
            foreach (var (id, bd) in _uiStyleCards)
            {
                var on = id == prefs.UiStyle;
                bd.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Border");
                bd.SetResourceReference(Border.BackgroundProperty, on ? "BgSelected" : "BgField");
                bd.BorderThickness = new Thickness(on ? 2 : 1);
            }
            foreach (var (id, _, _, bd) in _themeCards)
            {
                var on = id == prefs.ThemeName;
                bd.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Border");
                bd.SetResourceReference(Border.BackgroundProperty, on ? "BgSelected" : "BgField");
                bd.BorderThickness = new Thickness(on ? 2 : 1);
            }
            ApplyThemeFilter();
        });
        _refreshers.Add(RefreshShortcuts);
        _refreshers.Add(() => ClearPhotoBtn.IsEnabled = File.Exists(StartPage.BackgroundImagePath));
        _refreshers.Add(() =>
        {
            ProfFullName.Text = prefs.Profile.FullName;
            ProfEmail.Text = prefs.Profile.Email;
            ProfPhone.Text = prefs.Profile.Phone;
            ProfAddress.Text = prefs.Profile.Address;
            ProfCity.Text = prefs.Profile.City;
            ProfPostal.Text = prefs.Profile.PostalCode;
            ProfCountry.Text = prefs.Profile.Country;
            SyncFolderBox.Text = prefs.SyncFolder;
        });

        // ---- Şifreler
        BindCombo(AutoLockCombo, AutoLockLabels,
            () => Math.Max(0, Array.IndexOf(AutoLockMinutes, prefs.VaultAutoLockMinutes)),
            i =>
            {
                prefs.VaultAutoLockMinutes = AutoLockMinutes[i];
                AppState.TouchVault(); // yeni süreyi hemen uygula
            });
        BindToggle(UsePasswordsBox, () => prefs.UsePasswords, MainWindow.SetUsePasswords);
        _refreshers.Add(() =>
        {
            // Vetra'nın şifreleri kapalıyken bu ayarların etkisi yoktur.
            foreach (var part in new UIElement[] { OfferSection, ShowVaultBox }) { part.IsEnabled = prefs.UsePasswords; part.Opacity = prefs.UsePasswords ? 1 : 0.45; }
        });
        BindToggle(OfferSaveBox, () => prefs.OfferToSavePasswords, v => prefs.OfferToSavePasswords = v);
        BindToggle(EncryptCookiesBox, () => prefs.EncryptCookies, v => prefs.EncryptCookies = v);
        BindToggle(OfferFillBox, () => prefs.OfferAutofill, v => prefs.OfferAutofill = v);
        _refreshers.Add(RefreshNeverList);
        _refreshers.Add(RefreshVaultState);

        // ---- Genel
        BindCombo(StartupCombo, new[] { "Yeni sekme sayfasını aç", "Kaldığım yerden devam et" },
            () => prefs.StartupMode == "restore" ? 1 : 0,
            i => prefs.StartupMode = i == 1 ? "restore" : "newtab");

        BindCombo(SearchCombo, SearchEngines.All.Select(e => e.Name).ToArray(),
            () => Math.Max(0, Array.FindIndex(SearchEngines.All, e => e.Key == prefs.SearchEngine)),
            i =>
            {
                prefs.SearchEngine = SearchEngines.All[i].Key;
                UpdateCustomSearchVisibility();
            });
        _refreshers.Add(() => { CustomBox.Text = prefs.CustomSearchTemplate; UpdateCustomSearchVisibility(); });

        // ---- Gizlilik ve güvenlik
        BindToggle(AdsBox, () => prefs.BlockAds, v => prefs.BlockAds = v);
        BindToggle(GpcBox, () => prefs.SendGpc, v => prefs.SendGpc = v);
        BindToggle(CosmeticBox, () => prefs.HideAdPlaceholders, v => prefs.HideAdPlaceholders = v);
        BindToggle(HttpsBox, () => prefs.UpgradeToHttps, v => prefs.UpgradeToHttps = v);
        BindToggle(ParamsBox, () => prefs.StripTrackingParams, v => prefs.StripTrackingParams = v);
        BindToggle(StrictBox, () => prefs.StrictTrackingPrevention, v => prefs.StrictTrackingPrevention = v);
        BindToggle(WebRtcBox, () => prefs.BlockWebRtcLeak, v => prefs.BlockWebRtcLeak = v);
        BindToggle(StrictRefBox, () => prefs.StrictReferer, v => prefs.StrictReferer = v);
        BindToggle(FpBox, () => prefs.BlockFingerprinting, v => prefs.BlockFingerprinting = v);
        BindToggle(PhishingBox, () => prefs.PhishingProtection, v => { prefs.PhishingProtection = v; ReloadFilters(); });
        BindToggle(PopupsBox, () => prefs.BlockPopups, v => prefs.BlockPopups = v);
        BindToggle(ExitCookiesBox, () => prefs.ClearCookiesOnExit, v => prefs.ClearCookiesOnExit = v);
        BindToggle(ExitCacheBox, () => prefs.ClearCacheOnExit, v => prefs.ClearCacheOnExit = v);
        BindToggle(ExitHistoryBox, () => prefs.ClearHistoryOnExit, v => prefs.ClearHistoryOnExit = v);
        _refreshers.Add(RefreshExceptions);

        // ---- Site izinleri
        BindPermission(CameraCombo, "camera");
        BindPermission(MicCombo, "microphone");
        BindPermission(GeoCombo, "geolocation");
        BindPermission(NotifCombo, "notifications");

        // ---- İndirmeler
        BindToggle(WarnDownloadBox, () => prefs.WarnRiskyDownloads, v => prefs.WarnRiskyDownloads = v);
        ShowDownloadFolder();
        BindToggle(FastDownloadBox, () => prefs.FastDownloads, v => { prefs.FastDownloads = v; ConnectionsBox.IsEnabled = v; });
        _refreshers.Add(() => ConnectionsBox.IsEnabled = prefs.FastDownloads);
        ConnectionsBox.SelectedItem = ConnectionsBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Content == prefs.DownloadConnections.ToString())
            ?? ConnectionsBox.Items.OfType<ComboBoxItem>().First(i => (string?)i.Content == "8");
        SpeedLimitBox.SelectedItem = SpeedLimitBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string?)i.Tag == prefs.DownloadSpeedLimitKBps.ToString())
            ?? SpeedLimitBox.Items.OfType<ComboBoxItem>().First();
        BindToggle(AskDownloadBox, () => prefs.AskDownloadLocation, v => prefs.AskDownloadLocation = v);
        ProxyBox.Text = prefs.ProxyServer;
        BindCombo(DohCombo, new[] { "Cloudflare (önerilen)", "Quad9", "Özel adres", "Kapalı" },
            () => (prefs.DohMode ?? "cloudflare").ToLowerInvariant() switch { "quad9" => 1, "custom" => 2, "off" => 3, _ => 0 },
            i =>
            {
                prefs.DohMode = i switch { 1 => "quad9", 2 => "custom", 3 => "off", _ => "cloudflare" };
                UpdateDohVisibility();
                Vetra.Cef.CefRuntimeHost.ConfigureDoHLocalState(prefs.DohMode, prefs.EffectiveDohTemplate());
            });
        _refreshers.Add(() => { DohCustomBox.Text = prefs.DohCustomTemplate; UpdateDohVisibility(); });

        // ---- Vetra hakkında
        var version = typeof(SettingsPage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                      ?? typeof(SettingsPage).Assembly.GetName().Version?.ToString() ?? "?";
        VersionText.Text = Loc.T("Sürüm") + " " + version.Split('+')[0];
        EngineText.Text = string.IsNullOrWhiteSpace(engineVersion) ? "bilinmiyor" : engineVersion;
        DataFolderText.Text = AppData.Folder;
        Transparency.Text =
            Loc.T("Vetra kullanım bilgilerinizi toplamaz ve hesap istemez.\n\n") +
            Loc.T("Kendiliğinden bağlandığı yerler:\n") +
            Loc.T("• GitHub: yeni Vetra sürümü var mı diye, en az 12 saatte bir.\n") +
            Loc.T("• easylist.to, filters.adtidy.org, secure.fanboy.co.nz ve phishing.army: reklam ve sahte site listeleri için haftada bir.\n") +
            Loc.T("• clients2.google.com ve Google'ın indirme sunucuları: güvenilmeyen sitelerin listesi için günde bir.\n") +
            Loc.T("• Uzantı mağazaları (Google, Microsoft): mağazadan eklediğiniz uzantı varsa günde bir. Hangi uzantıları kullandığınızı görürler.\n") +
            Loc.T("• accounts.google.com: Google hesabınız açıksa, hesabınız kapanmasın diye.\n") +
            Loc.T("Mutlak sessizlik modu güncellemelerin hepsini durdurur.\n\n") +
            Loc.T("Yalnızca siz bir şey yapınca bağlandığı yerler:\n") +
            Loc.T("• Gezdiğiniz siteler ve seçtiğiniz arama motoru. Arama önerileri açıksa, siz yazarken yazdıklarınızı da görür.\n") +
            Loc.T("• Site adlarını soran hizmet: Ayarlar > Bağlantı'da hangisini seçtiyseniz o.\n") +
            Loc.T("• Google Çeviri: bir sayfa çevrilince.\n") +
            Loc.T("• Simgeler: ana sayfadaki kısayollar ve şifre listesi için, her simge kendi sitesinden.\n") +
            Loc.T("• Open-Meteo: hava durumunu yenilediğinizde. Yazdığınız şehri görür.\n") +
            Loc.T("• api.pwnedpasswords.com: şifreleriniz sızmış mı diye baktığınızda. Şifreniz gitmez; ondan üretilen kodun ilk 5 karakteri gider.\n") +
            Loc.T("• Windows'un konum hizmeti (Microsoft): konumunuza izin verdiğiniz sitelerde.\n\n") +
            Loc.T("Sayfaları açan parçanın (Chromium) Google'a kullanım bilgisi gönderen bölümleri kapalıdır.");

        InitFeatureSettings();
        RefreshFromPrefs();
        ApplyView();
    }

    // ------------------------------------------------------------------ Kontrol bağlama

    private void BindToggle(CheckBox box, Func<bool> get, Action<bool> set)
    {
        _refreshers.Add(() => box.IsChecked = get());

        // Click yerine Checked/Unchecked: klavye, fare ve erişilebilirlik araçları (ekran okuyucu) hepsi bu olayları üretir.
        void OnChanged(object? sender, RoutedEventArgs e)
        {
            if (_refreshing) return; // kod tarafından yapılan başlangıç/sıfırlama değişiklikleri kaydedilmez
            set(box.IsChecked == true);
            _prefs.Save();
            Changed?.Invoke();
        }
        box.Checked += OnChanged;
        box.Unchecked += OnChanged;
    }

    private void BindCombo(ComboBox combo, string[] labels, Func<int> getIndex, Action<int> setIndex)
    {
        foreach (var label in labels) combo.Items.Add(Loc.T(label));
        _refreshers.Add(() => combo.SelectedIndex = getIndex());
        combo.SelectionChanged += (_, _) =>
        {
            if (_refreshing || combo.SelectedIndex < 0) return;
            setIndex(combo.SelectedIndex);
            _prefs.Save();
            Changed?.Invoke();
        };
    }

    private void BindPermission(ComboBox combo, string key)
        => BindCombo(combo, PermissionLabels,
            () => _prefs.GetPermission(key) switch { "block" => 1, "allow" => 2, _ => 0 },
            i => { _prefs.SetPermission(key, i switch { 1 => "block", 2 => "allow", _ => "ask" }); MainWindow.SyncOpenPages(); });

    /// <summary>Ayar başka bir yerden (kalkan) değişti: anahtarlar yeniden okunur.</summary>
    public void Reload() => RefreshFromPrefs();

    private void RefreshFromPrefs()
    {
        _refreshing = true;
        try { foreach (var refresh in _refreshers) refresh(); }
        finally { _refreshing = false; }
    }

    // ------------------------------------------------------------------ Gezinti ve arama

    /// <summary>Belirli bir ayar sayfasını açar (ör. 7 = Uzantılar).</summary>
    public void ShowPage(int index)
    {
        foreach (var nav in NavPanel.Children.OfType<RadioButton>())
            if (nav.Tag is string tag && tag == index.ToString()) { nav.IsChecked = true; return; }
    }

    /// <summary>Gizlilik sekmesindeki filtre kuralları kartını açıp özel kural kutusuna odaklanır.</summary>
    public void OpenCustomRules()
    {
        ShowPage(1);
        FilterListsExpander.IsExpanded = true;
        Dispatcher.BeginInvoke(() =>
        {
            CustomRulesBox.BringIntoView();
            CustomRulesBox.Focus();
        });
    }

    /// <summary>Ana sayfa ayarlarını açar ("Özelleştir > Bütün ayarlar").</summary>
    public void OpenStartPageSection() => ShowPage(HomePageIndex);

    /// <summary>Klavye kısayolları ve kullanıcı betikleri diyaloglarını açmak için.</summary>
    public Action? OpenShortcuts { get; set; }
    /// <summary>Şifreler sayfasını açar; true ise taşıma rehberi de başlar.</summary>
    public Action<bool>? OpenPasswords { get; set; }
    public Action? OpenUserscripts { get; set; }

    private void ShowTour_Click(object sender, RoutedEventArgs e) => new WelcomeTour(Window.GetWindow(this), _prefs, move => { if (OpenPasswords is { } open) open(move); else _openVault(); }).Show();
    private void OpenShortcuts_Click(object sender, RoutedEventArgs e) => OpenShortcuts?.Invoke();
    private void OpenUserscripts_Click(object sender, RoutedEventArgs e) => OpenUserscripts?.Invoke();

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && int.TryParse(tag, out var page))
        {
            _page = page;
            if (IsLoaded || _pages is not null) ApplyView();
            if (_pages is not null && page < _pages.Length && IsLoaded) Anim.FadeIn(_pages[page], 10, 200);
            if (_pages is not null) EnsureEmbedded(page);
            if (page == HomePageIndex && NavHomeNew is not null)
            {
                RefreshFromPrefs(); // saat ve fotoğraf güncel olsun; "Yeni" etiketleri ilk kez şimdi görüldü
                StartCustomize.MarkShown(_prefs, DateTime.UtcNow);
                _prefs.Save();
                NavHomeNew.Visibility = Visibility.Collapsed;
            }
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyView();

    private void SearchClear_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void ApplyView()
    {
        if (_pages is null || PageTitle is null) return;
        var query = SearchBox.Text.Trim();
        var searching = query.Length > 0;
        SearchClearBtn.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        var anyVisible = false;

        if (!searching)
        {
            foreach (var exp in _searchExpanded) exp.IsExpanded = false;
            _searchExpanded.Clear();
        }

        for (var i = 0; i < _pages.Length; i++)
        {
            var page = _pages[i];
            if (!searching)
            {
                page.Visibility = i == _page ? Visibility.Visible : Visibility.Collapsed;
                foreach (FrameworkElement section in page.Children) section.Visibility = Visibility.Visible;
                anyVisible |= i == _page;
            }
            else
            {
                var pageHasMatch = false;
                foreach (FrameworkElement section in page.Children)
                {
                    var hit = SectionMatches(section, query);
                    section.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
                    if (hit) ExpandForSearch(section);
                    pageHasMatch |= hit;
                }
                page.Visibility = pageHasMatch ? Visibility.Visible : Visibility.Collapsed;
                anyVisible |= pageHasMatch;
            }
        }

        // Sayfa başlığının simgesi menüdekiyle aynıdır.
        PageIconTile.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        if (NavPanel.Children.OfType<RadioButton>().FirstOrDefault(n => (string?)n.Tag == _page.ToString()) is { Content: StackPanel { Children: [Border { Child: System.Windows.Shapes.Path icon } tile, ..] } })
            (PageIconTile.Background, PageIcon.Data) = (tile.Background, icon.Data);
        PageTitle.Text = Loc.T(searching ? "Arama sonuçları" : PageTitles[_page]);
        PageSubtitle.Text = searching ? "" : Loc.T(PageSubtitles[_page]);
        PageSubtitle.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        NoResults.Visibility = anyVisible ? Visibility.Collapsed : Visibility.Visible;
        Scroller.ScrollToTop();
    }

    private void ExpandForSearch(DependencyObject root)
    {
        if (root is Expander exp && !exp.IsExpanded)
        {
            exp.IsExpanded = true;
            _searchExpanded.Add(exp);
        }
        foreach (var child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject d) ExpandForSearch(d);
    }

    private static bool SectionMatches(FrameworkElement section, string query)
    {
        if (section.Tag is string keywords && keywords.Contains(query, StringComparison.CurrentCultureIgnoreCase)) return true;
        return ContainsText(section, query);
    }

    private static bool ContainsText(object? node, string query)
    {
        if (node is null) return false;
        switch (node)
        {
            case SettingRow sr:
                if (sr.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                    sr.Description.Contains(query, StringComparison.CurrentCultureIgnoreCase)) return true;
                break;
            case TextBlock tb when tb.Text.Contains(query, StringComparison.CurrentCultureIgnoreCase):
                return true;
            case CheckBox cb when cb.Content is string cs && cs.Contains(query, StringComparison.CurrentCultureIgnoreCase):
                return true;
            case Button btn when btn.Content is string bs && bs.Contains(query, StringComparison.CurrentCultureIgnoreCase):
                return true;
            case Expander exp when ContainsText(exp.Header, query):
                return true;
        }
        if (node is DependencyObject d)
            foreach (var child in LogicalTreeHelper.GetChildren(d))
                if (ContainsText(child, query)) return true;
        return false;
    }

    // ------------------------------------------------------------------ Arama motoru (özel adres)

    private void UpdateCustomSearchVisibility()
    {
        var custom = _prefs.SearchEngine == "custom";
        CustomSearchPanel.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CustomBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { CommitCustomSearch(); e.Handled = true; }
    }

    private void CustomBox_LostFocus(object sender, RoutedEventArgs e) => CommitCustomSearch();

    private void CommitCustomSearch()
    {
        var text = CustomBox.Text.Trim();
        if (text.Length == 0 || SearchEngines.IsValidCustom(text))
        {
            _prefs.CustomSearchTemplate = text;
            _prefs.Save();
            CustomHint.Foreground = (System.Windows.Media.Brush)FindResource("FgMuted");
            CustomHint.Text = Loc.T("http(s) ile başlamalı ve aranacak yeri {0} ile göstermeli. Örnek: https://ornek.com/ara?q={0}");
        }
        else
        {
            CustomHint.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            CustomHint.Text = Loc.T("Geçersiz adres, kaydedilmedi. http:// veya https:// ile başlamalı ve {0} içermeli.");
        }
    }

    // ------------------------------------------------------------------ Gizlilik: istisnalar, temizleme, listeler

    private void RefreshExceptions()
    {
        ExceptionList.Items.Clear();
        foreach (var host in _prefs.DisabledHosts) ExceptionList.Items.Add(host);
        var any = ExceptionList.Items.Count > 0;
        ExceptionEmpty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        ExceptionList.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        RemoveExceptionBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RemoveException_Click(object sender, RoutedEventArgs e)
    {
        if (ExceptionList.SelectedItem is not string host) return;
        _prefs.DisabledHosts = _prefs.DisabledHosts.Where(h => h != host).ToList();
        _prefs.Save();
        RefreshExceptions();
    }

    private async void ClearNow_Click(object sender, RoutedEventArgs e)
    {
        var cookies = ClearNowCookies.IsChecked == true;
        var cache = ClearNowCache.IsChecked == true;
        var history = ClearNowHistory.IsChecked == true;
        if (!cookies && !cache && !history)
        {
            ShowClearStatus("Silinecek bir şey seçmediniz.");
            return;
        }

        var answer = Msg.Show(Window.GetWindow(this),
            Loc.T("Seçilen veriler bu bilgisayardan silinecek. Bu işlem geri alınamaz.\n\nDevam edilsin mi?"),
            Loc.T("Verileri temizle"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        ClearNowBtn.IsEnabled = false;
        ShowClearStatus("Temizleniyor…");
        try
        {
            await _clearNow(cookies, cache, history);
            ShowClearStatus("Temizlendi.");
        }
        catch (Exception ex)
        {
            ShowClearStatus("Temizleme başarısız: " + ex.Message);
        }
        finally
        {
            ClearNowBtn.IsEnabled = true;
        }
    }

    private void ShowClearStatus(string text)
    {
        ClearStatus.Text = text;
        ClearStatus.Visibility = Visibility.Visible;
    }

    private static void ReloadFilters() => _ = Task.Run(() => { try { ListUpdater.LoadInto(AppState.Filters, AppState.Cosmetic); } catch { } });

    private void ApplyCustomRules_Click(object sender, RoutedEventArgs e)
    {
        try { ListUpdater.SaveCustom(CustomRulesBox.Text); CustomRulesBox.Text = ListUpdater.LoadCustom(); }
        catch (Exception ex) { Msg.Show(Window.GetWindow(this), "Kaydedilemedi: " + ex.Message, "Kendi kurallarım", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        ReloadFilters();
        ListStatus.Text = Loc.T("Kendi kurallarınız uygulandı.");
        ListStatus.Visibility = Visibility.Visible;
    }

    private void DrmRestart_Click(object sender, RoutedEventArgs e) => App.Restart();

    /// <summary>Açılınca Widevine hemen indirilir; motor onu ancak yeniden başlayınca yükler (ya da bırakır).</summary>
    private async Task ApplyDrmAsync(bool enabled)
    {
        void Show(string text, bool restart)
        {
            DrmStatus.Text = text;
            DrmBar.Visibility = Visibility.Visible;
            DrmRestartBtn.Visibility = restart ? Visibility.Visible : Visibility.Collapsed;
        }
        if (!enabled) { Show(Loc.T("Vetra yeniden başlayınca silinir."), restart: true); return; }
        DrmBox.IsEnabled = false;
        Show(Loc.T("Google'dan indiriliyor…"), restart: false);
        try
        {
            var version = await WidevineModule.UpdateAsync(Vetra.Cef.CefRuntimeHost.CacheRoot, userInitiated: true);
            Show(Loc.Fmt("Widevine {0} kuruldu. Vetra yeniden başlayınca çalışır.", version), restart: true);
        }
        catch (Exception ex)
        {
            _prefs.DrmEnabled = false;
            _prefs.Save();
            RefreshFromPrefs();
            Show(Loc.Fmt("Kurulamadı: {0}", ex.Message), restart: false);
        }
        finally { DrmBox.IsEnabled = true; }
    }

    private async void UpdateLists_Click(object sender, RoutedEventArgs e)
    {
        UpdateListsBtn.IsEnabled = false;
        ListStatus.Text = Loc.T("İndiriliyor…");
        ListStatus.Visibility = Visibility.Visible;
        try
        {
            ListStatus.Text = (await ListUpdater.UpdateAsync(AppState.Filters, AppState.Cosmetic)).Text;
        }
        catch (Exception ex)
        {
            ListStatus.Text = "Güncelleme başarısız: " + ex.Message;
        }
        finally
        {
            UpdateListsBtn.IsEnabled = true;
        }
    }

    // ------------------------------------------------------------------ Çeviri, geçmiş, yer imleri, indirmeler

    /// <summary>Geçmiş ("gecmis") ve yer imleri ("yerimleri") listelerini ayarların içinde göstermek için.</summary>
    public Func<string, FrameworkElement?>? EmbeddedListFactory { get; set; }

    private void EnsureEmbedded(int page)
    {
        if (page == 9 && HistoryHost.Child is null) HistoryHost.Child = EmbeddedListFactory?.Invoke("gecmis");
        if (page == 10 && BookmarksHost.Child is null) BookmarksHost.Child = EmbeddedListFactory?.Invoke("yerimleri");
        if (page == 3) RefreshDownloads();
        if (page == 11) RefreshNetLog();
        if (page == 2) RefreshSitePerms();
    }

    private static readonly Dictionary<string, string> KindNames = new() { ["camera"] = "Kamera", ["microphone"] = "Mikrofon", ["geolocation"] = "Konum", ["notifications"] = "Bildirimler", ["downloads"] = "Birden fazla indirme", ["clipboard"] = "Panoyu okuma", ["localnetwork"] = "Ev ağı", ["loopback"] = "Bu bilgisayardaki programlar" };

    private void RefreshSitePerms()
    {
        SitePermList.Items.Clear();
        foreach (var (key, value) in _prefs.SitePermissions.Where(p => p.Key.Contains('|')).OrderBy(p => p.Key))
        {
            var i = key.LastIndexOf('|');
            var kind = KindNames.TryGetValue(key[(i + 1)..], out var n) ? Loc.T(n) : key[(i + 1)..];
            SitePermList.Items.Add(new ListBoxItem { Tag = key, Content = $"{key[..i]}  —  {kind}: {(value == "allow" ? Loc.T("izin ver") : Loc.T("engelle"))}" });
        }
        foreach (var host in _prefs.JsDisabledHosts.OrderBy(h => h, StringComparer.OrdinalIgnoreCase))
            SitePermList.Items.Add(new ListBoxItem { Tag = "js|" + host, Content = $"{host}  —  JavaScript: {Loc.T("engelle")}" });
        foreach (var host in _prefs.PopupAllowedHosts.OrderBy(h => h, StringComparer.OrdinalIgnoreCase))
            SitePermList.Items.Add(new ListBoxItem { Tag = "popup|" + host, Content = $"{host}  —  {Loc.T("Açılır pencereler")}: {Loc.T("izin ver")}" });
        SitePermEmpty.Visibility = SitePermList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SitePermList.Visibility = SitePermList.Items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        SitePermRemove.Visibility = SitePermList.Visibility;
    }

    private void SitePermRemove_Click(object sender, RoutedEventArgs e)
    {
        if (SitePermList.SelectedItem is not ListBoxItem { Tag: string key }) return;
        if (key.StartsWith("js|", StringComparison.Ordinal)) _prefs.SetJsDisabledFor(key[3..], false);
        else if (key.StartsWith("popup|", StringComparison.Ordinal)) _prefs.SetPopupAllowedFor(key[6..], false);
        else _prefs.SetPermission(key, "ask");
        try { _prefs.Save(); } catch { }
        MainWindow.SyncOpenPages();
        RefreshSitePerms();
        Changed?.Invoke();
    }

    private void RefreshNetLog()
    {
        NetList.Items.Clear();
        var entries = AppNet.Snapshot();
        NetEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NetList.Visibility = entries.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var e in entries.AsEnumerable().Reverse())
            NetList.Items.Add($"{e.Time:HH:mm:ss}  {(e.UserInitiated ? Loc.T("sizin isteğiniz") : Loc.T("kendiliğinden") + "  ")}  {e.Purpose}  {e.Url}  [{e.Outcome}]");
    }

    private void UpdateDohVisibility()
        => DohCustomBox.Visibility = string.Equals(_prefs.DohMode, "custom", StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void DohCustomBox_LostFocus(object sender, RoutedEventArgs e)
    {
        var text = DohCustomBox.Text.Trim();
        if (text.Length == 0)
        {
            _prefs.DohCustomTemplate = "";
        }
        else if (Prefs.NormalizeDohTemplate(text) is { } ok)
        {
            _prefs.DohCustomTemplate = ok;
            DohCustomBox.Text = ok;
        }
        else
        {
            DohCustomBox.Text = _prefs.DohCustomTemplate;
            Msg.Show(Window.GetWindow(this), "Adres geçersiz. Örnek: https://dns.quad9.net/dns-query", "DNS-over-HTTPS", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try { _prefs.Save(); } catch { }
        Vetra.Cef.CefRuntimeHost.ConfigureDoHLocalState(_prefs.DohMode, _prefs.EffectiveDohTemplate());
    }

    private void ProxyBox_LostFocus(object sender, RoutedEventArgs e)
    {
        var text = ProxyBox.Text.Trim();
        if (text.Length == 0) _prefs.ProxyServer = "";
        else if (Prefs.NormalizeProxy(text) is { } ok) { _prefs.ProxyServer = ok; ProxyBox.Text = ok; }
        else { ProxyBox.Text = _prefs.ProxyServer; Msg.Show(Window.GetWindow(this), "Geçersiz adres. Örnek: 127.0.0.1:8080 ya da socks5://127.0.0.1:1080 (kullanıcı adı/parola olmadan).", "Vekil sunucu", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        try { _prefs.Save(); } catch { }
    }

    private void RefreshNet_Click(object sender, RoutedEventArgs e) => RefreshNetLog();

    private void ClearNet_Click(object sender, RoutedEventArgs e)
    {
        AppNet.Clear();
        RefreshNetLog();
    }

    private void RefreshLanguageLists()
    {
        var sepStyle = (Style)FindResource("CardSeparator");
        void Fill(StackPanel panel, List<string> codes, string empty)
        {
            panel.Children.Clear();
            if (codes.Count == 0)
            {
                panel.Children.Add(new TextBlock { Text = Loc.T(empty), Style = (Style)FindResource("Hint"), Margin = new Thickness(18, 14, 18, 14) });
                return;
            }
            var list = codes.ToList();
            for (var i = 0; i < list.Count; i++)
            {
                if (i > 0) panel.Children.Add(new Border { Style = sepStyle });
                var code = list[i];
                var row = new SettingRow { Title = Languages.NameOf(code) };
                var remove = new Button { Content = Loc.T("Kaldır"), Padding = new Thickness(14, 6, 14, 6) };
                remove.Click += (_, _) => { codes.Remove(code); _prefs.Save(); RefreshLanguageLists(); };
                row.Content = remove;
                panel.Children.Add(row);
            }
        }
        Fill(AlwaysLangList, _prefs.AlwaysTranslateLanguages, "Yok. Adres çubuğundaki çeviri simgesinden “her zaman kendiliğinden çevrilsin” ile eklenir.");
        Fill(NeverLangList, _prefs.NeverTranslateLanguages, "Yok.");
    }

    private void AddNeverLang_Click(object sender, RoutedEventArgs e)
    {
        if (NeverLangCombo.SelectedIndex < 0) return;
        var code = Languages.Targets[NeverLangCombo.SelectedIndex].Code;
        if (!_prefs.NeverTranslateLanguages.Contains(code)) _prefs.NeverTranslateLanguages.Add(code);
        _prefs.AlwaysTranslateLanguages.Remove(code);
        _prefs.Save();
        RefreshLanguageLists();
    }

    private void RefreshDownloads()
    {
        DownloadList.Children.Clear();
        if (DownloadsPanel.Items.Count == 0)
        {
            DownloadList.Children.Add(new TextBlock { Text = Loc.T("Henüz bir şey indirmediniz."), Style = (Style)FindResource("Hint"), Margin = new Thickness(18, 14, 18, 14) });
            return;
        }
        var sepStyle = (Style)FindResource("CardSeparator");
        var first = true;
        foreach (var item in DownloadsPanel.Items.Reverse())
        {
            if (!first) DownloadList.Children.Add(new Border { Style = sepStyle });
            first = false;
            var row = new SettingRow { Title = item.Name, Description = item.Status };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var open = new Button { Content = Loc.T("Aç"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
            open.Click += (_, _) => DownloadOpener.Open(Window.GetWindow(this), item.Path);
            var show = new Button { Content = Loc.T("Klasörde göster"), Padding = new Thickness(14, 6, 14, 6) };
            show.Click += (_, _) => { try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{item.Path}\""); } catch { } };
            buttons.Children.Add(open);
            buttons.Children.Add(show);
            row.Content = buttons;
            DownloadList.Children.Add(row);
        }
    }

    private void OpenDownloads_Click(object sender, RoutedEventArgs e)
    {
        var folder = string.IsNullOrWhiteSpace(_prefs.DownloadFolder)
            ? KnownFolders.Downloads
            : _prefs.DownloadFolder;
        try { Directory.CreateDirectory(folder); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true }); }
        catch { try { Process.Start("explorer.exe", "shell:Downloads"); } catch { } }
    }

    // ------------------------------------------------------------------ Uzantılar

    /// <summary>Uzantıların yükleneceği profil (ana pencerenin ilk sekmesinden).</summary>
    public Func<Vetra.Cef.VetraProfile?>? ProfileProvider { get; set; }

    /// <summary>Bir adresi yeni sekmede açar (uzantı paneli, mağaza).</summary>
    public Action<string>? OpenUrl { get; set; }

    private async Task RefreshExtensionsAsync()
    {
        ExtList.Children.Clear();
        var profile = ProfileProvider?.Invoke();
        if (_prefs.Extensions.Count == 0)
        {
            ExtList.Children.Add(new TextBlock { Text = Loc.T("Henüz uzantı yüklenmedi."), Style = (Style)FindResource("Hint"), Margin = new Thickness(18, 14, 18, 14) });
            return;
        }
        IReadOnlyList<Vetra.Cef.VetraBrowserExtension> present = Array.Empty<Vetra.Cef.VetraBrowserExtension>();
        try { if (profile is not null) present = await profile.GetBrowserExtensionsAsync(); } catch { }

        var sepStyle = (Style)FindResource("CardSeparator");
        var first = true;
        foreach (var ext in _prefs.Extensions.ToList())
        {
            if (!first) ExtList.Children.Add(new Border { Style = sepStyle });
            first = false;
            var live = present.FirstOrDefault(p => p.Id == ext.WebViewId);
            var row = new SettingRow { Title = ext.Name.Length > 0 ? ext.Name : Path.GetFileName(ext.Folder), Description = live is null ? Loc.T("Yüklenemedi ya da bu pencerede kullanılamıyor.") : Loc.Fmt("Sürüm {0}", Extensions.VersionOf(ext.Folder) ?? "?") };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            var toggle = new CheckBox { Style = (Style)FindResource("ToggleSwitch"), IsChecked = ext.Enabled, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            System.Windows.Automation.AutomationProperties.SetName(toggle, row.Title);
            toggle.Checked += async (_, _) => await SetEnabledAsync(ext, live, true);
            toggle.Unchecked += async (_, _) => await SetEnabledAsync(ext, live, false);
            var page = Extensions.PageOf(ext.Folder);
            if (page is not null && live is not null)
            {
                var open = new Button { Content = Loc.T("Aç"), Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(0, 0, 8, 0) };
                var url = $"chrome-extension://{live.Id}/{page.TrimStart('/')}";
                open.Click += (_, _) => OpenUrl?.Invoke(url);
                buttons.Children.Add(open);
            }
            var remove = new Button { Content = Loc.T("Kaldır"), Padding = new Thickness(14, 6, 14, 6) };
            remove.Click += async (_, _) =>
            {
                var removed = false;
                try { removed = live is not null && await live.RemoveAsync(); } catch { }
                _prefs.Extensions.Remove(ext);
                _prefs.Save();
                // Yalnızca Vetra'nın uzantı klasörünün altındakiler silinir (ayar dosyasındaki yol başka bir yeri gösterse bile).
                if (SafePaths.IsStrictlyUnder(ext.Folder, Extensions.Root)) { try { Directory.Delete(ext.Folder, recursive: true); } catch { } }
                ShowExtensionResult(removed);
                await RefreshExtensionsAsync();
            };
            buttons.Children.Insert(0, toggle);
            buttons.Children.Add(remove);
            row.Content = buttons;
            ExtList.Children.Add(row);
        }
    }

    private void RestartForExtensions_Click(object sender, RoutedEventArgs e) => App.Restart();

    private async Task SetEnabledAsync(InstalledExtension ext, Vetra.Cef.VetraBrowserExtension? live, bool enabled)
    {
        ext.Enabled = enabled;
        _prefs.Save();
        var applied = false;
        try { applied = live is not null && await live.EnableAsync(enabled); } catch { }
        ShowExtensionResult(applied);
    }

    /// <summary>Değişiklik hemen uygulandıysa yalnızca bilgi verir; uygulanamadıysa yeniden başlatma düğmesini gösterir.</summary>
    private void ShowExtensionResult(bool applied)
    {
        ExtStatus.Text = applied
            ? Loc.T("Uygulandı. Açık sayfalarda geçerli olması için sayfayı yenileyin.")
            : Loc.T("Uzantı değişikliği kaydedildi. Geçerli olması için Vetra'yı yeniden başlatın.");
        ExtStatus.Foreground = (System.Windows.Media.Brush)FindResource("FgMuted");
        if (!applied) ExtRestartBtn.Visibility = Visibility.Visible;
    }

    private async Task InstallAsync(Func<Task<string>> getFolder)
    {
        var profile = ProfileProvider?.Invoke();
        if (profile is null) { ExtStatus.Text = Loc.T("Uzantı yüklemek için normal bir pencerede en az bir sayfa (ör. yeni sekme) açık olmalı."); return; }
        AddStoreBtn.IsEnabled = AddFolderBtn.IsEnabled = false;
        ExtStatus.Text = Loc.T("İndiriliyor ve yükleniyor…");
        ExtStatus.Foreground = (System.Windows.Media.Brush)FindResource("FgMuted");
        try
        {
            var folder = await getFolder();
            if (!Extensions.ConfirmPermissions(Window.GetWindow(this), folder))
            {
                if (SafePaths.IsStrictlyUnder(folder, Extensions.Root) && Directory.Exists(folder))
                {
                    try { Directory.Delete(folder, recursive: true); } catch { }
                }
                ExtStatus.Text = Loc.T("Kurulum iptal edildi.");
                return;
            }
            var added = await profile.AddBrowserExtensionAsync(folder);
            _prefs.Extensions.RemoveAll(e => e.WebViewId == added.Id || e.Folder.Equals(folder, StringComparison.OrdinalIgnoreCase));
            _prefs.Extensions.Add(new InstalledExtension { Folder = folder, Name = added.Name, WebViewId = added.Id, Enabled = true });
            _prefs.Save();
            ExtStatus.Text = added.IsLive
                ? Loc.Fmt("“{0}” yüklendi. Açık sayfalarda çalışması için sayfayı yenileyin.", added.Name)
                : Loc.Fmt("“{0}” yüklendi. Sayfalarda tam çalışması için Vetra'yı kapatıp yeniden açın.", added.Name);
            if (!added.IsLive) ExtRestartBtn.Visibility = Visibility.Visible;
            StoreBox.Clear();
            await RefreshExtensionsAsync();
        }
        catch (Exception ex)
        {
            ExtStatus.Text = "Yüklenemedi: " + ex.Message;
            ExtStatus.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
        }
        finally
        {
            AddStoreBtn.IsEnabled = AddFolderBtn.IsEnabled = true;
        }
    }

    private async void AddStore_Click(object sender, RoutedEventArgs e)
    {
        var id = Extensions.ParseStoreId(StoreBox.Text);
        if (id is null) { ExtStatus.Text = Loc.T("Bağlantıda uzantı kimliği bulunamadı. Chrome Web Mağazası ya da Edge Eklentileri'nde uzantının sayfasını açıp adres çubuğundaki bağlantının tamamını yapıştırın."); return; }
        var edge = StoreBox.Text.Contains("microsoftedge.microsoft.com", StringComparison.OrdinalIgnoreCase);
        await InstallAsync(() => Extensions.DownloadFromStoreAsync(id, edge));
    }

    private void StoreBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { AddStore_Click(sender, e); e.Handled = true; }
    }

    private async void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Uzantı klasörünü seçin") };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var source = dialog.FolderName;
        if (!File.Exists(Path.Combine(source, "manifest.json"))) { ExtStatus.Text = Loc.T("Seçtiğiniz klasörde bir uzantı yok."); return; }
        await InstallAsync(() => Task.Run(() =>
        {
            // Kaynak klasör taşınsa da çalışsın diye Vetra'nın veri klasörüne kopyalanır.
            var target = Path.Combine(Extensions.Root, "local-" + Path.GetFileName(source.TrimEnd('\\', '/')));
            if (Directory.Exists(target)) Directory.Delete(target, true);
            foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
            Directory.CreateDirectory(target);
            foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)), true);
            return target;
        }));
    }

    private void MakeDefault_Click(object sender, RoutedEventArgs e)
    {
        MainWindow.MakeDefaultBrowser();
        Msg.Show(Window.GetWindow(this), "Windows'un “Varsayılan uygulamalar” sayfası açıldı. Orada Vetra'yı seçip “Varsayılan olarak ayarla”ya basın.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void Connections_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || ConnectionsBox.SelectedItem is not ComboBoxItem { Content: string text } || !int.TryParse(text, out var n)) return;
        _prefs.DownloadConnections = n;
        _prefs.Save();
    }

    private void SpeedLimit_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || SpeedLimitBox.SelectedItem is not ComboBoxItem { Tag: string text } || !int.TryParse(text, out var kbps)) return;
        _prefs.DownloadSpeedLimitKBps = kbps;
        _prefs.Save();
    }

    private void ShowDownloadFolder()
    {
        var path = string.IsNullOrWhiteSpace(_prefs.DownloadFolder)
            ? KnownFolders.Downloads
            : _prefs.DownloadFolder;
        DownloadFolderRow.Description = Loc.Fmt("Şu an: {0}", path);
    }

    private void DownloadFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("İndirme klasörünü seçin") };
        if (!string.IsNullOrWhiteSpace(_prefs.DownloadFolder) && Directory.Exists(_prefs.DownloadFolder)) dialog.InitialDirectory = _prefs.DownloadFolder;
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        _prefs.DownloadFolder = dialog.FolderName;
        _prefs.Save();
        ShowDownloadFolder();
    }

    private void DownloadFolderReset_Click(object sender, RoutedEventArgs e)
    {
        _prefs.DownloadFolder = "";
        _prefs.Save();
        ShowDownloadFolder();
    }

    private void OpenStore_Click(object sender, RoutedEventArgs e) => OpenUrl?.Invoke("https://chromewebstore.google.com/");

    // ------------------------------------------------------------------ Görünüm ve ana sayfa

    private void UpdateStartBgVisibility()
    {
        static Visibility V(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        // Yalnızca seçili arka planla ilgili satırlar durur.
        StartGradientRow.Visibility = StartGradientSep.Visibility = V(_prefs.StartBackground == "gradient");
        StartColorRow.Visibility = StartColorSep.Visibility = V(_prefs.StartBackground == "solid");
        StartPhotoRow.Visibility = StartPhotoSep.Visibility = V(_prefs.StartBackground == "image");
        var isImg = _prefs.StartBackground is "image" or "wallpaper";
        _homeAuto.Visibility = V(isImg);
        StartDimRow.Visibility = StartDimSep.Visibility =
            StartBlurRow.Visibility = StartBlurSep.Visibility = isImg ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildUiStyleCards()
    {
        UiStylePanel.Children.Clear();
        _uiStyleCards.Clear();
        foreach (var (id, label, hint) in ThemeManager.UiStyles)
        {
            var outer = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10),
            };
            outer.SetResourceReference(Border.BackgroundProperty, "BgField");
            outer.SetResourceReference(Border.BorderBrushProperty, "Border");

            var body = new StackPanel();
            var preview = new Border
            {
                Height = 52,
                CornerRadius = new CornerRadius(id == "classic" ? 2 : 6),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 8),
                ClipToBounds = true,
            };
            preview.SetResourceReference(Border.BackgroundProperty, "BgFrame");
            preview.SetResourceReference(Border.BorderBrushProperty, "Border");
            preview.Child = MakeStyleWireframe(id);
            body.Children.Add(preview);

            var titleTb = new TextBlock { Text = Loc.T(label), FontWeight = FontWeights.SemiBold, FontSize = 13 };
            titleTb.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            body.Children.Add(titleTb);

            var hintTb = new TextBlock { Text = Loc.T(hint), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            hintTb.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            body.Children.Add(hintTb);
            outer.Child = body;

            var tpl = new ControlTemplate(typeof(Button));
            tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
            var btn = new Button
            {
                Margin = new Thickness(4),
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                Template = tpl,
                Content = outer,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
            };
            System.Windows.Automation.AutomationProperties.SetName(btn, Loc.T(label));
            var chosen = id;
            btn.Click += (_, _) =>
            {
                ThemeManager.ApplyUiStylePreset(_prefs, chosen);
                _prefs.Save();
                RefreshFromPrefs();
                Changed?.Invoke();
            };
            _uiStyleCards.Add((id, outer));
            UiStylePanel.Children.Add(btn);
        }
    }

    private static UIElement MakeStyleWireframe(string id)
    {
        var g = new Grid();
        if (id is "studio" or "zen")
        {
            var sideW = id == "zen" ? 13 : 28;
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(sideW) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var side = new StackPanel { Margin = new Thickness(3, 6, 3, 6) };
            for (var i = 0; i < 3; i++)
            {
                var p = new Border { Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 0, 4) };
                p.SetResourceReference(Border.BackgroundProperty, i == 0 ? "Accent" : "BgHover");
                side.Children.Add(p);
            }
            g.Children.Add(side);
            var frame = new Border { Margin = new Thickness(0, 5, 5, 5), CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1) };
            frame.SetResourceReference(Border.BackgroundProperty, "BgToolbar");
            frame.SetResourceReference(Border.BorderBrushProperty, "Border");
            if (id == "zen")
            {
                var centerPill = new Border { Width = 54, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(0, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center };
                centerPill.SetResourceReference(Border.BackgroundProperty, "BgField");
                frame.Child = centerPill;
            }
            Grid.SetColumn(frame, 1);
            g.Children.Add(frame);
            return g;
        }

        var sharp = id is "classic" or "gamer";
        var compact = id == "compact";
        var floating = id is "floating" or "editorial";
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(compact ? 13 : 16) });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(compact ? 11 : 14) });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5, 3, 5, 0) };
        for (var i = 0; i < 3; i++)
        {
            var t = new Border
            {
                Width = 26, Height = compact ? 9 : 11, Margin = new Thickness(0, 0, 3, 0),
                CornerRadius = new CornerRadius(sharp ? 0 : 4, sharp ? 0 : 4, 0, 0),
            };
            t.SetResourceReference(Border.BackgroundProperty, i == 0 ? (id == "gamer" ? "Accent" : "BgToolbar") : "BgHover");
            tabs.Children.Add(t);
        }
        g.Children.Add(tabs);

        var bar = new Border { BorderThickness = new Thickness(0, 0, 0, sharp ? 1.5 : 0) };
        bar.SetResourceReference(Border.BackgroundProperty, floating ? "BgFrame" : "BgToolbar");
        bar.SetResourceReference(Border.BorderBrushProperty, id == "gamer" ? "Accent" : "Border");
        var pill = new Border
        {
            Height = compact ? 5 : 7,
            Width = floating ? 68 : double.NaN,
            HorizontalAlignment = floating ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
            Margin = new Thickness(8, 3, 8, 3),
            CornerRadius = new CornerRadius(sharp ? 1 : 4),
        };
        pill.SetResourceReference(Border.BackgroundProperty, sharp ? "Border" : "BgField");
        bar.Child = pill;
        Grid.SetRow(bar, 1);
        g.Children.Add(bar);

        if (id is "floating" or "gamer" or "editorial")
        {
            var inner = new Border
            {
                Margin = new Thickness(5, 3, 5, 4),
                CornerRadius = new CornerRadius(id == "gamer" ? 2 : 5),
                BorderThickness = new Thickness(1),
            };
            inner.SetResourceReference(Border.BackgroundProperty, "BgToolbar");
            inner.SetResourceReference(Border.BorderBrushProperty, id == "gamer" ? "Accent" : "Border");
            Grid.SetRow(inner, 2);
            g.Children.Add(inner);
        }
        return g;
    }

    private void ThemeFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string f })
        {
            _themeFilter = f;
            ApplyThemeFilter();
        }
    }

    private readonly List<(string Id, Border Card)> _clockCards = new();

    /// <summary>Saat tasarımlarını küçük örneklerle (tıklanınca seçilen kartlar) gösterir.</summary>
    private void BuildClockGallery()
    {
        ClockStyleGallery.Children.Clear();
        _clockCards.Clear();
        foreach (var (id, label) in StartPage.ClockStyles)
        {
            var card = new Border
            {
                Width = 112, Height = 86, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 10), Padding = new Thickness(6),
            };
            card.SetResourceReference(Border.BorderBrushProperty, "Border");
            card.SetResourceReference(Border.BackgroundProperty, "BgField");
            var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            FrameworkElement sample;
            if (id == "analog")
            {
                var c = new Canvas { Width = 40, Height = 40, HorizontalAlignment = HorizontalAlignment.Center };
                var ring = new System.Windows.Shapes.Ellipse { Width = 38, Height = 38, StrokeThickness = 1.4, Opacity = .5 };
                ring.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Fg");
                Canvas.SetLeft(ring, 1); Canvas.SetTop(ring, 1);
                var hour = new System.Windows.Shapes.Line { X1 = 20, Y1 = 22, X2 = 20, Y2 = 10, StrokeThickness = 2.4, StrokeStartLineCap = System.Windows.Media.PenLineCap.Round, StrokeEndLineCap = System.Windows.Media.PenLineCap.Round };
                hour.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Fg");
                var min = new System.Windows.Shapes.Line { X1 = 20, Y1 = 22, X2 = 29, Y2 = 15, StrokeThickness = 1.8, StrokeStartLineCap = System.Windows.Media.PenLineCap.Round, StrokeEndLineCap = System.Windows.Media.PenLineCap.Round };
                min.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Accent");
                c.Children.Add(ring); c.Children.Add(hour); c.Children.Add(min);
                sample = c;
            }
            else
            {
                var t = new TextBlock { Text = "12:34", FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
                t.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
                switch (id)
                {
                    case "thin": t.FontWeight = FontWeights.ExtraLight; break;
                    case "bold": t.FontWeight = FontWeights.Bold; break;
                    case "mono": t.FontFamily = new System.Windows.Media.FontFamily("Consolas"); t.FontWeight = FontWeights.Light; break;
                    case "neon":
                        t.FontWeight = FontWeights.Light;
                        t.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                        t.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 0, Opacity = .9, Color = ((System.Windows.Media.SolidColorBrush)Application.Current.Resources["Accent"]).Color };
                        break;
                    case "date": t.FontWeight = FontWeights.ExtraLight; break;
                }
                sample = t;
            }
            panel.Children.Add(sample);
            if (id == "date")
            {
                var d = new TextBlock { Text = Loc.T("Cumartesi 17 Aralık"), FontSize = 9, HorizontalAlignment = HorizontalAlignment.Center, Opacity = .75 };
                d.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
                panel.Children.Add(d);
            }
            var lbl = new TextBlock { Text = Loc.T(label), FontSize = 11.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "FgMuted");
            panel.Children.Add(lbl);
            card.Child = panel;

            var tpl = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            var btn = new Button { Padding = new Thickness(0), BorderThickness = new Thickness(0), Background = System.Windows.Media.Brushes.Transparent, Template = tpl, Content = card };
            System.Windows.Automation.AutomationProperties.SetName(btn, Loc.T(label));
            var chosen = id;
            btn.Click += (_, _) =>
            {
                StartCustomize.Apply(_prefs, "clock", chosen); _prefs.Save();
                RefreshFromPrefs(); Changed?.Invoke();
            };
            _clockCards.Add((id, card));
            ClockStyleGallery.Children.Add(btn);
        }
        UpdateClockGallery();
    }

    private void UpdateClockGallery()
    {
        foreach (var (id, card) in _clockCards)
        {
            var on = id == _prefs.StartClockStyle;
            card.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "Border");
            card.SetResourceReference(Border.BackgroundProperty, on ? "BgSelected" : "BgField");
            card.BorderThickness = new Thickness(on ? 2 : 1);
        }
    }

    private const int FewThemes = 12;
    private bool _allThemes;

    private void ThemeMore_Click(object sender, RoutedEventArgs e) { _allThemes = !_allThemes; ApplyThemeFilter(); }

    private void ApplyThemeFilter()
    {
        foreach (var btn in new[] { ThemeFilterAll, ThemeFilterDark, ThemeFilterLight })
        {
            var on = (string?)btn.Tag == _themeFilter;
            btn.SetResourceReference(Control.BorderBrushProperty, on ? "Accent" : "Border");
            btn.SetResourceReference(Control.BackgroundProperty, on ? "BgSelected" : "BgField");
        }
        foreach (var (id, light, btn, _) in _themeCards)
        {
            btn.Visibility = _themeFilter switch
            {
                "dark" => id == "system" || !light ? Visibility.Visible : Visibility.Collapsed,
                "light" => id == "system" || light ? Visibility.Visible : Visibility.Collapsed,
                _ => Visibility.Visible,
            };
        }
        // Önce iki sıra: seçili tema ve en çok kullanılanlar. Gerisi istenince açılır.
        var shown = _themeCards.Where(c => c.Btn.Visibility == Visibility.Visible).ToList();
        ThemeMoreBtn.Visibility = shown.Count > FewThemes ? Visibility.Visible : Visibility.Collapsed;
        ThemeMoreBtn.Content = _allThemes ? Loc.T("Daha az göster") : Loc.Fmt("Bütün temaları göster ({0})", shown.Count);
        if (_allThemes || shown.Count <= FewThemes) return;
        var few = shown.Where(c => c.Id == _prefs.ThemeName).Concat(shown).Take(FewThemes + 1).Select(c => c.Id).Distinct().Take(FewThemes).ToHashSet();
        foreach (var card in shown.Where(c => !few.Contains(c.Id))) card.Btn.Visibility = Visibility.Collapsed;
    }

    private void BuildThemeGallery()
    {
        ThemeGallery.Children.Clear();
        _themeCards.Clear();
        foreach (var theme in ThemeManager.Themes)
        {
            var pal = theme.Id is "system" or "custom" ? ThemeManager.PaletteFor(theme.Id) : theme.Palette;
            var outer = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                Margin = new Thickness(5),
            };
            outer.SetResourceReference(Border.BackgroundProperty, "BgField");
            outer.SetResourceReference(Border.BorderBrushProperty, "Border");

            var body = new StackPanel();
            var swatch = new Border
            {
                Height = 44,
                CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(1),
                BorderBrush = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(pal.Border, pal.Border)),
                Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(pal.Frame, pal.Frame)),
                ClipToBounds = true,
                Margin = new Thickness(0, 0, 0, 6),
            };

            var sg = new Grid();
            if (theme.Id == "system")
            {
                sg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                sg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var dSide = new Border { Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse("#17181C", "#17181C")) };
                var lSide = new Border { Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse("#E6E9EE", "#E6E9EE")) };
                Grid.SetColumn(lSide, 1);
                sg.Children.Add(dSide);
                sg.Children.Add(lSide);
            }
            var bar = new Border
            {
                Height = 14,
                VerticalAlignment = VerticalAlignment.Top,
                Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(pal.Toolbar, pal.Toolbar)),
            };
            var dots = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0) };
            dots.Children.Add(new Border
            {
                Width = 12, Height = 5, CornerRadius = new CornerRadius(2.5),
                Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(theme.DefaultAccent, "#7C9CFF")),
            });
            dots.Children.Add(new Border
            {
                Width = 34, Height = 5, CornerRadius = new CornerRadius(2.5), Margin = new Thickness(4, 0, 0, 0),
                Background = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(pal.Field, pal.Field)),
            });
            bar.Child = dots;
            sg.Children.Add(bar);
            sg.Children.Add(new TextBlock
            {
                Text = "Aa", FontSize = 11, FontWeight = FontWeights.SemiBold,
                Foreground = new System.Windows.Media.SolidColorBrush(ThemeManager.Parse(pal.Fg, pal.Fg)),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 7, 4),
            });
            swatch.Child = sg;
            body.Children.Add(swatch);

            var lbl = new TextBlock { Text = Loc.T(theme.Label), FontSize = 12, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            body.Children.Add(lbl);
            outer.Child = body;

            var tpl = new ControlTemplate(typeof(Button));
            tpl.VisualTree = new FrameworkElementFactory(typeof(ContentPresenter));
            var btn = new Button
            {
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                Template = tpl,
                Content = outer,
            };
            System.Windows.Automation.AutomationProperties.SetName(btn, Loc.T(theme.Label));
            var chosen = theme;
            btn.Click += (_, _) =>
            {
                _prefs.ThemeName = chosen.Id;
                if (chosen.Id != "custom") _prefs.AccentColor = chosen.DefaultAccent;
                _prefs.Save();
                RefreshFromPrefs();
                Changed?.Invoke();
            };
            _themeCards.Add((theme.Id, pal.Light, btn, outer));
            ThemeGallery.Children.Add(btn);
        }
    }

    private void ExportTheme_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = Loc.T("Görünümü kaydet"),
            Filter = "Vetra Tema (*.vetratheme;*.json)|*.vetratheme;*.json",
            FileName = "vetra-tema.vetratheme",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            File.WriteAllText(dlg.FileName, ThemeManager.ExportThemeJson(_prefs));
            ThemeIoStatus.Foreground = (System.Windows.Media.Brush)FindResource("FgMuted");
            ThemeIoStatus.Text = Loc.T("Görünüm kaydedildi.");
            ThemeIoStatus.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ThemeIoStatus.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            ThemeIoStatus.Text = ex.Message;
            ThemeIoStatus.Visibility = Visibility.Visible;
        }
    }

    private void ImportTheme_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Görünüm dosyası aç"),
            Filter = "Vetra Tema (*.vetratheme;*.json)|*.vetratheme;*.json",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var info = new FileInfo(dlg.FileName);
            if (info.Length > 65_536 || !ThemeManager.TryImportThemeJson(File.ReadAllText(dlg.FileName), _prefs))
            {
                ThemeIoStatus.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
                ThemeIoStatus.Text = Loc.T("Bu dosya bir Vetra görünümü değil.");
                ThemeIoStatus.Visibility = Visibility.Visible;
                return;
            }
            _prefs.Save();
            RefreshFromPrefs();
            Changed?.Invoke();
            ThemeIoStatus.Foreground = (System.Windows.Media.Brush)FindResource("FgMuted");
            ThemeIoStatus.Text = Loc.T("Görünüm uygulandı.");
            ThemeIoStatus.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ThemeIoStatus.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            ThemeIoStatus.Text = ex.Message;
            ThemeIoStatus.Visibility = Visibility.Visible;
        }
    }

    private void ResetAppearance_Click(object sender, RoutedEventArgs e)
    {
        var def = new Prefs();
        _prefs.ThemeName = def.ThemeName;
        _prefs.AccentColor = def.AccentColor;
        _prefs.UiStyle = def.UiStyle;
        _prefs.TabShape = def.TabShape;
        _prefs.AddressBarStyle = def.AddressBarStyle;
        _prefs.UiDensity = def.UiDensity;
        _prefs.ContentFrame = def.ContentFrame;
        _prefs.UiFont = def.UiFont;
        _prefs.VerticalTabs = def.VerticalTabs;
        _prefs.VerticalTabsCompact = def.VerticalTabsCompact;
        _prefs.ShowBookmarksBar = def.ShowBookmarksBar;
        _prefs.Animations = def.Animations;
        _prefs.StartBackground = def.StartBackground;
        _prefs.StartBackgroundColor = def.StartBackgroundColor;
        _prefs.StartGradientStyle = def.StartGradientStyle;
        _prefs.StartShowClock = def.StartShowClock;
        _prefs.StartBgDim = def.StartBgDim;
        _prefs.StartBgBlur = def.StartBgBlur;
        _prefs.Save();
        RefreshFromPrefs();
        Changed?.Invoke();
        ThemeIoStatus.Foreground = (System.Windows.Media.Brush)FindResource("FgMuted");
        ThemeIoStatus.Text = Loc.T("Görünüm ilk hâline döndü.");
        ThemeIoStatus.Visibility = Visibility.Visible;
    }

    private void BuildAccentSwatches()
    {
        AccentSwatches(AccentPanel);
    }

    private void AccentSwatches(Panel host)
    {
        foreach (var (name, hex) in ThemeManager.Accents)
        {
            var color = ThemeManager.Parse(hex, hex);
            var swatch = new Button
            {
                Width = 30, Height = 30, Margin = new Thickness(0, 0, 4, 6), Padding = new Thickness(0), ToolTip = Loc.T(name),
                Background = new System.Windows.Media.SolidColorBrush(color), BorderThickness = new Thickness(0),
                Template = SwatchTemplate(),
            };
            System.Windows.Automation.AutomationProperties.SetName(swatch, Loc.T("Vetra'nın rengi") + ": " + Loc.T(name));
            var chosen = hex;
            swatch.Click += (_, _) => { StartCustomize.Apply(_prefs, "accent", chosen); _prefs.Save(); RefreshFromPrefs(); Changed?.Invoke(); };
            _refreshers.Add(() =>
            {
                // Kullanılan rengin çevresinde halka
                var on = hex.Equals(_prefs.AccentColor, StringComparison.OrdinalIgnoreCase) && !(host != AccentPanel && _prefs.StartAutoAccent && _prefs.StartBackground is ("image" or "wallpaper"));
                if (on) swatch.SetResourceReference(BorderBrushProperty, "Fg"); else swatch.BorderBrush = System.Windows.Media.Brushes.Transparent;
                System.Windows.Automation.AutomationProperties.SetItemStatus(swatch, on ? Loc.T("Seçili") : "");
            });
            host.Children.Add(swatch);
        }
    }

    private static ControlTemplate SwatchTemplate()
    {
        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(15));
        border.SetValue(Border.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        border.SetValue(Border.BorderBrushProperty, new System.Windows.TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        var dot = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
        dot.SetValue(System.Windows.Shapes.Shape.FillProperty, new System.Windows.TemplateBindingExtension(Control.BackgroundProperty));
        dot.SetValue(MarginProperty, new Thickness(2));
        border.AppendChild(dot);
        template.VisualTree = border;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(OpacityProperty, 0.8));
        template.Triggers.Add(hover);
        return template;
    }

    /// <summary>#RRGGBB kutusu: Enter ya da odak kaybında geçerliyse kaydedilir, değilse eski değere döner.</summary>
    private void BindHex(TextBox box, Func<string> get, Action<string> set)
    {
        _refreshers.Add(() => box.Text = get());
        void Commit()
        {
            if (_refreshing) return;
            var text = box.Text.Trim();
            if (!text.StartsWith('#') && text.Length == 6) text = "#" + text;
            if (!ThemeManager.IsValidHex(text)) { box.Text = get(); return; }
            text = text.ToUpperInvariant();
            if (text == get()) return;
            set(text);
            box.Text = text;
            _prefs.Save();
            Changed?.Invoke();
        }
        box.LostKeyboardFocus += (_, _) => Commit();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
    }

    private async void AccentCustom_Click(object sender, RoutedEventArgs e)
        => await ColorPicker.ShowAsync(Window.GetWindow(this)!, AccentCustomBtn, _prefs.AccentColor, hex =>
        {
            _prefs.AccentColor = hex; _prefs.Save(); RefreshFromPrefs(); Changed?.Invoke();
        });

    private async Task PickCustomAsync(Button anchor, string current, Action<string> set)
        => await ColorPicker.ShowAsync(Window.GetWindow(this)!, anchor, current, hex =>
        {
            set(hex); _prefs.ThemeName = "custom"; _prefs.Save();
            BuildThemeGallery(); RefreshFromPrefs(); Changed?.Invoke();
        });

    private async void CustomBg_Click(object sender, RoutedEventArgs e) => await PickCustomAsync(CustomBgBtn, _prefs.CustomBg, h => _prefs.CustomBg = h);
    private async void CustomSurface_Click(object sender, RoutedEventArgs e) => await PickCustomAsync(CustomSurfaceBtn, _prefs.CustomSurface, h => _prefs.CustomSurface = h);
    private async void CustomText_Click(object sender, RoutedEventArgs e) => await PickCustomAsync(CustomTextBtn, _prefs.CustomText, h => _prefs.CustomText = h);

    private void CustomApply_Click(object sender, RoutedEventArgs e)
    {
        _prefs.ThemeName = "custom"; _prefs.Save(); BuildThemeGallery(); RefreshFromPrefs(); Changed?.Invoke();
    }

    private async void StartColor_Click(object sender, RoutedEventArgs e)
        => await ColorPicker.ShowAsync(Window.GetWindow(this)!, StartColorBtn, _prefs.StartBackgroundColor, hex =>
        {
            _prefs.StartBackgroundColor = hex; _prefs.StartBackground = "solid"; _prefs.Save(); RefreshFromPrefs(); Changed?.Invoke();
        });

    private void RefreshShortcuts()
    {
        ShortcutList.Items.Clear();
        foreach (var s in _prefs.StartShortcuts) ShortcutList.Items.Add($"{s.Title}  —  {s.Url}");
        var any = ShortcutList.Items.Count > 0;
        ShortcutsEmpty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        ShortcutList.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        RemoveShortcutBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private void AddShortcut_Click(object sender, RoutedEventArgs e)
    {
        if (SiteDialog.Ask(Window.GetWindow(this)) is not { } site) return;
        _prefs.StartShortcuts.Add(site);
        _prefs.Save();
        RefreshShortcuts();
        Changed?.Invoke();
        _ = SiteIcons.FetchAsync(site.Url, userInitiated: true).ContinueWith(t => { if (t.Result) Dispatcher.BeginInvoke(() => Changed?.Invoke()); });
    }

    private void RemoveShortcut_Click(object sender, RoutedEventArgs e)
    {
        var index = ShortcutList.SelectedIndex;
        if (index < 0 || index >= _prefs.StartShortcuts.Count) return;
        _prefs.StartShortcuts.RemoveAt(index);
        _prefs.Save();
        RefreshShortcuts();
        Changed?.Invoke();
    }

    private void PickPhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = Loc.T("Ana sayfa arka planı için fotoğraf seçin"),
            Filter = "Resimler (*.jpg;*.jpeg;*.png;*.bmp;*.webp)|*.jpg;*.jpeg;*.png;*.bmp;*.webp",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            SaveBackground(dialog.FileName);
            _prefs.StartBackground = "image";
            _prefs.Save();
            RefreshFromPrefs();
            Changed?.Invoke();
        }
        catch (Exception ex)
        {
            Msg.Show(Window.GetWindow(this), "Fotoğraf kullanılamadı: " + ex.Message, "Vetra", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Ana sayfadaki "Özelleştir" panelinden seçilen fotoğraf; resim okunamazsa false.</summary>
    internal static bool SaveStartPhoto(string file) { try { SaveBackground(file); return true; } catch { return false; } }

    /// <summary>Fotoğrafı en çok 1920 piksel genişliğe küçültüp JPEG olarak veri klasörüne yazar (ana sayfa küçük ve hızlı açılsın).</summary>
    private static void SaveBackground(string source)
    {
        var image = new System.Windows.Media.Imaging.BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(source);
        image.DecodePixelWidth = 1920;
        image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();

        byte[] bytes = Array.Empty<byte>();
        foreach (var quality in new[] { 84, 70, 55 })
        {
            var encoder = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            bytes = stream.ToArray();
            if (bytes.Length <= 1_300_000) break;
        }
        Directory.CreateDirectory(AppData.Folder);
        File.WriteAllBytes(StartPage.BackgroundImagePath, bytes);
    }

    private void ClearPhoto_Click(object sender, RoutedEventArgs e)
    {
        try { File.Delete(StartPage.BackgroundImagePath); } catch { }
        if (_prefs.StartBackground == "image") _prefs.StartBackground = "gradient";
        _prefs.Save();
        RefreshFromPrefs();
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ Şifreler

    private void RefreshVaultState()
    {
        var vault = AppState.Vault;
        VaultStateRow.Description = !vault.Exists ? Loc.T("Henüz kurulmadı.")
            : vault.IsUnlocked ? Loc.Fmt("{0} hesap kayıtlı. Kilit açık.", vault.Entries.Count)
            : Loc.T("Kilitli.");
        OpenVaultBtn.Content = Loc.T(!vault.Exists ? "Başla" : "Şifreleri aç");
        HelloToggleBtn.Content = Loc.T(QuickUnlock.IsEnrolled ? "Kapat" : "Etkinleştir");
        HelloRow.Visibility = vault.Exists ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void HelloToggle_Click(object sender, RoutedEventArgs e)
    {
        if (QuickUnlock.IsEnrolled)
        {
            if (!AppState.Vault.HasPassword)
            {
                Msg.Show(Window.GetWindow(this), "Bunu kapatırsanız şifrelerinize giremezsiniz, çünkü ana parolanız yok. Önce Şifreler sayfasındaki Seçenekler'den ana parola ekleyin.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            QuickUnlock.Disable(); RefreshVaultState(); return;
        }
        if (!AppState.Vault.IsUnlocked)
        {
            Msg.Show(Window.GetWindow(this), "Önce ana parolanızla şifrelerin kilidini açın, sonra bu ayarı yeniden deneyin.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        HelloToggleBtn.IsEnabled = false;
        var ok = await QuickUnlock.EnrollAsync(AppState.Vault);
        HelloToggleBtn.IsEnabled = true;
        if (!ok) Msg.Show(Window.GetWindow(this), "Windows ile açma etkinleştirilemedi" + (QuickUnlock.LastError.Length > 0 ? ": " + QuickUnlock.LastError : "") + ".", "Vetra", MessageBoxButton.OK, MessageBoxImage.Warning);
        RefreshVaultState();
    }

    private void OpenVault_Click(object sender, RoutedEventArgs e)
    {
        _openVault();
        RefreshVaultState();
    }

    private void RefreshNeverList()
    {
        NeverList.Items.Clear();
        foreach (var origin in _prefs.NeverSavePasswordOrigins) NeverList.Items.Add(origin);
        var any = NeverList.Items.Count > 0;
        NeverEmpty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        NeverList.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        RemoveNeverBtn.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RemoveNever_Click(object sender, RoutedEventArgs e)
    {
        if (NeverList.SelectedItem is not string origin) return;
        _prefs.NeverSavePasswordOrigins.Remove(origin);
        _prefs.Save();
        RefreshNeverList();
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        _prefs.Profile.FullName = ProfFullName.Text.Trim();
        _prefs.Profile.Email = ProfEmail.Text.Trim();
        _prefs.Profile.Phone = ProfPhone.Text.Trim();
        _prefs.Profile.Address = ProfAddress.Text.Trim();
        _prefs.Profile.City = ProfCity.Text.Trim();
        _prefs.Profile.PostalCode = ProfPostal.Text.Trim();
        _prefs.Profile.Country = ProfCountry.Text.Trim();
        _prefs.Save();
        ProfileStatus.Text = Loc.T("Kaydedildi.");
    }

    private void ClearProfile_Click(object sender, RoutedEventArgs e)
    {
        _prefs.Profile = new AutofillProfile();
        _prefs.Save();
        ProfFullName.Clear(); ProfEmail.Clear(); ProfPhone.Clear();
        ProfAddress.Clear(); ProfCity.Clear(); ProfPostal.Clear(); ProfCountry.Clear();
        ProfileStatus.Text = Loc.T("Temizlendi.");
    }

    private void PickSyncFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("Eşitleme klasörünü seçin") };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        _prefs.SyncFolder = dialog.FolderName;
        _prefs.Save();
        SyncDeletes.Enabled = true;
        SyncFolderBox.Text = _prefs.SyncFolder;
        SyncStatus.Text = "";
    }

    private void SyncNow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SyncStatus.Foreground = (System.Windows.Media.Brush)FindResource("FgMuted");
            SyncStatus.Text = FolderSync.SyncNow(AppState.Vault, AppState.Bookmarks, _prefs.SyncFolder);
            RefreshVaultState();
        }
        catch (Exception ex)
        {
            SyncStatus.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            SyncStatus.Text = ex.Message;
        }
    }

    // ------------------------------------------------------------------ Hakkında: klasör, sıfırlama

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppData.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppData.Folder}\"") { UseShellExecute = true });
        }
        catch
        {
            // Dosya gezgini açılamazsa yapacak bir şey yok; yol zaten ekranda yazıyor.
        }
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        var answer = Msg.Show(Window.GetWindow(this),
            Loc.T("Tüm ayarlar varsayılan değerlere dönecek. Geçmişiniz, yer imleriniz ve verileriniz silinmez.\n\nDevam edilsin mi?"),
            Loc.T("Ayarları sıfırla"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        _prefs.CopyFrom(new Prefs());
        _prefs.Save();
        RefreshFromPrefs();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.Escape) return;
        if (Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true }) return; // önce açık listeyi kapat
        CloseRequested?.Invoke();
        e.Handled = true;
    }

    private void AddSleepExclude_Click(object sender, RoutedEventArgs e) => TryAddSleepExclude();

    private void SleepExcludeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { TryAddSleepExclude(); e.Handled = true; }
    }

    private void TryAddSleepExclude()
    {
        if (!_prefs.SetSleepExcludedFor(SleepExcludeBox.Text, true)) return;
        SleepExcludeBox.Clear();
        _prefs.Save();
        RefreshSleepExcludeList();
        Changed?.Invoke();
    }

    private void RefreshSleepExcludeList()
    {
        SleepExcludeList.Children.Clear();
        if (_prefs.SleepExcludedHosts.Count == 0)
        {
            SleepExcludeList.Visibility = Visibility.Collapsed;
            return;
        }
        SleepExcludeList.Visibility = Visibility.Visible;
        var bg = (System.Windows.Media.Brush)FindResource("BgRaised");
        var border = (System.Windows.Media.Brush)FindResource("Border");
        var fg = (System.Windows.Media.Brush)FindResource("Fg");
        foreach (var host in _prefs.SleepExcludedHosts.ToList())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new TextBlock
            {
                Text = host,
                Foreground = fg,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            });
            var del = new Button
            {
                Style = (Style)FindResource("IconButton"),
                Width = 20,
                Height = 20,
                ToolTip = Loc.T("Kaldır"),
                Content = new System.Windows.Shapes.Path
                {
                    Style = (Style)FindResource("Icon"),
                    Data = (System.Windows.Media.Geometry)FindResource("IconClose"),
                    Width = 9,
                    Height = 9,
                },
            };
            var h = host;
            del.Click += (_, _) =>
            {
                _prefs.SetSleepExcludedFor(h, false);
                _prefs.Save();
                RefreshSleepExcludeList();
                Changed?.Invoke();
            };
            row.Children.Add(del);
            SleepExcludeList.Children.Add(new Border
            {
                Background = bg,
                BorderBrush = border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 3, 5, 3),
                Margin = new Thickness(0, 0, 6, 6),
                Child = row,
            });
        }
    }
}
