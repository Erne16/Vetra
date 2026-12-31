using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Vetra;

/// <summary>
/// İlk açılış tanıtımı: altı kısa adım. Mutlak Sessizlik Modu'nu sorar; şifrelerin nasıl durduğunu, Windows PIN'i ile ana parolanın farkını ve yedek parolanın neden gerektiğini anlatır; başka tarayıcıdaki şifreleri taşımayı önerir.
/// Ayarlar > Vetra hakkında ve Şifreler > Seçenekler'den yeniden açılabilir.
/// </summary>
public sealed class WelcomeTour : Window
{
    public const int PasswordStep = 3;
    private const int SilenceStep = 1, AskPasswordsStep = 2, MoveStep = 4, LastStep = 5;

    private readonly Prefs _prefs;
    private readonly Action? _import;
    private readonly Action<bool> _openPasswords;
    private bool _move = BrowserImporter.DetectProfiles().Count > 0; // başka tarayıcı kullanan kişi büyük olasılıkla taşımak ister
    private readonly ContentControl _body = new() { Focusable = false };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back = new() { Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _next = new() { Padding = new Thickness(22, 9, 22, 9), IsDefault = true };
    private int _step;
    private bool? _silent; // null: ilk açılışta henüz seçilmedi
    private bool _listsOnce = true;
    private bool _noPasswords; // kişi başka bir şifre uygulaması kullanıyor: şifreyle ilgili adımlar atlanır
    private bool? _hasPin;

    /// <param name="openPasswords">Şifreler sayfasını açar; true ise taşıma rehberi de başlar.</param>
    /// <param name="import">Başka tarayıcıdan yer imi alma; tanıtım yeniden açıldığında verilmezse düğmesi çıkmaz.</param>
    public WelcomeTour(Window? owner, Prefs prefs, Action<bool> openPasswords, Action? import = null, int step = 0)
    {
        _prefs = prefs; _openPasswords = openPasswords; _import = import; _step = step;
        _noPasswords = !prefs.UsePasswords && step != PasswordStep;
        _silent = AppState.AskingSilence ? null : prefs.SilentMode;
        Owner = owner;
        Title = Loc.T("Vetra'ya hoş geldiniz");
        Width = 540; Height = 560;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Style = (Style)Application.Current.FindResource("AppWindow");

        _back.Content = Loc.T("Geri");
        _back.Click += (_, _) => Go(Steps[Math.Max(0, Array.IndexOf(Steps, _step) - 1)]);
        _next.Click += (_, _) =>
        {
            if (_step == SilenceStep) SaveSilence();
            if (_step == AskPasswordsStep && _prefs.UsePasswords == _noPasswords) MainWindow.SetUsePasswords(!_noPasswords);
            if (_step < LastStep) { Go(Steps[Array.IndexOf(Steps, _step) + 1]); return; }
            Close();
            if (!_noPasswords) _openPasswords(_move);
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(_back); buttons.Children.Add(_next);
        var footer = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons); footer.Children.Add(_dots);

        var root = new DockPanel { Margin = new Thickness(32, 28, 32, 24) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _body, Focusable = false });
        Content = root;

        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { Close(); e.Handled = true; } };
        Activated += async (_, _) => await RefreshPinAsync(); // Windows Ayarları'nda PIN kurup geri dönen kişi sonucu hemen görsün
        Go(step);
        _ = RefreshPinAsync();
    }

    private int[] Steps => _noPasswords ? new[] { 0, SilenceStep, AskPasswordsStep, LastStep } : new[] { 0, SilenceStep, AskPasswordsStep, PasswordStep, MoveStep, LastStep };

    private async Task RefreshPinAsync()
    {
        var has = await HelloUnlock.IsAvailableAsync();
        if (has == _hasPin) return;
        _hasPin = has;
        if (_step == PasswordStep) Go(_step);
    }

    private void Go(int step)
    {
        _step = Math.Clamp(step, 0, LastStep);
        _body.Content = _step switch { 0 => Hello(), SilenceStep => Silence(), AskPasswordsStep => Passwords(), PasswordStep => TwoWays(), MoveStep => Move(), _ => Ready() };
        _back.Visibility = _step > 0 ? Visibility.Visible : Visibility.Collapsed;
        _next.IsEnabled = _step != SilenceStep || _silent is not null;
        ShowDots();
        _next.Content = Loc.T(_step < LastStep ? "Devam" : _noPasswords ? "Başla" : AppState.Vault.Exists ? (_move ? "Şifrelerimi taşı" : "Şifrelerimi aç") : _move ? "Şifrelerimi kur ve taşı" : "Şifrelerimi kur");
    }

    private void ShowDots()
    {
        var steps = Steps;
        _dots.Children.Clear();
        foreach (var s in steps)
            _dots.Children.Add(new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 7, 0), Fill = Res(s == _step ? "Accent" : "BgPressed") });
        System.Windows.Automation.AutomationProperties.SetName(_dots, Loc.Fmt("{0}. adım, toplam {1}", Array.IndexOf(steps, _step) + 1, steps.Length));
    }

    // ------------------------------------------------------------------ Adımlar

    private UIElement Hello()
    {
        var p = Page(null, "Vetra'ya hoş geldiniz", "Reklamları ve sizi izleyenleri engelleyen, verilerinizi bilgisayarınızda tutan bir tarayıcı.");
        p.Children.Insert(0, new Image { Source = ThemeManager.LogoImage(((SolidColorBrush)Res("BgFrame")).Color), Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 16) });
        p.Children.Add(Label("Aramalarınız nerede yapılsın?"));
        var engines = SearchEngines.All.Where(e => e.Key != "custom").ToArray();
        var combo = new ComboBox { Margin = new Thickness(0, 6, 0, 20), ItemsSource = engines.Select(e => e.Name).ToArray(), SelectedIndex = Math.Max(0, Array.FindIndex(engines, e => e.Key == _prefs.SearchEngine)) };
        System.Windows.Automation.AutomationProperties.SetName(combo, Loc.T("Arama motoru"));
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex < 0) return;
            _prefs.SearchEngine = engines[combo.SelectedIndex].Key;
            try { _prefs.Save(); } catch { }
        };
        p.Children.Add(combo);
        if (_import is { } import)
        {
            p.Children.Add(Label("Başka bir tarayıcıdan mı geliyorsunuz?"));
            var b = new Button { Content = Loc.T("Yer imlerimi ve geçmişimi al…"), Padding = new Thickness(16, 9, 16, 9), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => import();
            p.Children.Add(b);
            p.Children.Add(new TextBlock { Text = Loc.T("Şifrelerinizi sonraki adımlarda taşıyabilirsiniz."), FontSize = 12.5, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        }
        return p;
    }

    private UIElement Silence()
    {
        var p = Page("IconShield", "Mutlak sessizlik modu ister misiniz?", "Açıkken Vetra, siz istemeden internete bağlanmaz. Gezdiğiniz siteler etkilenmez.");
        var once = new CheckBox { Content = Loc.T("Reklam ve güvenlik listelerini şimdi bir kez indir"), IsChecked = _listsOnce, FontSize = 14, Foreground = Res("Fg"), Margin = new Thickness(2, 16, 0, 0) };
        once.Checked += (_, _) => _listsOnce = true; // Click değil: ekran okuyucu onu üretmez
        once.Unchecked += (_, _) => _listsOnce = false;
        void ShowOnce() => once.Visibility = AppState.AskingSilence && _silent == true ? Visibility.Visible : Visibility.Collapsed;
        RadioButton Choice(bool silent, string title, string text)
        {
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap });
            texts.Children.Add(new TextBlock { Text = Loc.T(text), FontSize = 12.5, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            var r = new RadioButton { Style = (Style)FindResource("ChoiceCard"), GroupName = "Sessizlik", Content = texts, IsChecked = _silent == silent, Margin = new Thickness(0, 0, 0, 10) };
            System.Windows.Automation.AutomationProperties.SetName(r, Loc.T(title));
            r.Checked += (_, _) => { _silent = silent; _next.IsEnabled = true; ShowOnce(); };
            return r;
        }
        p.Children.Add(Choice(false, "Hayır, kendiliğinden güncellensin", "Vetra, uzantılar ve reklam ile tuzak site listeleri arkada yenilenir."));
        p.Children.Add(Choice(true, "Evet, sessiz olsun", "Güncellemeleri siz yaparsınız: kalkana basın, “Şimdi güncelle” deyin. Uzun süre yapmazsanız yeni reklamlar ve tuzak siteler geçebilir."));
        p.Children.Add(new TextBlock { Text = Loc.T("Sonra kalkandan değiştirebilirsiniz."), FontSize = 12.5, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 2, 0, 0) });
        p.Children.Add(once);
        ShowOnce();
        return p;
    }

    private void SaveSilence()
    {
        if (_silent is not { } silent || (!AppState.AskingSilence && silent == _prefs.SilentMode)) return;
        var first = AppState.AskingSilence;
        AppState.AnswerSilence(silent);
        if (first && silent && _listsOnce) _ = UpdateCenter.UpdateListsOnceAsync();
    }

    private UIElement Passwords()
    {
        var p = Page("IconKey", "Şifrelerinizi Vetra hatırlasın", "Her site için ayrı şifre kullanın, ezberlemeyin.");
        p.Children.Add(Rows(
            ("IconPlus", "Siz giriş yapınca sorar", "“Bu şifre kaydedilsin mi?” der. Kaydet derseniz saklar."),
            ("IconEdit", "Sonra sizin yerinize yazar", "Giriş kutusuna tıklayınca hesabınız listede çıkar, seçmeniz yeter."),
            ("IconLock", "Kilitli durur", "Şifreleriniz yalnızca bu bilgisayardadır, internete gönderilmez.")));
        var no = new CheckBox { Content = Loc.T("Vetra'nın şifrelerini kullanmak istemiyorum"), IsChecked = _noPasswords, FontSize = 14, Foreground = Res("Fg"), Margin = new Thickness(0, 18, 0, 0) };
        no.Checked += (_, _) => { _noPasswords = true; ShowDots(); };
        no.Unchecked += (_, _) => { _noPasswords = false; ShowDots(); };
        p.Children.Add(no);
        p.Children.Add(new TextBlock { Text = Loc.T("Bitwarden gibi başka bir uygulamanız varsa işaretleyin, ikisi karışmaz. Sonra Ayarlar'dan açabilirsiniz."), FontSize = 12.5, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        return p;
    }

    private UIElement TwoWays()
    {
        var p = Page("IconLock", "Kilidi açmanın iki yolu", "İkisini birlikte kullanmanızı öneririz.");
        p.Children.Add(Rows(
            ("IconUser", "Windows PIN'i: her gün", "Bilgisayarınızı açarken yazdığınız kısa kod. Yalnızca bu bilgisayarda işe yarar."),
            ("IconKey", "Ana parola: yedek", "Sizin belirlediğiniz uzun bir parola. PIN'inizi sıfırlarsanız ya da bilgisayar değiştirirseniz şifrelerinize bununla girersiniz.")));
        p.Children.Add(Note("Ana parolanız yoksa ve PIN'inizi sıfırlarsanız şifreleriniz geri gelmez. Ana parolayı kâğıda yazıp güvenli bir yere koyun."));
        if (_hasPin is false)
        {
            p.Children.Add(Label("Bu bilgisayarda Windows PIN'i kurulu değil.", new Thickness(0, 16, 0, 0)));
            var b = new Button { Content = Loc.T("Windows'ta PIN kur"), Padding = new Thickness(16, 9, 16, 9), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => OpenPinSettings();
            p.Children.Add(b);
        }
        return p;
    }

    private UIElement Move()
    {
        var p = Page("IconDownload", "Eski şifrelerinizi de getirin", "Brave, Chrome, Edge ya da Firefox'ta kayıtlı şifreleriniz varsa Vetra'ya taşıyabilirsiniz.");
        p.Children.Add(Rows(
            ("IconGlobe", "Siz kaydedersiniz", "Öbür tarayıcı şifrelerinizi bir dosyaya yazar. Nereye basacağınızı Vetra adım adım gösterir."),
            ("IconKey", "Vetra alır", "Dosyayı seçersiniz, şifreleriniz kilitli olarak saklanır."),
            ("IconTrash", "Dosyayı silersiniz", "İçinde şifreler açıkça okunduğu için Vetra işi bitince silmeyi önerir.")));
        var want = new CheckBox { Content = Loc.T("Kurulumdan sonra şifrelerimi taşı"), IsChecked = _move, FontSize = 14, Foreground = Res("Fg"), Margin = new Thickness(0, 18, 0, 0) };
        want.Checked += (_, _) => _move = true;
        want.Unchecked += (_, _) => _move = false;
        p.Children.Add(want);
        return p;
    }

    private UIElement Ready()
    {
        if (_noPasswords) return Page("IconShield", "Hepsi bu kadar", "Vetra şifrelerinize karışmaz. Fikriniz değişirse Ayarlar > Şifreler ve doldurma'dan açabilirsiniz.");
        var exists = AppState.Vault.Exists;
        var p = Page("IconShield", "Hepsi bu kadar", exists ? (_move ? "Şifreleriniz zaten kurulu. Şimdi eski şifrelerinizi taşıyabilirsiniz." : "Şifreleriniz zaten kurulu. Yedek parolanız yoksa Şifreler sayfasında ekleyebilirsiniz.")
                                                           : _move ? "Önce Vetra'nın kilidini kurarsınız, sonra eski şifrelerinizi taşırsınız. Birkaç dakika sürer. Sonra yapmak isterseniz sağ üstteki anahtar simgesine basın."
                                                           : "İsterseniz şifrelerinizi şimdi kurun, bir dakika sürer. Sonra kurmak isterseniz sağ üstteki anahtar simgesine basın.");
        var later = new Button { Style = (Style)FindResource("TextButton"), Content = Loc.T(exists ? "Kapat" : "Sonra kurarım"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-10, 4, 0, 0) };
        later.Click += (_, _) => Close();
        p.Children.Add(later);
        return p;
    }

    /// <summary>Windows Ayarları'nın "Oturum açma seçenekleri" sayfası; PIN'i kullanıcı orada kendisi belirler.</summary>
    public static void OpenPinSettings()
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:signinoptions") { UseShellExecute = true }); } catch { }
    }

    // ------------------------------------------------------------------ Parçalar

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private static Path Glyph(string key, double size, string brush) => new()
    {
        Data = (Geometry)Application.Current.FindResource(key), Fill = Res(brush), Width = size, Height = size, Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
    };

    private static StackPanel Page(string? icon, string title, string text)
    {
        var p = new StackPanel();
        if (icon is not null) { var i = Glyph(icon, 32, "Accent"); i.Margin = new Thickness(0, 0, 0, 16); p.Children.Add(i); }
        p.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap });
        p.Children.Add(new TextBlock { Text = Loc.T(text), FontSize = 14, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 20) });
        return p;
    }

    private static TextBlock Label(string text, Thickness? margin = null) => new() { Text = Loc.T(text), FontSize = 14, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap, Margin = margin ?? default };

    private static Border Rows(params (string Icon, string Title, string Text)[] rows)
    {
        var list = new StackPanel();
        foreach (var (icon, title, text) in rows)
        {
            if (list.Children.Count > 0) list.Children.Add(new Border { Style = (Style)Application.Current.FindResource("CardSeparator") });
            var row = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            var glyph = Glyph(icon, 18, "Accent"); glyph.Margin = new Thickness(0, 1, 16, 0);
            row.Children.Add(glyph);
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap });
            texts.Children.Add(new TextBlock { Text = Loc.T(text), FontSize = 12.5, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            row.Children.Add(texts);
            list.Children.Add(row);
        }
        return new Border { Style = (Style)Application.Current.FindResource("Card"), Child = list };
    }

    private static DockPanel Note(string text)
    {
        var row = new DockPanel { Margin = new Thickness(18, 14, 18, 0) };
        var glyph = Glyph("IconWarning", 16, "Warn"); glyph.Margin = new Thickness(0, 1, 14, 0);
        row.Children.Add(glyph);
        row.Children.Add(new TextBlock { Text = Loc.T(text), FontSize = 12.5, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap });
        return row;
    }
}
