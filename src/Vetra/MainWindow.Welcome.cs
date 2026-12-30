namespace Vetra;

/// <summary>İlk açılışta (hiç geçmişi/yer imi olmayan yeni kurulumda) tek seferlik tanıtım (bkz. <see cref="WelcomeTour"/>).</summary>
public partial class MainWindow
{
    /// <summary>Karşılama gösterildiyse true. Eski kullanıcılar (geçmişi ya da yer imi olanlar) bunu görmez.</summary>
    private bool MaybeShowWelcome()
    {
        if (_prefs.FirstRunDone) return false;
        _prefs.FirstRunDone = true;
        try { _prefs.Save(); } catch { }
        if (_history.Items.Count > 0 || _bookmarks.Items.Count > 0) return false;
        Dispatcher.BeginInvoke(ShowWelcome, System.Windows.Threading.DispatcherPriority.Background);
        return true;
    }

    /// <param name="move">Şifreler sayfası açılınca başka tarayıcıdan taşıma rehberi de başlasın.</param>
    private void OpenPasswords(bool move)
    {
        OpenVaultTab();
        if (move && _tabs.FirstOrDefault(t => t.InternalKey == "sifreler")?.Page is VaultPage page) page.StartMove();
    }

    private void ShowWelcome() => new WelcomeTour(this, _prefs, OpenPasswords, ImportBrowserBookmarks).Show();
}
