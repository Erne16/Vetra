using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vetra;

public partial class PrivacyPanel : UserControl
{
    private readonly Prefs _prefs;
    private readonly string? _host;
    private readonly FilterEngine _engine;
    private readonly bool _siteJsWasDisabled;

    public PrivacyPanel(Prefs prefs, string? host, FilterEngine engine, int tabBlocked, int sessionBlocked,
                         IReadOnlyList<KeyValuePair<string, int>> topBlocked)
    {
        InitializeComponent();
        _prefs = prefs;
        _host = host;
        _engine = engine;

        AdsBox.IsChecked = prefs.BlockAds;
        HttpsBox.IsChecked = prefs.UpgradeToHttps;
        ParamsBox.IsChecked = prefs.StripTrackingParams;
        StrictBox.IsChecked = prefs.StrictTrackingPrevention;
        FpBox.IsChecked = prefs.BlockFingerprinting;

        if (host is null)
        {
            HostLine.Text = Loc.T("Açık bir site yok");
            SiteRow.IsEnabled = false;
            SiteJsRow.IsEnabled = false;
            SitePopupRow.IsEnabled = false;
            CookiesBtn.IsEnabled = false;
        }
        else
        {
            HostLine.Text = host;
            SiteRow.Title = Loc.Fmt("Bu sitede korumayı kapat ({0})", Prefs.SiteScope(host));
            _siteJsWasDisabled = prefs.IsJsDisabledFor(host);
            SiteBox.IsChecked = prefs.IsDisabledFor(host);
            ShowSiteNote();
            SiteBox.Checked += SiteBox_Changed;
            SiteBox.Unchecked += SiteBox_Changed;
            SiteJsBox.IsChecked = _siteJsWasDisabled;
            SitePopupBox.IsChecked = prefs.IsPopupAllowedFor(host);
        }

        TabCount.Text = tabBlocked.ToString("N0");
        SessionCount.Text = sessionBlocked.ToString("N0");
        SilentBox.IsChecked = prefs.SilentMode;
        SilentBox.Checked += SilentBox_Changed;
        SilentBox.Unchecked += SilentBox_Changed;
        ShowUpdates();
        // Panel kapalıyken de süren denetim, yeniden açılınca kaldığı yerden görünür.
        Loaded += (_, _) => { UpdateCenter.Changed += ShowUpdates; ShowUpdates(); };
        Unloaded += (_, _) => UpdateCenter.Changed -= ShowUpdates;
        TopList.Text = topBlocked.Count == 0
            ? Loc.T("Bu oturumda henüz engellenen bir şey yok.")
            : string.Join("\n", topBlocked.Select(kv => $"{kv.Key}  ·  {kv.Value}"));
    }

    /// <summary>Reklam engelleme, sıkı izleme koruması ya da sitenin JavaScript ayarı değişti: sayfanın yenilenmesi gerekir.</summary>
    public bool NeedsReload { get; private set; }
    /// <summary>"Bu sitede korumayı kapat" anahtarı değişti ve kaydedildi.</summary>
    public event Action? SiteSwitched;
    public event Action? OpenCookiesRequested;
    /// <summary>Sessizlik modu değişti ve kaydedildi (açık Ayarlar sekmesi de göstersin).</summary>
    public event Action? SilenceSwitched;
    /// <summary>Bulunan yeni Vetra sürümü indirilsin.</summary>
    public event Action? GetVetraRequested;
    /// <summary>Daha fazla izin isteyen uzantının izinleri gösterilsin.</summary>
    public event Action? ExtensionRequested;

    private void Cookies_Click(object sender, RoutedEventArgs e) => OpenCookiesRequested?.Invoke();

    private void SiteBox_Changed(object sender, RoutedEventArgs e)
    {
        _prefs.SetDisabledFor(_host!, SiteBox.IsChecked == true);
        _prefs.Save();
        ShowSiteNote();
        SiteSwitched?.Invoke();
    }

    private void ShowSiteNote() => SiteRow.Description = SiteBox.IsChecked == true
        ? Loc.T("Kalkan bu sitede tamamen kapalı. Site yine de uyarı gösteriyorsa bunu kendi verilerinde saklıyor olabilir: aşağıdaki Çerezler ve depolama düğmesinden silin.")
        : Loc.T("Bir site bozuk görünüyorsa korumayı yalnızca o site için kapatabilirsiniz.");

    // ------------------------------------------------------------------ Güncellemeler

    private void ShowUpdates()
    {
        UpdateBtn.IsEnabled = !UpdateCenter.Busy;
        UpdateBtn.Content = Loc.T(UpdateCenter.Busy ? "Güncelleniyor…" : "Şimdi güncelle");
        VetraRow.Description = UpdateCenter.VetraText;
        GetVetraBtn.Visibility = UpdateCenter.NewVersion is not null && UpdateState.Phase == UpdatePhase.None ? Visibility.Visible : Visibility.Collapsed;
        ListsRow.Description = UpdateCenter.ListsText;
        ExtensionsPart.Visibility = _prefs.Extensions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ExtensionsRow.Description = UpdateCenter.ExtensionsText;
        ExtensionBtn.Visibility = UpdateCenter.AsksForMore.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DrmPart.Visibility = _prefs.DrmEnabled ? Visibility.Visible : Visibility.Collapsed;
        DrmRow.Description = UpdateCenter.DrmText;
        Stats.Text = Loc.Fmt("Etkin kural sayısı: {0:N0} (ağ) + {1:N0} (kozmetik)", _engine.RuleCount, AppState.Cosmetic.RuleCount);
    }

    private void Update_Click(object sender, RoutedEventArgs e) => _ = UpdateCenter.CheckAllAsync();
    private void GetVetra_Click(object sender, RoutedEventArgs e) => GetVetraRequested?.Invoke();
    private void Extension_Click(object sender, RoutedEventArgs e) => ExtensionRequested?.Invoke();

    private void SilentBox_Changed(object sender, RoutedEventArgs e)
    {
        _prefs.SilentMode = SilentBox.IsChecked == true;
        _prefs.Save();
        AppState.ApplySilence();
        SilenceSwitched?.Invoke();
    }

    /// <summary>Panel kapanınca seçimler ayarlara yazılır.</summary>
    public void Commit()
    {
        var fp = FpBox.IsChecked == true;
        NeedsReload = _prefs.BlockAds != (AdsBox.IsChecked == true)
            || _prefs.StrictTrackingPrevention != (StrictBox.IsChecked == true)
            || _prefs.BlockFingerprinting != fp;
        _prefs.BlockAds = AdsBox.IsChecked == true;
        _prefs.UpgradeToHttps = HttpsBox.IsChecked == true;
        _prefs.StripTrackingParams = ParamsBox.IsChecked == true;
        _prefs.StrictTrackingPrevention = StrictBox.IsChecked == true;
        _prefs.BlockFingerprinting = fp;

        if (_host is not null)
        {
            var jsDisabled = SiteJsBox.IsChecked == true;
            _prefs.SetJsDisabledFor(_host, jsDisabled);
            _prefs.SetPopupAllowedFor(_host, SitePopupBox.IsChecked == true);
            NeedsReload |= jsDisabled != _siteJsWasDisabled;
        }
        _prefs.Save();
    }
}
