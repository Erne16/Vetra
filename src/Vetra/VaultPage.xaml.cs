using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Vetra;

/// <summary>Listede gösterilen kayıt: şifre varsayılan olarak noktalıdır, "Göster" ile açılır.</summary>
public sealed class VaultRow : INotifyPropertyChanged
{
    private bool _revealed;
    private string _warning = "";

    public VaultRow(VaultEntry entry) => Entry = entry;

    public VaultEntry Entry { get; }
    public string Title => string.IsNullOrWhiteSpace(Entry.Title) ? (Uri.TryCreate(Entry.Origin, UriKind.Absolute, out var u) ? u.Authority : Entry.Origin) : Entry.Title;
    public string Origin => Entry.Origin;
    public Visibility TotpVisibility => Totp.Parse(Entry.TotpSecret) is null ? Visibility.Collapsed : Visibility.Visible;
    public string Username => Entry.Username;
    public string UsernameDisplay => Entry.Username.Length > 0 ? Entry.Username : Loc.T("(kullanıcı adı yok)");
    public System.Windows.Media.ImageSource? SiteImage => AppState.VaultIcons.ImageFor(Entry.Origin);
    public Visibility SiteImageVisibility => SiteImage is null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>Açık şifrede l, I ve 1 ayırt edilsin; noktalarda sayfanın kendi yazı tipi.</summary>
    public System.Windows.Media.FontFamily PasswordFont => new(_revealed ? "Consolas" : "Segoe UI Variable Text, Segoe UI");

