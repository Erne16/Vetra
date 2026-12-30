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
    public System.Windows.Media.ImageSource? SiteImage => SiteIcons.ImageFor(Entry.Origin);
    public Visibility SiteImageVisibility => SiteImage is null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>Açık şifrede l, I ve 1 ayırt edilsin; noktalarda sayfanın kendi yazı tipi.</summary>
    public System.Windows.Media.FontFamily PasswordFont => new(_revealed ? "Consolas" : "Segoe UI Variable Text, Segoe UI");

    private static readonly System.Windows.Media.Brush[] Palette = new[] { "#4C8BF5", "#7C6BFF", "#3FB97C", "#E08B3C", "#E05A6D", "#38A3C7" }
        .Select(h => { var b = new System.Windows.Media.SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(h)); b.Freeze(); return (System.Windows.Media.Brush)b; }).ToArray();
    private string Seed => Uri.TryCreate(Entry.Origin, UriKind.Absolute, out var u) ? (u.Host.StartsWith("www.") ? u.Host[4..] : u.Host) : Title;
    public string Initial => Seed.Length > 0 ? char.ToUpperInvariant(Seed[0]).ToString() : "?";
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

    public bool Revealed
    {
        get => _revealed;
        set { _revealed = value; Raise(nameof(Revealed)); Raise(nameof(PasswordDisplay)); Raise(nameof(PasswordFont)); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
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

    public VaultPage()
    {
        InitializeComponent();
        Items.ItemsSource = _rows;
        _vault.Locked += OnVaultLocked;
        ShowState();
    }

    private void Window_Closed(object? sender, RoutedEventArgs e) => _vault.Locked -= OnVaultLocked;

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

        if (!_vault.Exists)
        {
            CreatePanel.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(() => NewPass1.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
        else if (!_vault.IsUnlocked)
        {
            UnlockPanel.Visibility = Visibility.Visible;
            var hasPassword = _vault.HasPassword;
            var windows = QuickUnlock.IsEnrolled;
            HelloBtn.Visibility = windows ? Visibility.Visible : Visibility.Collapsed;
            UnlockPass.Visibility = UnlockBtn.Visibility = hasPassword ? Visibility.Visible : Visibility.Collapsed;
            UnlockHint.Text = !hasPassword && windows ? "Bu kasa Windows PIN'inizle açılır."
                : !hasPassword ? "Bu kasa yalnızca Windows ile açılır, ama bu bilgisayarda Windows kaydı bulunamadı."
                : windows ? "Windows PIN'inizle ya da ana parolanızla açın." : "Ana parolanızla açın.";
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
            Dispatcher.BeginInvoke(() => SearchBox.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    // ------------------------------------------------------------------ Kasa oluşturma

    private void NewPass_Changed(object sender, RoutedEventArgs e)
        => NewStrength.Text = StrengthText(NewPass1.Password);

    private void NewPass_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Create_Click(sender, e); e.Handled = true; }
    }

    private static string StrengthText(string password)
        => password.Length == 0 ? "" : "Güç: " + StrengthLabels[PasswordTools.Strength(password)] +
                                        (password.Length < 12 ? "  (en az 12 karakter önerilir)" : "");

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
                ShowState();
                return;
            }
            _vault.Lock(); // vazgeçildi: erişilemeyecek bir kasa oluşmasın
            ShowError(CreateWinError, "Windows doğrulaması yapılamadı" + (QuickUnlock.LastError.Length > 0 ? " (" + QuickUnlock.LastError + ")" : "") +
                Loc.T(". Tekrar deneyin ya da ana parolayla oluşturun."));
        }
        catch (Exception ex)
        {
            _vault.Lock();
            ShowError(CreateWinError, "Kasa oluşturulamadı: " + ex.Message);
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
            await QuickUnlock.EnrollAsync(_vault); // günlük açış yine Windows PIN'iyle (vazgeçilirse ana parola kalır)
        }
        catch (Exception ex)
        {
            ShowError(CreateError, "Kasa oluşturulamadı: " + ex.Message);
        }
        finally
        {
            _busy = false;
            CreateBtn.IsEnabled = true;
            CreateBtn.Content = Loc.T("Kasayı oluştur");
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
        target.Text = message;
        target.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------------ Liste

    private void Reload()
    {
        var entries = _vault.Entries;
        var reused = PasswordTools.FindReused(entries);
        var query = SearchBox.Text.Trim();

        _rows.Clear();
        foreach (var entry in entries.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase))
        {
            if (query.Length > 0 &&
                !(entry.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                  entry.Origin.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                  entry.Username.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
                continue;

            _rows.Add(new VaultRow(entry)
            {
                Warning = reused.Contains(entry.Id) ? "Başka bir sitede de aynı şifre kullanılıyor"
                        : PasswordTools.Strength(entry.Password) < 2 ? "Zayıf şifre"
                        : "",
            });
        }

        var weak = entries.Count(x => PasswordTools.Strength(x.Password) < 2);
        var mode = ProtectionModeLabel();
        StatsText.Text = Loc.Fmt("{0} şifre", entries.Count) + (mode.Length > 0 ? ". " + mode : "");
        HealthBar.Visibility = reused.Count + weak > 0 ? Visibility.Visible : Visibility.Collapsed;
        HealthText.Text = reused.Count > 0 && weak > 0 ? Loc.Fmt("{0} şifre birden çok sitede kullanılıyor, {1} şifre zayıf.", reused.Count, weak)
                        : reused.Count > 0 ? Loc.Fmt("{0} şifre birden çok sitede kullanılıyor.", reused.Count)
                        : Loc.Fmt("{0} şifre zayıf.", weak);
        EmptyText.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private string ProtectionModeLabel()
    {
        var hasPw = _vault.HasPassword;
        var hello = HelloUnlock.IsEnrolled;
        var dpapi = WindowsLogonUnlock.IsEnrolled;
        if (hasPw && hello) return "Koruma: Ana parola + Windows Hello (TPM)";
        if (hasPw && dpapi) return "Koruma: Ana parola + Windows hesabı (DPAPI)";
        if (hasPw) return "Koruma: Ana parola";
        if (hello) return "Koruma: Windows Hello (TPM)";
        if (dpapi) return "Koruma: Yalnızca Windows hesabı (DPAPI — ana parola eklemeniz önerilir)";
        return "";
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (_vault.IsUnlocked) Reload();
    }

    private static VaultRow? RowOf(object sender)
        => (sender as FrameworkElement)?.DataContext as VaultRow;

    private void Row_Reveal_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (RowOf(sender) is { } row) row.Revealed = !row.Revealed;
    }

    private void Row_Copy_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (RowOf(sender) is { } row) SecretClipboard.Copy(row.Entry.Password);
    }

    private void Row_Totp_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (RowOf(sender) is not { } row || Totp.Parse(row.Entry.TotpSecret) is not { } cfg || sender is not Button button) return;
        var code = Totp.Code(cfg, DateTimeOffset.UtcNow);
        SecretClipboard.Copy(code);
        button.Content = Loc.Fmt("{0} {1}  ({2} sn)", code[..(code.Length / 2)], code[(code.Length / 2)..], Totp.SecondsLeft(cfg, DateTimeOffset.UtcNow));
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        timer.Tick += (_, _) => { timer.Stop(); button.Content = Loc.T("Kod"); };
        timer.Start();
    }

    private void Row_Edit_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (RowOf(sender) is not { } row) return;
        var edited = EntryWindow.Edit(Window.GetWindow(this)!, row.Entry.Clone());
        if (edited is null) return;
        _vault.Update(edited);
        Reload();
    }

    private void Row_Delete_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        if (RowOf(sender) is not { } row) return;
        var answer = Msg.Show(Window.GetWindow(this),
            Loc.Fmt("\"{0}\" ({1}) kaydı silinsin mi? Bu işlem geri alınamaz.", row.Title, row.Username),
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
            Title = Loc.T("Şifre sağlığı"), Width = 560, Height = 640, Owner = Window.GetWindow(this), WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
        win.Content = scroll;

        root.Children.Add(new TextBlock { Text = Loc.T("Şifre sağlığı"), FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        root.Children.Add(new TextBlock { Text = Loc.Fmt("{0} şifre incelendi. Bu inceleme yalnızca bu bilgisayarda yapılır.", report.Total), Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 16) });

        string Name(VaultEntry e) => (e.Title.Length > 0 ? e.Title : e.Origin) + (e.Username.Length > 0 ? " · " + e.Username : "");
        void Section(string title, string empty, IEnumerable<string> lines, string key = "Fg")
        {
            var card = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 12) };
            var inner = new StackPanel();
            inner.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Res(key) });
            var any = false;
            foreach (var line in lines) { any = true; inner.Children.Add(new TextBlock { Text = line, Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap }); }
            if (!any) inner.Children.Add(new TextBlock { Text = empty, Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 0) });
            card.Child = inner;
            root.Children.Add(card);
        }
        Section(Loc.Fmt("Aynı şifreyi kullananlar ({0} grup)", report.Reused.Count), Loc.T("Tekrar kullanılan şifre yok."),
            report.Reused.Select(g => string.Join("  =  ", g.Select(Name))), report.Reused.Count > 0 ? "Warn" : "Fg");
        Section(Loc.Fmt("Zayıf şifreler ({0})", report.Weak.Count), Loc.T("Zayıf şifre yok."), report.Weak.Select(Name), report.Weak.Count > 0 ? "Warn" : "Fg");

        var breachHost = new StackPanel();
        root.Children.Add(breachHost);
        var check = new Button { Content = Loc.T("Sızıntı kontrolü yap (HaveIBeenPwned)"), Padding = new Thickness(16, 9, 16, 9), HorizontalAlignment = HorizontalAlignment.Left };
        var note = new TextBlock
        {
            Text = Loc.T("Her şifrenin özetinin yalnızca ilk 5 karakteri HaveIBeenPwned'e gönderilir; şifreniz ve kalan kısmı bilgisayarınızdan çıkmaz. İsteğiniz Ayarlar > Ağ günlüğü'nde görünür."),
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
                var lines = entries.Where(en => hits.ContainsKey(en.Id)).Select(en => Loc.Fmt("{0}: bilinen sızıntılarda {1} kez görülmüş", Name(en), hits[en.Id])).ToList();
                var card = new Border { Background = Res("BgField"), BorderBrush = Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12, 16, 12) };
                var inner = new StackPanel();
                inner.Children.Add(new TextBlock { Text = Loc.Fmt("Sızan şifreler ({0})", lines.Count), FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = Res(lines.Count > 0 ? "Danger" : "Fg") });
                if (lines.Count == 0) inner.Children.Add(new TextBlock { Text = Loc.T("Kasanızdaki şifrelerin hiçbiri bilinen sızıntılarda yok."), Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 0) });
                foreach (var l in lines) inner.Children.Add(new TextBlock { Text = l, Foreground = Res("FgMuted"), Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
                if (lines.Count > 0) inner.Children.Add(new TextBlock { Text = Loc.T("Bu şifreleri ilgili sitelerde hemen değiştirin."), Foreground = Res("Fg"), Margin = new Thickness(0, 8, 0, 0) });
                card.Child = inner;
                breachHost.Children.Add(card);
            }
            catch (Exception ex)
            {
                check.IsEnabled = true;
                check.Content = Loc.T("Sızıntı kontrolü yap (HaveIBeenPwned)");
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
        Item("İçe aktar", Import_Click);
        Item("Dışa aktar ▾", Export_Click);
        menu.Items.Add(new Separator());
        Item("Şifre sağlığı", Health_Click);
        Item("Ana parola", ChangeMaster_Click);
        menu.IsOpen = true;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        var entry = EntryWindow.Edit(Window.GetWindow(this)!, null);
        if (entry is null) return;
        _vault.Add(entry);
        Reload();
    }

    // ------------------------------------------------------------------ İçe / dışa aktarma

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        var dialog = new OpenFileDialog
        {
            Title = Loc.T("Şifre dosyasını seçin (Chrome, Edge, Brave veya Firefox'tan dışa aktarılan CSV)"),
            Filter = "CSV dosyaları (*.csv)|*.csv|Tüm dosyalar (*.*)|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        try
        {
            var (added, updated, skipped) = _vault.ImportCsv(dialog.FileName);
            Reload();
            var answer = Msg.Show(Window.GetWindow(this),
                Loc.Fmt("{0} şifre eklendi, {1} güncellendi, {2} atlandı.\n\n", added, updated, skipped) +
                Loc.T("Bu CSV dosyası şifrelerinizi düz metin olarak içeriyor; bilgisayarınızda kalması güvenli değil.\n") +
                Loc.T("Dosya şimdi silinsin mi?"),
                Loc.T("İçe aktarma tamamlandı"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.Yes);
            if (answer == MessageBoxResult.Yes)
            {
                try { File.Delete(dialog.FileName); }
                catch (Exception ex) { Msg.Show(Window.GetWindow(this), "Dosya silinemedi: " + ex.Message, "Vetra"); }
            }
        }
        catch (Exception ex)
        {
            Msg.Show(Window.GetWindow(this), "İçe aktarılamadı: " + ex.Message, "Vetra", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        AppState.TouchVault();
        var menu = new ContextMenu { PlacementTarget = ExportBtn, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };

        var encrypted = new MenuItem { Header = Loc.T("Şifreli yedek (.vetra)  —  önerilen") };
        encrypted.Click += (_, _) => ExportEncrypted();
        var csv = new MenuItem { Header = Loc.T("Düz metin CSV (güvensiz)…") };
        csv.Click += (_, _) => ExportCsv();
        menu.Items.Add(encrypted);
        menu.Items.Add(csv);
        menu.IsOpen = true;
    }

    private void ExportEncrypted()
    {
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Şifreli yedeği kaydet"),
            Filter = "Vetra şifreli yedek (*.vetra)|*.vetra",
            FileName = $"vetra-yedek-{DateTime.Now:yyyyMMdd}.vetra",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string? backupPassword = null;
        if (!_vault.HasPassword)
        {
            // Windows PIN'i başka bilgisayarda işe yaramaz: yedek, yalnızca yedeğe ait bir parolayla açılabilir.
            backupPassword = AskPassword("Yedek parolası", "Kasanızın ana parolası yok. Yedeği açmak için kullanılacak bir parola belirleyin (en az 8 karakter). Bu parolayı unutursanız yedek açılamaz.");
            if (backupPassword is null) return;
            if (backupPassword.Length < 8) { Msg.Show(Window.GetWindow(this), "Yedek parolası en az 8 karakter olmalı.", "Vetra"); return; }
            if (AskPassword("Yedek parolası (tekrar)", "Aynı parolayı yeniden yazın.") != backupPassword) { Msg.Show(Window.GetWindow(this), "Parolalar aynı değil.", "Vetra"); return; }
        }
        try
        {
            _vault.ExportEncrypted(dialog.FileName, backupPassword);
            Msg.Show(Window.GetWindow(this),
                backupPassword is null ? "Şifreli yedek kaydedildi. İçinde düz metin yoktur; açmak için bu kasanın ana parolası gerekir."
                                       : "Şifreli yedek kaydedildi. İçinde düz metin yoktur; açmak için az önce belirlediğiniz yedek parolası gerekir.",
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
            Loc.T("Düz metin CSV, tüm şifrelerinizi şifresiz bir dosyaya yazar. Bu dosyayı ele geçiren herkes hepsini okuyabilir; ") +
            Loc.T("bilgisayarınıza giren bir zararlı da bu dosyayı kolayca bulur.\n\n") +
            Loc.T("Yalnızca başka bir tarayıcıya geçmek için gerekiyorsa dışa aktarın ve işiniz bitince dosyayı hemen silin.\n\nDevam edilsin mi?"),
            Loc.T("Düz metin dışa aktarma"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (warning != MessageBoxResult.Yes) return;

        bool ok;
        if (_vault.HasPassword)
        {
            var password = AskPassword("Ana parolanızı yeniden girin", "Düz metin dışa aktarmak için kimliğinizi doğrulayın.");
            if (password is null) return;
            ok = await Task.Run(() => _vault.VerifyMasterPassword(password));
        }
        else ok = await QuickUnlock.VerifyUserAsync("Vetra: şifreleri düz metin olarak dışa aktarmak için kimliğinizi doğrulayın.");
        if (!ok)
        {
            Msg.Show(Window.GetWindow(this), "Kimlik doğrulanamadı.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Düz metin CSV olarak kaydet"),
            Filter = "CSV dosyaları (*.csv)|*.csv",
            FileName = "vetra-sifreler.csv",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            _vault.ExportCsv(dialog.FileName);
            Msg.Show(Window.GetWindow(this), "CSV kaydedildi. İşiniz bitince bu dosyayı silmeyi unutmayın.", "Dışa aktarma", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            Msg.Show(Window.GetWindow(this), "Dışa aktarılamadı: " + ex.Message, "Vetra", MessageBoxButton.OK, MessageBoxImage.Error);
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
        ChangeTitle.Text = has ? "Ana parolayı değiştir" : "Ana parola ekle";
        ChangeHint.Text = has
            ? "Kasa Windows PIN'iyle açılmaya devam eder. Ana parolayı kaldırırsanız kasa yalnızca Windows PIN'iyle açılır."
            : "İsteğe bağlı: ana parola eklenince kasa hem Windows PIN'iyle hem bu parolayla açılır, yedekler de bu parolayla korunur.";
        ChangeOldPanel.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        ChangeSaveBtn.Content = has ? "Değiştir" : "Ekle";
        RemovePasswordBtn.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        ChangePanel.Visibility = Visibility.Visible;
        if (has) ChangeOld.Focus(); else ChangeNew1.Focus();
    }

    private void ChangeNew_Changed(object sender, RoutedEventArgs e) => ChangeStrength.Text = StrengthText(ChangeNew1.Password);

    private void ChangeCancel_Click(object sender, RoutedEventArgs e) => ChangePanel.Visibility = Visibility.Collapsed;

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
                ? "Ana parola değiştirildi ve kasa anahtarı yenilendi. Eski yedekleriniz eski parolalarıyla açılır."
                : "Ana parola eklendi. Kasa Windows PIN'iyle de açılmaya devam eder.";
            if (hadPassword && hadHello)
            {
                var reEnroll = Msg.Show(Window.GetWindow(this),
                    msg + "\n\nAnahtar yenilendiği için Windows Hello (TPM) PIN kaydı sıfırlandı. Şimdi Windows PIN'inizle açmayı yeniden etkinleştirmek ister misiniz?",
                    Loc.T("Vetra"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes);
                if (reEnroll == MessageBoxResult.Yes)
                {
                    if (!await HelloUnlock.EnrollAsync(_vault))
                        Msg.Show(Window.GetWindow(this), "Windows Hello yeniden etkinleştirilemedi; Ayarlar > Şifreler'den tekrar açabilirsiniz.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else
            {
                Msg.Show(Window.GetWindow(this), msg, "Vetra", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            Reload();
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
            ShowError(ChangeError, "Önce Windows PIN'iyle açmayı etkinleştirin (Ayarlar > Şifreler); yoksa kasaya giremezsiniz.");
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
            Msg.Show(Window.GetWindow(this), "Ana parola kaldırıldı. Kasa artık yalnızca Windows PIN'inizle açılır.", "Vetra", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { ShowError(ChangeError, "Kaldırılamadı: " + ex.Message); }
        finally { _busy = false; }
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => _vault.Lock();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (ChangePanel.Visibility == Visibility.Visible) { ChangePanel.Visibility = Visibility.Collapsed; e.Handled = true; return; }
        CloseRequested?.Invoke();
        e.Handled = true;
    }

    public event Action? CloseRequested;
}
