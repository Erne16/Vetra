namespace Vetra;

/// <summary>İlk açılışta (hiç geçmişi/yer imi olmayan yeni kurulumda) tek seferlik tanıtım (bkz. <see cref="WelcomeTour"/>).</summary>
public partial class MainWindow
{
    private static bool _welcomeOpen;

    /// <summary>Karşılama gösterildiyse true. Eski kullanıcılar (geçmişi ya da yer imi olanlar) bunu görmez.</summary>
    private bool MaybeShowWelcome()
    {
        if (_prefs.FirstRunDone) return false;
        if (_welcomeOpen) return true; // tanıtım başka pencerede açık
        if (_history.Items.Count > 0 || _bookmarks.Items.Count > 0) { AppState.AnswerSilence(null); return false; }
        _welcomeOpen = true;
        Dispatcher.BeginInvoke(ShowWelcome, System.Windows.Threading.DispatcherPriority.Background);
        return true;
    }

    /// <param name="move">Şifreler sayfası açılınca başka tarayıcıdan taşıma rehberi de başlasın.</param>
    private void OpenPasswords(bool move)
    {
        OpenVaultTab();
        if (move && _tabs.FirstOrDefault(t => t.InternalKey == "sifreler")?.Page is VaultPage page) page.StartMove();
    }

    private void ShowWelcome()
    {
        var tour = new WelcomeTour(this, _prefs, OpenPasswords, ImportBrowserBookmarks);
        tour.Closed += (_, _) =>
        {
            _welcomeOpen = false;
            // Soru yanıtlanmadan tanıtım kapatıldı: Vetra her zamanki gibi çalışır. Vetra'nın kendisi kapanıyorsa bir sonraki açılışta yeniden sorulur.
            if (AppState.AskingSilence && !_windowLeaving) AppState.AnswerSilence(null);
        };
        tour.Show();
    }
}
