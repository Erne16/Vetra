using System.Windows;
using System.Windows.Input;

namespace Vetra;

public partial class PrivacyWindow : Window
{
    private readonly Prefs _prefs;
    private readonly string? _host;
    private readonly FilterEngine _engine;
    private readonly bool _siteWasDisabled;

    public PrivacyWindow(Prefs prefs, string? host, FilterEngine engine, int tabBlocked, int sessionBlocked,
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
            SiteBox.Content = "Bu sitede korumayı kapat";
            SiteBox.IsEnabled = false;
        }
        else
        {
            SiteBox.Content = $"Bu sitede korumayı kapat ({host})";
            _siteWasDisabled = prefs.IsDisabledFor(host);
            SiteBox.IsChecked = _siteWasDisabled;
        }

        Stats.Text = $"Bu sekmede engellenen: {tabBlocked}   •   Bu oturumda engellenen: {sessionBlocked}\n" +
                     $"Etkin kural sayısı: {engine.RuleCount:N0} (ağ) + {AppState.Cosmetic.RuleCount:N0} (kozmetik)";
        TopList.Text = topBlocked.Count == 0
            ? "Bu oturumda henüz engellenen bir şey yok."
            : "En çok engellenen alanlar:\n" + string.Join("\n", topBlocked.Select(kv => $"  {kv.Key}  ({kv.Value})"));
    }

    /// <summary>Site istisnası değiştiyse sayfanın yeniden yüklenmesi gerekir.</summary>
    public bool SiteSettingChanged { get; private set; }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        UpdateBtn.IsEnabled = false;
        Status.Text = "İndiriliyor…";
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

    private void Window_Closed(object? sender, EventArgs e)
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

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
    }
}
