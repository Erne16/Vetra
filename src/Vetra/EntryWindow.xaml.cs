using System.Windows;
using System.Windows.Input;

namespace Vetra;

/// <summary>Bir şifre kaydını ekleme/düzenleme penceresi.</summary>
public partial class EntryWindow : Window
{
    private static readonly string[] StrengthLabels = { "Çok zayıf", "Zayıf", "Orta", "İyi", "Güçlü" };

    private readonly VaultEntry _entry;
    private bool _syncing;
    private bool _saved;

    private EntryWindow(VaultEntry entry, bool isNew)
    {
        InitializeComponent();
        _entry = entry;
        HeadText.Text = Loc.T(isNew ? "Yeni şifre ekle" : "Şifreyi düzenle");
        Title = HeadText.Text;
        UrlBox.Text = entry.Origin;
        TitleBox.Text = entry.Title;
        UserBox.Text = entry.Username;
        SetPassword(entry.Password);
        NotesBox.Text = entry.Notes;
        TotpBox.Text = entry.TotpSecret;
        if (entry.TotpSecret.Length > 0) CodeToggle_Click(this, new RoutedEventArgs());
        Loaded += (_, _) => (isNew ? UrlBox : PassHidden as UIElement).Focus();
    }

    /// <summary>Düzenleme penceresini açar. entry null ise yeni kayıt oluşturur. Vazgeçilirse null döner.</summary>
    public static VaultEntry? Edit(Window owner, VaultEntry? entry)
    {
        var isNew = entry is null;
        var window = new EntryWindow(entry ?? new VaultEntry(), isNew) { Owner = owner };
        window.ShowDialog();
        return window._saved ? window._entry : null;
    }

    // ------------------------------------------------------------------ Şifre alanı (gizli/görünür)

    private string CurrentPassword => PassShown.Visibility == Visibility.Visible ? PassShown.Text : PassHidden.Password;

    private void SetPassword(string value)
    {
        _syncing = true;
        PassHidden.Password = value;
        PassShown.Text = value;
        _syncing = false;
        UpdateStrength();
    }

    private void PassHidden_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true; PassShown.Text = PassHidden.Password; _syncing = false;
        UpdateStrength();
    }

    private void PassShown_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_syncing) return;
        _syncing = true; PassHidden.Password = PassShown.Text; _syncing = false;
        UpdateStrength();
    }

    private void UpdateStrength()
    {
        var p = CurrentPassword;
        StrengthText.Text = p.Length == 0 ? "" : Loc.T("Güç: ") + Loc.T(StrengthLabels[PasswordTools.Strength(p)]);
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        var show = PassShown.Visibility != Visibility.Visible;
        PassShown.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PassHidden.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        ShowBtn.Content = Loc.T(show ? "Gizle" : "Göster");
    }

    private void CodeToggle_Click(object sender, RoutedEventArgs e)
    {
        CodeToggle.Visibility = Visibility.Collapsed;
        CodePanel.Visibility = Visibility.Visible;
        if (IsLoaded) TotpBox.Focus();
    }

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        SetPassword(PasswordTools.Generate(20));
        // Üretilen şifreyi görebilsin.
        if (PassShown.Visibility != Visibility.Visible) Show_Click(sender, e);
    }

    // ------------------------------------------------------------------ Kaydet

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        var origin = VaultEntry.OriginOf(url.Contains("://") ? url : "https://" + url);
        if (origin.Length == 0)
        {
            Fail("Geçerli bir site adresi girin (ör. ornek.com ya da https://ornek.com).");
            return;
        }
        if (CurrentPassword.Length == 0)
        {
            Fail("Şifre boş olamaz.");
            return;
        }

        var totp = TotpBox.Text.Trim();
        if (totp.Length > 0 && Totp.Parse(totp) is null)
        {
            Fail("Giriş kodu anahtarı geçersiz. Sitede karekodun yanında yazan anahtarı olduğu gibi yapıştırın.");
            return;
        }

        _entry.TotpSecret = totp;
        _entry.Origin = origin;
        _entry.Title = TitleBox.Text.Trim();
        _entry.Username = UserBox.Text;
        _entry.Password = CurrentPassword;
        _entry.Notes = NotesBox.Text;
        if (_entry.Title.Length == 0) _entry.Title = new Uri(origin).Host;
        _saved = true;
        DialogResult = true;
    }

    private void Fail(string message)
    {
        ErrorText.Text = Loc.T(message);
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
    }
}
