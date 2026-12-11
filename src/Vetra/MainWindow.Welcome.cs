using System.Windows;
using System.Windows.Controls;

namespace Vetra;

/// <summary>İlk açılışta (hiç geçmişi/yer imi olmayan yeni kurulumda) tek seferlik karşılama: arama motoru, yer imi alma, şifre kasası.</summary>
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

    private void ShowWelcome()
    {
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        var win = new Window
        {
            Title = Loc.T("Vetra'ya hoş geldiniz"), Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        var p = new StackPanel { Margin = new Thickness(26) };
        p.Children.Add(new TextBlock { Text = Loc.T("Vetra'ya hoş geldiniz"), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        p.Children.Add(new TextBlock { Text = Loc.T("Gizlilik odaklı, açık kaynaklı tarayıcı"), Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 18) });

        p.Children.Add(new TextBlock { Text = Loc.T("Arama motoru"), Foreground = Res("FgMuted") });
        var engines = SearchEngines.All.Where(e => e.Key != "custom").ToArray();
        var combo = new ComboBox { Margin = new Thickness(0, 6, 0, 16), ItemsSource = engines.Select(e => e.Name).ToArray(), SelectedIndex = Math.Max(0, Array.FindIndex(engines, e => e.Key == _prefs.SearchEngine)) };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex < 0) return;
            _prefs.SearchEngine = engines[combo.SelectedIndex].Key;
            try { _prefs.Save(); } catch { }
        };
        p.Children.Add(combo);

        Button B(string text, Action a)
        {
            var b = new Button { Content = Loc.T(text), Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 0, 8), HorizontalContentAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => a();
            return b;
        }
        p.Children.Add(B("Chrome / Edge / Brave'den yer imlerini al…", ImportBrowserBookmarks));
        p.Children.Add(B("Şifre kasası kur (Windows PIN ile)", () => { win.Close(); _ = ShowVaultAsync(); }));
        var done = new Button { Content = Loc.T("Başla"), Padding = new Thickness(26, 9, 26, 9), Margin = new Thickness(0, 12, 0, 0), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Left };
        done.Click += (_, _) => win.Close();
        p.Children.Add(done);
        win.Content = p;
        win.Show();
    }
}