    private static readonly System.Windows.Media.Brush[] Palette = new[] { "#4C8BF5", "#7C6BFF", "#3FB97C", "#E08B3C", "#E05A6D", "#38A3C7" }
        .Select(h => { var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(h)); b.Freeze(); return (System.Windows.Media.Brush)b; }).ToArray();
    private string Seed => Uri.TryCreate(Entry.Origin, UriKind.Absolute, out var u) ? (u.Host.StartsWith("www.") ? u.Host[4..] : u.Host) : Title;
    public string Initial => Title.Length > 0 ? char.ToUpper(Title[0], System.Globalization.CultureInfo.GetCultureInfo(Loc.IsEnglish ? "en-US" : "tr-TR")).ToString() : "?";
    public System.Windows.Media.Brush AvatarBrush
    {
        get { var h = 17; foreach (var ch in Seed) h = unchecked(h * 31 + ch); return Palette[(int)((uint)h % (uint)Palette.Length)]; }
    }
    public string PasswordDisplay => _revealed ? Entry.Password : "••••••••••"; // gerçek uzunluğu belli etmesin

    public string Warning
    {
        get => _warning;
        set { _warning = value; Raise(nameof(Warning)); }
    }
    /// <summary>Uyarının altında yazan, ne yapılması gerektiği.</summary>
    public string Advice { get; init; } = "";
    public Visibility WarningVisibility => _warning.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string SiteName => Uri.TryCreate(Entry.Origin, UriKind.Absolute, out var u) ? (u.Authority.StartsWith("www.") ? u.Authority[4..] : u.Authority) : Entry.Origin;
    public string Notes => Entry.Notes;
    public Visibility NotesVisibility => string.IsNullOrWhiteSpace(Entry.Notes) ? Visibility.Collapsed : Visibility.Visible;
    public string ModifiedText => Loc.Fmt("Son değişiklik: {0}", Entry.Modified.ToLocalTime().ToString("d MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo(Loc.IsEnglish ? "en-US" : "tr-TR")));

    public bool Revealed
    {
        get => _revealed;
        set { _revealed = value; Raise(nameof(Revealed)); Raise(nameof(PasswordDisplay)); Raise(nameof(PasswordFont)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public void IconChanged() { Raise(nameof(SiteImage)); Raise(nameof(SiteImageVisibility)); }
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Şifre yöneticisi: kasa oluşturma, kilit açma ve kayıtları yönetme.</summary>
public partial class VaultPage : UserControl
{
    private static readonly string[] StrengthLabels = { "Çok zayıf", "Zayıf", "Orta", "İyi", "Güçlü" };

    private readonly PasswordVault _vault = AppState.Vault;
    private readonly ObservableCollection<VaultRow> _rows = new();
    private bool _busy;
    private bool _autoWindowsTried;
    private readonly System.Windows.Threading.DispatcherTimer _codeTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    public VaultPage()
    {
        InitializeComponent();
        Items.ItemsSource = _rows;
        _vault.Locked += OnVaultLocked;
        _codeTimer.Tick += (_, _) => ShowCode();
        Loaded += (_, _) => MoveIfReady(); // tanıtımdan gelindiyse sayfa ekrana gelince
        ShowState();
    }

    private void Window_Closed(object? sender, RoutedEventArgs e)
    {
        _vault.Locked -= OnVaultLocked;
        _codeTimer.Stop();
    }

    private void OnVaultLocked() => Dispatcher.BeginInvoke(() =>
    {
        _rows.Clear();
        ShowState();
    });

    // ------------------------------------------------------------------ Hangi ekran

    private void ShowState()
    {
        CreatePanel.Visibility = Visibility.Collapsed;
        UnlockPanel.Visibility = Visibility.Collapsed;
        ManagerPanel.Visibility = Visibility.Collapsed;
        ChangePanel.Visibility = Visibility.Collapsed;
        _codeTimer.Stop();

        if (!_vault.Exists)
        {
            CreatePanel.Visibility = Visibility.Visible;
            _ = ShowPinStateAsync();
        }
        else if (!_vault.IsUnlocked)
        {
            UnlockPanel.Visibility = Visibility.Visible;
            var hasPassword = _vault.HasPassword;
            var windows = QuickUnlock.IsEnrolled;
            HelloBtn.Visibility = windows ? Visibility.Visible : Visibility.Collapsed;
            HelloBtn.Margin = new Thickness(hasPassword ? 10 : 0, 0, 0, 0);
            UnlockBtn.Style = (Style)FindResource(windows ? typeof(Button) : "PrimaryButton"); // pencerede tek ana düğme olsun
            UnlockPass.Visibility = UnlockBtn.Visibility = hasPassword ? Visibility.Visible : Visibility.Collapsed;
            UnlockHint.Text = Loc.T(!hasPassword && windows ? "Açmak için bilgisayarınızın Windows PIN'ini kullanın."
                : !hasPassword ? "Şifreleriniz yalnızca Windows PIN'iyle açılıyor, ama bu bilgisayarda PIN kaydı bulunamadı."
                : windows ? "Windows PIN'inizle ya da ana parolanızla açın." : "Ana parolanızla açın.");
            if (windows && !hasPassword && !_autoWindowsTried)
            {
                _autoWindowsTried = true;
                Dispatcher.BeginInvoke(() => Hello_Click(this, new RoutedEventArgs()), System.Windows.Threading.DispatcherPriority.Background);
            }
            UnlockPass.Clear();
            Dispatcher.BeginInvoke(() => UnlockPass.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
        else
        {
            ManagerPanel.Visibility = Visibility.Visible;
            Reload();
            if (_moveWanted) MoveIfReady(); else _ = OfferPinAsync();
            Dispatcher.BeginInvoke(() => SearchBox.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    // ------------------------------------------------------------------ Kasa oluşturma

    private async Task ShowPinStateAsync()
        => NoPinPanel.Visibility = await HelloUnlock.IsAvailableAsync() ? Visibility.Collapsed : Visibility.Visible;

    private void PinSettings_Click(object sender, RoutedEventArgs e)
    {
        WelcomeTour.OpenPinSettings();
        // Windows Ayarları'ndan dönünce uyarı kendiliğinden kalksın.
        if (Window.GetWindow(this) is not { } window) return;
        void Back(object? s, EventArgs a) { window.Activated -= Back; if (!_vault.Exists) _ = ShowPinStateAsync(); }
        window.Activated += Back;
    }

    private void NewPass_Changed(object sender, RoutedEventArgs e)
        => NewStrength.Text = StrengthText(NewPass1.Password);

    private void NewPass_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Create_Click(sender, e); e.Handled = true; }
    }

    private static string StrengthText(string password)
        => password.Length == 0 ? "" : Loc.T("Güç: ") + Loc.T(StrengthLabels[PasswordTools.Strength(password)]) +
                                        (password.Length < 12 ? Loc.T(" (en az 12 karakter önerilir)") : "");

    private void UsePassword_Changed(object sender, RoutedEventArgs e)
    {
        PasswordFields.Visibility = UsePasswordBox.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CreateWinBtn.Visibility = UsePasswordBox.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
        if (UsePasswordBox.IsChecked == true) NewPass1.Focus();
    }

    /// <summary>Varsayılan: ana parolasız, yalnızca Windows PIN'iyle açılan kasa. Windows kaydı olmadan dosya yazılmaz.</summary>
    private async void CreateWin_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        CreateWinBtn.IsEnabled = false;
        try
        {
            _vault.BeginCreate();
            if (await QuickUnlock.EnrollAsync(_vault))
            {
                _vault.FinishCreate();
                AppState.TouchVault();
                _pinOffered = true; // az önce kuruldu
                ShowState();
                AskBackupPassword();
                return;
            }
            _vault.Lock(); // vazgeçildi: erişilemeyecek bir kasa oluşmasın
            ShowError(CreateWinError, "Windows doğrulaması yapılamadı" + (QuickUnlock.LastError.Length > 0 ? " (" + QuickUnlock.LastError + ")" : "") +
                Loc.T(". Tekrar deneyin ya da ana parola belirleyin."));
        }
        catch (Exception ex)
        {
            _vault.Lock();
            ShowError(CreateWinError, Loc.T("Kaydedilemedi: ") + ex.Message);
        }
        finally
        {
            _busy = false;
            CreateWinBtn.IsEnabled = true;
        }
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var p1 = NewPass1.Password;
        var p2 = NewPass2.Password;
        if (p1.Length < 8) { ShowError(CreateError, "Ana parola en az 8 karakter olmalı (12 ve üstünü öneririm)."); return; }
        if (p1 != p2) { ShowError(CreateError, "İki ana parola aynı değil."); return; }
        if (AckBox.IsChecked != true) { ShowError(CreateError, "Devam etmek için kutuyu işaretleyin."); return; }

        _busy = true;
        CreateBtn.IsEnabled = false;
        CreateBtn.Content = Loc.T("Oluşturuluyor…");
        try
        {
            await Task.Run(() => _vault.Create(p1)); // Argon2id yarım saniye kadar sürer: arayüzü dondurma
            NewPass1.Clear(); NewPass2.Clear(); AckBox.IsChecked = false;
            AppState.TouchVault();
            ShowState();
        }
        catch (Exception ex)
        {
            ShowError(CreateError, Loc.T("Kaydedilemedi: ") + ex.Message);
        }
        finally
        {
            _busy = false;
            CreateBtn.IsEnabled = true;
            CreateBtn.Content = Loc.T("Başla");
        }
    }

    // ------------------------------------------------------------------ Kilit açma

    private void UnlockPass_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Unlock_Click(sender, e); e.Handled = true; }
    }

    private async void Hello_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        HelloBtn.IsEnabled = false;
        try
        {
            if (await QuickUnlock.UnlockAsync(_vault)) { AppState.TouchVault(); ShowState(); }
            else ShowError(UnlockError, "Windows ile açılamadı" + (QuickUnlock.LastError.Length > 0 ? " (" + QuickUnlock.LastError + ")" : "") + ". Ana parolanızı yazabilirsiniz.");
        }
        finally
        {
            _busy = false;
            HelloBtn.IsEnabled = true;
        }
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var wait = AppState.UnlockRetryRemaining();
        if (wait > TimeSpan.Zero)
        {
            ShowError(UnlockError, Loc.Fmt("Çok fazla yanlış deneme. {0} saniye bekleyin.", Math.Ceiling(wait.TotalSeconds)));
            return;
        }

        var password = UnlockPass.Password;
        _busy = true;
        UnlockBtn.IsEnabled = false;
        try
        {
            var ok = await Task.Run(() => _vault.TryUnlock(password));
            if (ok)
            {
                AppState.ResetUnlockFailures();
                UnlockError.Visibility = Visibility.Collapsed;
                AppState.TouchVault();
                ShowState();
                return;
            }

            AppState.RecordUnlockFailure();
            ShowError(UnlockError, "Ana parola yanlış.");
            UnlockPass.Clear();
            UnlockPass.Focus();
        }
        finally
        {
            _busy = false;
            UnlockBtn.IsEnabled = true;
        }
    }

    private static void ShowError(TextBlock target, string message)
    {
        target.Text = Loc.T(message);
        target.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------------ Liste

    private void Reload()
    {
        var entries = _vault.Entries;
        var reused = PasswordTools.FindReused(entries);
        var query = SearchBox.Text.Trim();

        var keep = (Items.SelectedItem as VaultRow)?.Entry.Id ?? _select;
        _select = null;
        _rows.Clear();
        foreach (var entry in entries.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            if (query.Length > 0 &&
                !(entry.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                  entry.Origin.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                  entry.Username.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
                continue;

            var same = reused.Contains(entry.Id);
            var weak = !same && PasswordTools.Strength(entry.Password) < 2;
            _rows.Add(new VaultRow(entry)
            {
                Warning = same ? Loc.T("Bu şifreyi başka bir sitede de kullanıyorsunuz") : weak ? Loc.T("Bu şifre kolay tahmin edilir") : "",
                Advice = same ? Loc.T("Sitelerden biri çalınırsa diğer hesabınız da açılır. Bu sitede şifrenizi değiştirin.")
                       : weak ? Loc.T("Sitede şifrenizi daha uzun bir şifreyle değiştirin. Vetra yenisini sizin için üretebilir.") : "",
            });
        }

        var attention = entries.Count(x => reused.Contains(x.Id) || PasswordTools.Strength(x.Password) < 2);
        StatsText.Text = Loc.Fmt("{0} hesap", entries.Count);
        StatsText.ToolTip = ProtectionModeLabel();
        NoBackupBtn.Visibility = _vault.HasPassword ? Visibility.Collapsed : Visibility.Visible;
        ShowMissingIcons();
        HealthBtn.Visibility = attention > 0 ? Visibility.Visible : Visibility.Collapsed;
        HealthText.Text = Loc.Fmt("{0} şifreyi değiştirmeniz önerilir", attention);
        NoMatchText.Visibility = entries.Count > 0 && _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyTitle.Text = Loc.T(entries.Count == 0 ? "Henüz kayıtlı şifre yok" : "Soldan bir hesap seçin");
        EmptyText.Visibility = EmptyImportBtn.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Items.SelectedItem = _rows.FirstOrDefault(r => r.Entry.Id == keep) ?? _rows.FirstOrDefault();
        ShowDetail();
    }

    private string? _select; // yeni eklenen kayıt listede seçili gelsin

    /// <summary>Şifrelerin nasıl korunduğu, tek cümle.</summary>
    private string ProtectionModeLabel()
    {
        var windows = QuickUnlock.IsEnrolled;
        return Loc.T(_vault.HasPassword && windows ? "Windows PIN'iniz ve ana parolanızla korunuyor."
             : _vault.HasPassword ? "Ana parolanızla korunuyor."
             : HelloUnlock.IsEnrolled ? "Windows PIN'inizle korunuyor."
             : "Windows hesabınızla korunuyor. Ana parola eklerseniz daha güvenli olur.");
    }

    private VaultRow? Selected => Items.SelectedItem as VaultRow;

    private void Items_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        foreach (var old in e.RemovedItems.OfType<VaultRow>()) old.Revealed = false; // başka hesaba geçince açık kalmasın
        ShowDetail();
    }

    private void ShowDetail()
    {
        var row = Selected;
        DetailPanel.DataContext = row;
        DetailPanel.Visibility = row is null ? Visibility.Collapsed : Visibility.Visible;
        EmptyPanel.Visibility = row is null ? Visibility.Visible : Visibility.Collapsed;
        RevealBtn.Content = Loc.T(row?.Revealed == true ? "Gizle" : "Göster");
        CopyUserBtn.IsEnabled = row?.Username.Length > 0;
        DetailPanel.ScrollToTop();
        ShowCode();
    }

    /// <summary>Doğrulama kodu ekranda kendiliğinden yenilenir; kod kaydı olmayan hesapta saat çalışmaz.</summary>
    private void ShowCode()
    {
        if (Selected is not { } row || !_vault.IsUnlocked || Totp.Parse(row.Entry.TotpSecret) is not { } cfg) { _codeTimer.Stop(); return; }
        var now = DateTimeOffset.UtcNow;
        var code = Totp.Code(cfg, now);
        CodeText.Text = code[..(code.Length / 2)] + " " + code[(code.Length / 2)..];
        CodeLeft.Text = Loc.Fmt("{0} saniye sonra değişir", Totp.SecondsLeft(cfg, now));
        _codeTimer.Start();
    }

    private void Manager_SizeChanged(object sender, SizeChangedEventArgs e)
        => ListColumn.Width = new GridLength(Math.Clamp(e.NewSize.Width * 0.36, 230, 340));

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (_vault.IsUnlocked) Reload();
    }

    /// <summary>Düğmenin yazısı iki saniyeliğine "Kopyalandı" olur: işin yapıldığı düğmenin kendisinden anlaşılır.</summary>
    private static void Copied(Button button)
    {
        button.Content = Loc.T("Kopyalandı");
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) => { timer.Stop(); button.Content = Loc.T("Kopyala"); };
        timer.Start();
    }

    private void CopyUser_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (Selected is not { } row) return;
        try { Clipboard.SetText(row.Username); Copied(CopyUserBtn); } catch { /* pano başka uygulamada açık */ }
    }

    private void CopyPass_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (Selected is not { } row) return;
        SecretClipboard.Copy(row.Entry.Password);
        Copied(CopyPassBtn);
    }

    private void CopyCode_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (Selected is not { } row || Totp.Parse(row.Entry.TotpSecret) is not { } cfg) return;
        SecretClipboard.Copy(Totp.Code(cfg, DateTimeOffset.UtcNow));
        Copied(CopyCodeBtn);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (Selected is not { } row) return;
        row.Revealed = !row.Revealed;
        RevealBtn.Content = Loc.T(row.Revealed ? "Gizle" : "Göster");
    }

    private void OpenSite_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (Selected is { } row) OpenSite?.Invoke(row.Entry.Origin);
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (Selected is not { } row) return;
        var edited = EntryWindow.Edit(Window.GetWindow(this)!, row.Entry.Clone());
        if (edited is null) return;
        _vault.Update(edited);
        Reload();
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (Selected is not { } row) return;
        var answer = Msg.Show(Window.GetWindow(this),
            Loc.Fmt("“{0}” için kayıtlı şifre silinsin mi? Bu işlem geri alınamaz. Sitedeki hesabınız silinmez.", row.Title),
            Loc.T("Şifreyi sil"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        _vault.Remove(row.Entry.Id);
        Reload();
    }

    private void Health_Click(object sender, RoutedEventArgs e)
    {
        var entries = AppState.Vault.Entries;
        var report = PasswordHealth.Analyze(entries);
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);
        var win = new Window
        {
            Title = Loc.T("Şifrelerimi denetle"), Width = 560, Height = 640, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
        win.Content = scroll;

        root.Children.Add(new TextBlock { Text = Loc.T("Şifrelerimi denetle"), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        root.Children.Add(new TextBlock { Text = Loc.Fmt("{0} şifreye bakıldı. Şifreleriniz bilgisayarınızdan çıkmadı.", report.Total), Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 16) });

        string Name(VaultEntry e) => (e.Title.Length > 0 ? e.Title : e.Origin) + (e.Username.Length > 0 ? " (" + e.Username + ")" : "");
        void Section(string title, string empty, IEnumerable<string> lines, string key = "Fg")
        {
            var card = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("CardCornerRadius"), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12) };
            var inner = new StackPanel();
            inner.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Res(key) });
            var any = false;
            foreach (var line in lines) { any = true; inner.Children.Add(new TextBlock { Text = line, Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap }); }
            if (!any) inner.Children.Add(new TextBlock { Text = empty, Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 0) });
            card.Child = inner;
            root.Children.Add(card);
        }
        Section(Loc.T("Birden çok sitede kullanılan şifreler"), Loc.T("Her sitede ayrı şifre kullanıyorsunuz."),
            report.Reused.Select(g => Loc.Fmt("Aynı şifre: {0}", string.Join(", ", g.Select(Name)))), report.Reused.Count > 0 ? "Warn" : "Fg");
        Section(Loc.T("Kolay tahmin edilen şifreler"), Loc.T("Kolay tahmin edilen şifreniz yok."), report.Weak.Select(Name), report.Weak.Count > 0 ? "Warn" : "Fg");

        var breachHost = new StackPanel();
        root.Children.Add(breachHost);
        var check = new Button { Content = Loc.T("Şifrelerim çalınmış mı, bak"), Padding = new Thickness(16, 9, 16, 9), HorizontalAlignment = HorizontalAlignment.Left };
        var note = new TextBlock
        {
            Text = Loc.T("Çalınan şifreleri toplayan HaveIBeenPwned sitesine sorulur. Şifreniz gönderilmez; yalnızca ondan üretilen kodun ilk 5 karakteri gider."),
            Foreground = Res("FgDim"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        };
        breachHost.Children.Add(check);
        breachHost.Children.Add(note);
        check.Click += async (_, _) =>
        {
            check.IsEnabled = false;
            check.Content = Loc.T("Kontrol ediliyor…");
            try
            {
                var hits = await PasswordHealth.CheckBreachedAsync(entries);
                breachHost.Children.Clear();
                var lines = entries.Where(en => hits.ContainsKey(en.Id)).Select(en => Loc.Fmt("{0}: çalınan şifreler arasında {1} kez görüldü", Name(en), hits[en.Id])).ToList();
                var card = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = (CornerRadius)FindResource("CardCornerRadius"), Padding = new Thickness(16, 12, 16, 12) };
                var inner = new StackPanel();
                inner.Children.Add(new TextBlock { Text = Loc.T("Çalınan şifreler"), FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Res(lines.Count > 0 ? "Danger" : "Fg") });
                if (lines.Count == 0) inner.Children.Add(new TextBlock { Text = Loc.T("Şifrelerinizin hiçbiri çalınanlar arasında yok."), Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 0) });
                foreach (var l in lines) inner.Children.Add(new TextBlock { Text = l, Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
                if (lines.Count > 0) inner.Children.Add(new TextBlock { Text = Loc.T("Bu şifreleri ilgili sitelerde hemen değiştirin."), Foreground = Res("Fg"), Margin = new Thickness(0, 8, 0, 0) });
                card.Child = inner;
                breachHost.Children.Add(card);
            }
            catch (Exception ex)
            {
                check.IsEnabled = true;
                check.Content = Loc.T("Şifrelerim çalınmış mı, bak");
                note.Text = Loc.T("Kontrol yapılamadı. İnternet bağlantınızı kontrol edin.") + " (" + ex.GetType().Name + ")";
            }
        };
        win.ShowDialog();
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        var menu = new ContextMenu { PlacementTarget = ExportBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Item(string text, RoutedEventHandler click)
        {
            var item = new MenuItem { Header = Loc.T(text) };
            item.Click += (_, a) => click(ExportBtn, a);
            menu.Items.Add(item);
        }
        Item("Başka tarayıcıdan taşı…", Import_Click);
        Item("Yedek al…", (_, _) => ExportEncrypted());
        Item("Başka tarayıcıya aktar…", (_, _) => ExportCsv());
        menu.Items.Add(new Separator());
        Item("Şifrelerimi denetle", Health_Click);
        if (AppState.VaultIcons.Missing(_vault.Entries.Select(x => x.Origin), again: true).Count > 0) Item("Eksik site simgelerini getir", (_, _) => _ = FetchIconsAsync(again: true));
        Item("PIN ve ana parola nedir?", (_, _) => new WelcomeTour(Window.GetWindow(this), AppState.Settings, move => { if (move) StartMove(); }, step: WelcomeTour.PasswordStep).Show());
        Item(_vault.HasPassword ? "Ana parolayı değiştir" : "Ana parola ekle", ChangeMaster_Click);
        menu.Items.Add(new Separator());
        if (AppState.Settings.UsePasswords) Item("Vetra'nın şifrelerini kullanma…", (_, _) => TurnOff());
        else Item("Vetra'nın şifrelerini yeniden kullan", (_, _) => MainWindow.SetUsePasswords(true));
        menu.IsOpen = true;
    }

    /// <summary>Başka bir şifre uygulaması kullanan kişi için: Vetra'nınki kenara çekilir, kayıtlar kalır.</summary>
    private void TurnOff()
    {
        if (Msg.Show(Window.GetWindow(this), "Vetra artık şifre kaydetmeyi ve doldurmayı önermez, anahtar düğmesi gizlenir. Kayıtlı şifreleriniz silinmez. Ayarlar > Şifreler'den yeniden açabilirsiniz.\n\nKapatılsın mı?",
                "Vetra'nın şifrelerini kullanma", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        MainWindow.SetUsePasswords(false);
        CloseRequested?.Invoke();
    }

    // ------------------------------------------------------------------ Site simgeleri

    private bool _iconsBusy;

    private void ShowMissingIcons()
    {
        if (_iconsBusy) return;
        var missing = AppState.VaultIcons.Missing(_vault.Entries.Select(x => x.Origin)).Count;
        IconsBtn.Visibility = missing > 0 ? Visibility.Visible : Visibility.Collapsed;
        IconsText.Text = Loc.Fmt("{0} sitenin simgesini getir", missing);
    }

    private void Icons_Click(object sender, RoutedEventArgs e) => _ = FetchIconsAsync(again: false);

    /// <summary>Yalnızca basınca: her siteden yalnızca kendi simgesi istenir.</summary>
    private async Task FetchIconsAsync(bool again)
    {
        if (_iconsBusy || !_vault.IsUnlocked) return;
        _iconsBusy = true;
        AppState.TouchVault();
        try
        {
            var sites = AppState.VaultIcons.Missing(_vault.Entries.Select(x => x.Origin), again);
            IconsBtn.Visibility = Visibility.Visible;
            IconsBtn.IsEnabled = false;
            IconsText.Text = Loc.Fmt("Simgeler geliyor: {0} / {1}", 0, sites.Count);
            await AppState.VaultIcons.FetchAsync(sites, SiteIcons.DownloadForVaultAsync, done => Dispatcher.BeginInvoke(() =>
            {
                if (_iconsBusy) IconsText.Text = Loc.Fmt("Simgeler geliyor: {0} / {1}", done, sites.Count);
                foreach (var row in _rows) row.IconChanged();
            }));
        }
        finally
        {
            _iconsBusy = false;
            IconsBtn.IsEnabled = true;
            if (_vault.IsUnlocked) { foreach (var row in _rows) row.IconChanged(); ShowMissingIcons(); }
        }
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        var entry = EntryWindow.Edit(Window.GetWindow(this)!, null);
        if (entry is null) return;
        _vault.Add(entry);
        SearchBox.Clear();
        Items.SelectedItem = null;
        _select = entry.Id;
        Reload();
    }

    // ------------------------------------------------------------------ İçe / dışa aktarma

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        new PasswordMoveWindow(Window.GetWindow(this), _vault, () => { if (_vault.IsUnlocked) Reload(); }).ShowDialog();
    }

    private bool _moveWanted; // tanıtımda "şifrelerimi taşı" dendi: kurulum ya da kilit açma bitince rehber açılır

    /// <summary>Başka tarayıcıdan taşıma rehberini açar; şifreler kurulu ya da açık değilse önce o biter.</summary>
    public void StartMove()
    {
        _moveWanted = true;
        MoveIfReady();
    }

    private void MoveIfReady() => Dispatcher.BeginInvoke(() =>
    {
        if (!_moveWanted || !_vault.IsUnlocked || ChangePanel.Visibility == Visibility.Visible || Window.GetWindow(this) is null) return;
        _moveWanted = false;
        Import_Click(this, new RoutedEventArgs());
    }, System.Windows.Threading.DispatcherPriority.Background);

    private void ExportEncrypted()
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Yedeği kaydet"),
            Filter = Loc.T("Vetra yedeği (*.vetra)|*.vetra"),
            FileName = $"vetra-yedek-{DateTime.Now:yyyyMMdd}.vetra",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string? backupPassword = null;
        if (!_vault.HasPassword)
        {
            // Windows PIN'i başka bilgisayarda işe yaramaz: yedek, yalnızca yedeğe ait bir parolayla açılabilir.
            backupPassword = AskPassword("Yedek parolası", "Yedeği açarken yazacağınız bir parola belirleyin (en az 8 karakter). Bu parolayı unutursanız yedek açılamaz.");
            if (backupPassword is null) return;
            if (backupPassword.Length < 8) { Msg.Show(Window.GetWindow(this), "Yedek parolası en az 8 karakter olmalı.", "Vetra"); return; }
            if (AskPassword("Yedek parolası (tekrar)", "Aynı parolayı yeniden yazın.") != backupPassword) { Msg.Show(Window.GetWindow(this), "Parolalar aynı değil.", "Vetra"); return; }
        }
        try
        {
            _vault.ExportEncrypted(dialog.FileName, backupPassword);
            Msg.Show(Window.GetWindow(this),
                backupPassword is null ? "Yedek kaydedildi. Açmak için ana parolanız gerekir."
                                       : "Yedek kaydedildi. Açmak için az önce belirlediğiniz parola gerekir.",
                "Yedek", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Msg.Show(Window.GetWindow(this), "Yedek alınamadı: " + ex.Message, "Vetra", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void ExportCsv()
    {
        var warning = Msg.Show(Window.GetWindow(this),
            Loc.T("Başka tarayıcıların okuyabilmesi için şifreleriniz korumasız bir dosyaya yazılır. Bu dosyayı açan herkes hepsini görür.\n\n") +
            Loc.T("Öbür tarayıcıya aldıktan sonra dosyayı hemen silin.\n\nDevam edilsin mi?"),
            Loc.T("Başka tarayıcıya taşı"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (warning != MessageBoxResult.Yes) return;

        bool ok;
        if (_vault.HasPassword)
        {
            var password = AskPassword("Ana parolanızı yeniden girin", "Şifrelerinizi dosyaya yazmak için ana parolanız gerekir.");
            if (password is null) return;
            ok = await Task.Run(() => _vault.VerifyMasterPassword(password));
        }
        else ok = await QuickUnlock.VerifyUserAsync(Loc.T("Vetra: şifrelerinizi dosyaya yazmak için PIN'inizi girin."));
        if (!ok)
        {
            Msg.Show(Window.GetWindow(this), "Siz olduğunuz doğrulanamadı.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Şifre dosyasını kaydet"),
            Filter = Loc.T("Şifre dosyası (*.csv)|*.csv"),
            FileName = "vetra-sifreler.csv",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            _vault.ExportCsv(dialog.FileName);
            Msg.Show(Window.GetWindow(this), "Dosya kaydedildi. İşiniz bitince bu dosyayı silmeyi unutmayın.", "Başka tarayıcıya taşı", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Msg.Show(Window.GetWindow(this), Loc.T("Dosya kaydedilemedi: ") + ex.Message, "Vetra", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>Küçük, koda gömülü parola sorusu; vazgeçilirse null döner.</summary>
    private string? AskPassword(string title, string message)
    {
        var box = new PasswordBox { Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "Tamam", IsDefault = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 18, 8, 0) };
        var cancel = new Button { Content = Loc.T("Vazgeç"), IsCancel = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 18, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = (System.Windows.Media.Brush)FindResource("FgMuted") });
        panel.Children.Add(box);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = title, Content = panel, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Style = (Style)FindResource("AppWindow"),
        };
        string? result = null;
        ok.Click += (_, _) => { result = box.Password; window.DialogResult = true; };
        window.Loaded += (_, _) => box.Focus();
        window.ShowDialog();
        return result;
    }

    // ------------------------------------------------------------------ Ana parolayı değiştirme, kilitleme

    private void ChangeMaster_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        ChangeOld.Clear(); ChangeNew1.Clear(); ChangeNew2.Clear(); ChangeAck.IsChecked = false;
        ChangeError.Visibility = Visibility.Collapsed;
        var has = _vault.HasPassword;
        ChangeTitle.Text = Loc.T(has ? "Ana parolayı değiştir" : "Ana parola ekle");
        ChangeHint.Text = Loc.T(has
            ? "Windows PIN'iyle açma da çalışmaya devam eder."
            : "Şifreleriniz hem Windows PIN'iyle hem bu parolayla açılır. Yedeklerinizi ve başka bilgisayarı açmak için de bu parola kullanılır.");
        ChangeOldPanel.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        ChangeSaveBtn.Content = Loc.T(has ? "Değiştir" : "Ekle");
        ChangeCancelBtn.Content = Loc.T("Vazgeç");
        RemovePasswordBtn.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        ChangePanel.Visibility = Visibility.Visible;
        if (has) ChangeOld.Focus(); else ChangeNew1.Focus();
    }

    /// <summary>Kurulumun ikinci adımı: PIN tek başına kalmasın. Geçilebilir; o zaman hatırlatma listenin üstünde durur.</summary>
    private void AskBackupPassword()
    {
        ChangeMaster_Click(this, new RoutedEventArgs());
        ChangeTitle.Text = Loc.T("Son adım: yedek parola");
        ChangeHint.Text = Loc.T("Her gün Windows PIN'inizi kullanacaksınız. Bu parola, PIN'inizi sıfırlarsanız ya da bilgisayar değiştirirseniz şifrelerinize girmek içindir. Uzun bir parola seçip kâğıda yazın.");
        ChangeCancelBtn.Content = Loc.T("Şimdi değil");
    }

    private void ChangeNew_Changed(object sender, RoutedEventArgs e) => ChangeStrength.Text = StrengthText(ChangeNew1.Password);

    private void ChangeCancel_Click(object sender, RoutedEventArgs e)
    {
        ChangePanel.Visibility = Visibility.Collapsed;
        MoveIfReady();
    }

    private async void ChangeSave_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var oldPassword = ChangeOld.Password;
        var newPassword = ChangeNew1.Password;
        if (newPassword.Length < 8) { ShowError(ChangeError, "Yeni ana parola en az 8 karakter olmalı."); return; }
        if (newPassword != ChangeNew2.Password) { ShowError(ChangeError, "Yeni ana parolalar aynı değil."); return; }
        if (ChangeAck.IsChecked != true) { ShowError(ChangeError, "Devam etmek için kutuyu işaretleyin."); return; }

        _busy = true;
        ChangeSaveBtn.IsEnabled = false;
        var hadPassword = _vault.HasPassword;
        var hadHello = HelloUnlock.IsEnrolled;
        try
        {
            var changed = await Task.Run(() => _vault.ChangeMasterPassword(oldPassword, newPassword));
            if (!changed) { ShowError(ChangeError, "Şimdiki ana parola yanlış."); return; }
            ChangePanel.Visibility = Visibility.Collapsed;
            var msg = hadPassword
                ? "Ana parola değiştirildi. Eski yedekleriniz eski parolayla açılır."
                : "Ana parola eklendi. Windows PIN'iyle açma da çalışmaya devam eder.";
            if (hadPassword && hadHello)
            {
                var reEnroll = Msg.Show(Window.GetWindow(this),
                    msg + "\n\nWindows PIN'iyle açmayı yeniden kurmak gerekiyor. Şimdi yapılsın mı?",
                    Loc.T("Vetra"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (reEnroll == MessageBoxResult.Yes)
                {
                    if (!await HelloUnlock.EnrollAsync(_vault))
                        Msg.Show(Window.GetWindow(this), "Windows PIN'iyle açma kurulamadı. Ayarlar > Şifreler'den yeniden deneyebilirsiniz.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else
            {
                Msg.Show(Window.GetWindow(this), msg, "Vetra", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Reload();
            MoveIfReady();
        }
        catch (Exception ex)
        {
            ShowError(ChangeError, "Değiştirilemedi: " + ex.Message);
        }
        finally
        {
            _busy = false;
            ChangeSaveBtn.IsEnabled = true;
        }
    }

    private async void RemovePassword_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (!QuickUnlock.IsEnrolled)
        {
            ShowError(ChangeError, "Önce Ayarlar > Şifreler'den Windows PIN'iyle açmayı kurun; yoksa şifrelerinize giremezsiniz.");
            return;
        }
        var old = ChangeOld.Password;
        _busy = true;
        try
        {
            if (!await Task.Run(() => _vault.VerifyMasterPassword(old))) { ShowError(ChangeError, "Kaldırmak için şimdiki ana parolayı doğru yazın."); return; }
            await Task.Run(() => _vault.RemovePassword());
            ChangePanel.Visibility = Visibility.Collapsed;
            Reload();
            Msg.Show(Window.GetWindow(this), "Ana parola kaldırıldı. Şifreleriniz artık yalnızca Windows PIN'inizle açılır.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ChangeError, "Kaldırılamadı: " + ex.Message); }
        finally { _busy = false; }
    }

    // ------------------------------------------------------------------ Çipe bağlı PIN'e geçiş

    private static bool _pinOffered; // Vetra her açıldığında en çok bir kez sorulur; düğme listede durmaya devam eder

    private async Task OfferPinAsync()
    {
        var can = await QuickUnlock.CanUpgradeAsync();
        PinUpgradeBtn.Visibility = can ? Visibility.Visible : Visibility.Collapsed;
        if (!can || _pinOffered || !_vault.IsUnlocked) return;
        if (!IsLoaded)
        {
            // Sayfa henüz ekranda değil: soru, sayfa görününce sorulur.
            void Later(object s, RoutedEventArgs a) { Loaded -= Later; _ = OfferPinAsync(); }
            Loaded += Later;
            return;
        }
        _pinOffered = true;
        PinUpgrade_Click(this, new RoutedEventArgs());
    }

    private async void PinUpgrade_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !_vault.IsUnlocked) return;
        AppState.TouchVault();
        var text = Loc.T("Bu bilgisayarda Windows PIN'i kurulu. Şifrelerinizin kilidi PIN'e bağlanırsa, bilgisayarınıza giren bir program siz PIN'i yazmadan kilidi açamaz.\n\n") +
                   (_vault.HasPassword ? "" : Loc.T("Dikkat: ana parolanız yok. Windows PIN'inizi sıfırlarsanız şifrelerinize giremezsiniz. Önce Seçenekler > Ana parola ekle demeniz önerilir.\n\n")) +
                   Loc.T("PIN'iniz birkaç kez sorulur. Şimdi geçilsin mi?");
        if (Msg.Show(Window.GetWindow(this), text, Loc.T("Daha güvenli açılış"), MessageBoxButton.YesNo, MessageBoxImage.Question, _vault.HasPassword ? MessageBoxResult.Yes : MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _busy = true;
        PinUpgradeBtn.IsEnabled = false;
        try
        {
            var ok = await QuickUnlock.UpgradeAsync(_vault);
            Msg.Show(Window.GetWindow(this), Loc.T(ok ? "Tamam. Şifrelerinizin kilidi artık Windows PIN'inize bağlı." : "PIN'e geçilemedi. Hiçbir şey değişmedi, şifreleriniz eskisi gibi açılır."),
                "Vetra", MessageBoxButton.OK, ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            PinUpgradeBtn.Visibility = ok ? Visibility.Collapsed : Visibility.Visible;
            if (_vault.IsUnlocked) Reload();
        }
        finally { _busy = false; PinUpgradeBtn.IsEnabled = true; }
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => _vault.Lock();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (ChangePanel.Visibility == Visibility.Visible) { ChangeCancel_Click(this, new RoutedEventArgs()); e.Handled = true; return; }
        CloseRequested?.Invoke();
        e.Handled = true;
    }

    public event Action? CloseRequested;
    /// <summary>"Siteyi aç" düğmesi: site yeni sekmede açılır.</summary>
    public event Action<string>? OpenSite;
}
