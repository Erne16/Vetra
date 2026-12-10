using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vetra;

public partial class SettingsWindow : Window
{
    private readonly Prefs _prefs;
    private readonly Func<Task> _clearAllNow;
    private readonly List<string> _exceptions;

    public SettingsWindow(Prefs prefs, Func<Task> clearAllNow)
    {
        InitializeComponent();
        _prefs = prefs;
        _clearAllNow = clearAllNow;
        _exceptions = new List<string>(prefs.DisabledHosts);

        foreach (var e in SearchEngines.All) SearchCombo.Items.Add(e.Name);
        SearchCombo.SelectedIndex = Math.Max(0, Array.FindIndex(SearchEngines.All, e => e.Key == prefs.SearchEngine));
        CustomBox.Text = prefs.CustomSearchTemplate;
        UpdateCustomState();

        AdsBox.IsChecked = prefs.BlockAds;
        CosmeticBox.IsChecked = prefs.HideAdPlaceholders;
        HttpsBox.IsChecked = prefs.UpgradeToHttps;
        ParamsBox.IsChecked = prefs.StripTrackingParams;
        StrictBox.IsChecked = prefs.StrictTrackingPrevention;
        ClearCookiesBox.IsChecked = prefs.ClearCookiesOnExit;
        ClearCacheBox.IsChecked = prefs.ClearCacheOnExit;
        ClearHistoryBox.IsChecked = prefs.ClearHistoryOnExit;
        RefreshExceptions();

        Transparency.Text =
            "Bu tarayıcı kendi başına hiçbir yere bağlanmaz: telemetri, hesap ve analiz yok.\n\n" +
            "Yalnızca sizin yaptığınız şeylerde bağlantı kurulur:\n" +
            "• Gezdiğiniz siteler.\n" +
            "• Seçtiğiniz arama motoru, bir şey aradığınızda (sorgunuzu o motor görür).\n" +
            "• easylist.to: yalnızca \"Listeleri güncelle\" düğmesine bastığınızda.\n\n" +
            "Web motoru olarak Microsoft Edge WebView2 kullanılır. Güvenlik güncellemelerini Microsoft getirir; " +
            "motorun kendi tanılama ve güncelleme bağlantıları olabilir ve bunları bu uygulama kapatamaz.\n\n" +
            "DNS-over-HTTPS bu sürümde yok: WebView2 bunu uygulamadan ayarlamaya izin vermiyor.\n\n" +
            "Verileriniz şurada durur: " + AppData.Folder;
    }

    private void SearchCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCustomState();

    private void UpdateCustomState()
    {
        var custom = SearchCombo.SelectedIndex >= 0 && SearchEngines.All[SearchCombo.SelectedIndex].Key == "custom";
        CustomBox.IsEnabled = custom;
        CustomHint.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
        CustomBox.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshExceptions()
    {
        ExceptionList.Items.Clear();
        foreach (var h in _exceptions) ExceptionList.Items.Add(h);
    }

    private void RemoveException_Click(object sender, RoutedEventArgs e)
    {
        if (ExceptionList.SelectedItem is string host)
        {
            _exceptions.Remove(host);
            RefreshExceptions();
        }
    }

    private async void ClearNow_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this,
            "Çerezler, site verileri, önbellek ve gezinti geçmişi silinecek. Bu işlem geri alınamaz.\n\nDevam edilsin mi?",
            "Verileri temizle", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;

        ClearNowBtn.IsEnabled = false;
        ClearStatus.Text = "Temizleniyor…";
        try
        {
            await _clearAllNow();
            ClearStatus.Text = "Temizlendi.";
        }
        catch (Exception ex)
        {
            ClearStatus.Text = "Temizleme başarısız: " + ex.Message;
        }
        finally
        {
            ClearNowBtn.IsEnabled = true;
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var key = SearchEngines.All[Math.Max(0, SearchCombo.SelectedIndex)].Key;
        if (key == "custom" && !SearchEngines.IsValidCustom(CustomBox.Text.Trim()))
        {
            MessageBox.Show(this,
                "Özel arama adresi geçersiz. http:// veya https:// ile başlamalı ve {0} içermeli.",
                "Ayarlar", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _prefs.SearchEngine = key;
        _prefs.CustomSearchTemplate = CustomBox.Text.Trim();
        _prefs.BlockAds = AdsBox.IsChecked == true;
        _prefs.HideAdPlaceholders = CosmeticBox.IsChecked == true;
        _prefs.UpgradeToHttps = HttpsBox.IsChecked == true;
        _prefs.StripTrackingParams = ParamsBox.IsChecked == true;
        _prefs.StrictTrackingPrevention = StrictBox.IsChecked == true;
        _prefs.ClearCookiesOnExit = ClearCookiesBox.IsChecked == true;
        _prefs.ClearCacheOnExit = ClearCacheBox.IsChecked == true;
        _prefs.ClearHistoryOnExit = ClearHistoryBox.IsChecked == true;
        _prefs.DisabledHosts = new List<string>(_exceptions);
        _prefs.Save();

        DialogResult = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
    }
}
