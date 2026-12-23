using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vetra;

public partial class PrivacyPanel : UserControl
{
    private readonly Prefs _prefs;
    private readonly string? _host;
    private readonly FilterEngine _engine;
    private readonly bool _siteWasDisabled;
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
            SiteRow.Title = Loc.Fmt("Bu sitede korumayı kapat ({0})", host);
            _siteWasDisabled = prefs.IsDisabledFor(host);
            _siteJsWasDisabled = prefs.IsJsDisabledFor(host);
            SiteBox.IsChecked = _siteWasDisabled;
            SiteJsBox.IsChecked = _siteJsWasDisabled;
            SitePopupBox.IsChecked = prefs.IsPopupAllowedFor(host);
        }

        TabCount.Text = tabBlocked.ToString("N0");
        SessionCount.Text = sessionBlocked.ToString("N0");
        Stats.Text = Loc.Fmt("Etkin kural sayısı: {0:N0} (ağ) + {1:N0} (kozmetik)", engine.RuleCount, AppState.Cosmetic.RuleCount);
        TopList.Text = topBlocked.Count == 0
            ? Loc.T("Bu oturumda henüz engellenen bir şey yok.")
            : string.Join("\n", topBlocked.Select(kv => $"{kv.Key}  ·  {kv.Value}"));
    }

    /// <summary>Site istisnası değiştiyse sayfanın yeniden yüklenmesi gerekir.</summary>
    public bool SiteSettingChanged { get; private set; }
    /// <summary>Reklam engelleme ya da sıkı izleme koruması değişti: sayfanın yenilenmesi gerekir.</summary>
    public bool GlobalChanged { get; private set; }
    public event Action? OpenCookiesRequested;

    private void Cookies_Click(object sender, RoutedEventArgs e) => OpenCookiesRequested?.Invoke();

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        UpdateBtn.IsEnabled = false;
        Status.Text = Loc.T("İndiriliyor…");
        try
        {
            Status.Text = await ListUpdater.UpdateAsync(_engine, AppState.Cosmetic);
        }
        catch (Exception ex)
        {
            Status.Text = "Güncelleme başarısız: " + ex.Message;
        }
        finally
        {
            UpdateBtn.IsEnabled = true;
        }
    }

    /// <summary>Panel kapanınca seçimler ayarlara yazılır.</summary>
    public void Commit()
    {
        var fp = FpBox.IsChecked == true;
        GlobalChanged = _prefs.BlockAds != (AdsBox.IsChecked == true)
            || _prefs.StrictTrackingPrevention != (StrictBox.IsChecked == true)
            || _prefs.BlockFingerprinting != fp;
        _prefs.BlockAds = AdsBox.IsChecked == true;
        _prefs.UpgradeToHttps = HttpsBox.IsChecked == true;
        _prefs.StripTrackingParams = ParamsBox.IsChecked == true;
        _prefs.StrictTrackingPrevention = StrictBox.IsChecked == true;
        _prefs.BlockFingerprinting = fp;

        if (_host is not null)
        {
            var disabled = SiteBox.IsChecked == true;
            var jsDisabled = SiteJsBox.IsChecked == true;
            _prefs.SetDisabledFor(_host, disabled);
            _prefs.SetJsDisabledFor(_host, jsDisabled);
            _prefs.SetPopupAllowedFor(_host, SitePopupBox.IsChecked == true);
            SiteSettingChanged = disabled != _siteWasDisabled || jsDisabled != _siteJsWasDisabled;
        }
        _prefs.Save();
    }
}
