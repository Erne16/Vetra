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

        if (host is null)
        {
            SiteBox.Content = Loc.T("Bu sitede korumayı kapat");
            SiteBox.IsEnabled = false;
        }
        else
        {
            SiteBox.Content = Loc.Fmt("Bu sitede korumayı kapat ({0})", host);
            _siteWasDisabled = prefs.IsDisabledFor(host);
            SiteBox.IsChecked = _siteWasDisabled;
        }

        Stats.Text = Loc.Fmt("Bu sekmede engellenen: {0}   •   Bu oturumda engellenen: {1}\n", tabBlocked, sessionBlocked) +
                     Loc.Fmt("Etkin kural sayısı: {0:N0} (ağ) + {1:N0} (kozmetik)", engine.RuleCount, AppState.Cosmetic.RuleCount);
        TopList.Text = topBlocked.Count == 0
            ? "Bu oturumda henüz engellenen bir şey yok."
            : "En çok engellenen alanlar:\n" + string.Join("\n", topBlocked.Select(kv => $"  {kv.Key}  ({kv.Value})"));
    }

    /// <summary>Site istisnası değiştiyse sayfanın yeniden yüklenmesi gerekir.</summary>
    public bool SiteSettingChanged { get; private set; }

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
        _prefs.BlockAds = AdsBox.IsChecked == true;
        _prefs.UpgradeToHttps = HttpsBox.IsChecked == true;
        _prefs.StripTrackingParams = ParamsBox.IsChecked == true;
        _prefs.StrictTrackingPrevention = StrictBox.IsChecked == true;

        if (_host is not null)
        {
            var disabled = SiteBox.IsChecked == true;
            _prefs.SetDisabledFor(_host, disabled);
            SiteSettingChanged = disabled != _siteWasDisabled;
        }
        _prefs.Save();
    }
}
