using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Vetra;

/// <summary>Şifreleri başka tarayıcıdan taşıma rehberi: tarayıcıyı seç, dosyayı kaydet, Vetra'ya ver, dosyayı sil. Şifrelerin kilidi açıkken gösterilir.</summary>
public sealed class PasswordMoveWindow : Window
{
    private readonly PasswordVault _vault;
    private readonly Action _changed;
    private readonly StackPanel _root = new() { Margin = new Thickness(32, 28, 32, 24) };
    private readonly DispatcherTimer _awake = new() { Interval = TimeSpan.FromMinutes(1) };
    private int _awakeLeft = 15;

    public PasswordMoveWindow(Window? owner, PasswordVault vault, Action changed)
    {
        _vault = vault; _changed = changed;
        Owner = owner;
        Title = Loc.T("Şifrelerinizi taşıyın");
        Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        Style = (Style)Application.Current.FindResource("AppWindow");
        Content = _root;
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { Close(); e.Handled = true; } };

        // Kişi bu sırada öbür tarayıcıdadır: şifreler tam dosyayı seçerken boşta kalmadan kilitlenmesin. En çok on beş dakika.
        _awake.Tick += (_, _) => { if (_awakeLeft-- <= 0 || !_vault.IsUnlocked) _awake.Stop(); else AppState.TouchVault(); };
        _awake.Start();
        Closed += (_, _) => _awake.Stop();

        var installed = PasswordMove.Browsers.FirstOrDefault(b => ExeOf(b) is not null) ?? PasswordMove.Browsers[0];
        ShowSteps(installed);
    }

    // ------------------------------------------------------------------ 1: dosyayı kaydettirme

    private void ShowSteps(PasswordMove.Browser browser, string? error = null)
    {
        _root.Children.Clear();
        _root.Children.Add(Head("Şifrelerinizi taşıyın", "Şifreleriniz şu an hangi tarayıcıda?"));

        var pills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-12, 0, 0, 12) };
        foreach (var b in PasswordMove.Browsers)
        {
            var pill = new RadioButton { Content = b.Name, GroupName = "MoveFrom", IsChecked = b == browser, Style = (Style)FindResource("FilterPill") };
            pill.Checked += (_, _) => ShowSteps(b);
            pills.Children.Add(pill);
        }
        _root.Children.Add(pills);

        var steps = new StackPanel();
        var address = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-10, 4, 0, 0) };
        if (ExeOf(browser) is { } exe) address.Children.Add(TextBtn(Loc.Fmt("{0} tarayıcısını aç", browser.Name), _ => { try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true }); } catch { } }));
        address.Children.Add(TextBtn(Loc.T("Adresi kopyala"), button => { try { Clipboard.SetText(browser.Address); button.Content = Loc.T("Kopyalandı"); } catch { /* pano başka uygulamada açık */ } }));
        steps.Children.Add(Step(1, Loc.Fmt("{0} tarayıcısını açın, adres çubuğuna şunu yazın:", browser.Name), browser.Address, address));
        steps.Children.Add(new Border { Style = (Style)FindResource("CardSeparator") });
        steps.Children.Add(Step(2, Loc.T(browser.Export), Loc.T("Windows parolanızı ya da PIN'inizi sorabilir. Dosyayı kolay bulacağınız bir yere kaydedin.")));
        steps.Children.Add(new Border { Style = (Style)FindResource("CardSeparator") });
        steps.Children.Add(Step(3, Loc.T("Buraya dönün, kaydettiğiniz dosyayı seçin."), Loc.T("Dosyada şifreleriniz açıkça okunur. Taşındıktan sonra Vetra silmeyi önerir.")));
        _root.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = steps });

        if (error is not null)
            _root.Children.Add(new TextBlock { Text = error, Foreground = Res("Danger"), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) });

        var pick = new Button { Content = Loc.T("Dosyayı seç…"), IsDefault = true, Padding = new Thickness(22, 9, 22, 9) };
        pick.Click += (_, _) => Pick(browser);
        var close = new Button { Content = Loc.T("Vazgeç"), Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 0, 8, 0) };
        close.Click += (_, _) => Close();
        _root.Children.Add(Buttons(close, pick));
    }

    private void Pick(PasswordMove.Browser browser)
    {
        AppState.TouchVault();
        var dialog = new OpenFileDialog
        {
            Title = Loc.Fmt("{0} tarayıcısından kaydettiğiniz şifre dosyasını seçin", browser.Name),
            Filter = Loc.T("Şifre dosyası (*.csv)|*.csv|Tüm dosyalar (*.*)|*.*"),
            InitialDirectory = KnownFolders.Downloads,
        };
        if (dialog.ShowDialog(this) == true) Take(browser, dialog.FileName);
    }

    /// <summary>Seçilen dosyadaki şifreleri alır ve sonucu gösterir.</summary>
    public void Take(PasswordMove.Browser browser, string path)
    {
        if (!_vault.IsUnlocked) { ShowSteps(browser, Loc.T("Bu sırada şifreleriniz kilitlendi. Bu pencereyi kapatın, kilidi açıp yeniden deneyin.")); return; }
        try
        {
            var (result, added, updated, skipped) = PasswordMove.Import(_vault, path);
            if (result == PasswordMove.Result.NotPasswords) { ShowSteps(browser, Loc.T("Bu dosyada şifre bulunamadı. Tarayıcınızın kaydettiği şifre dosyasını seçtiğinizden emin olun.")); return; }
            _changed();
            ShowDone(path, result, added, updated, skipped);
        }
        catch (Exception ex) { ShowSteps(browser, Loc.T("Şifreler taşınamadı: ") + ex.Message); }
    }

    // ------------------------------------------------------------------ 2: dosyayı sildirme

    private void ShowDone(string path, PasswordMove.Result result, int added, int updated, int skipped)
    {
        _root.Children.Clear();
        var detail = result == PasswordMove.Result.NothingNew ? Loc.T("Dosyadaki şifreler zaten Vetra'daydı ya da boştu.")
            : (updated > 0 ? Loc.Fmt("{0} yeni şifre eklendi, {1} şifre güncellendi.", added, updated) : Loc.Fmt("{0} yeni şifre eklendi.", added)) + (skipped > 0 ? " " + Loc.Fmt("{0} satır atlandı: zaten vardı ya da boştu.", skipped) : "");
        _root.Children.Add(Head(result == PasswordMove.Result.Moved ? "Şifreleriniz taşındı" : "Yeni şifre yok", null));
        _root.Children.Add(new TextBlock { Text = detail, FontSize = 14, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 18) });

        var warn = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
        warn.Children.Add(new TextBlock { Text = Loc.T("Son adım: dosyayı silin"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        warn.Children.Add(new TextBlock { Text = Loc.T("Bu dosyayı açan herkes bütün şifrelerinizi görür. Dosya kalıcı olarak silinir, çöp kutusuna gitmez. Öbür tarayıcınızdaki şifrelere dokunulmaz."), FontSize = 12.5, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 8) });
        warn.Children.Add(new TextBlock { Text = path, FontSize = 12.5, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap });
        _root.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = warn });

        var keep = new Button { Content = Loc.T("Dosya kalsın"), Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(0, 0, 8, 0) };
        keep.Click += (_, _) => Close();
        var delete = new Button { Content = Loc.T("Dosyayı sil"), IsDefault = true, Padding = new Thickness(22, 9, 22, 9) };
        delete.Click += (_, _) =>
        {
            try { File.Delete(path); ShowEnd(); }
            catch (Exception ex)
            {
                Msg.Show(this, Loc.T("Dosya silinemedi: ") + ex.Message + "\n\n" + Loc.T("Dosya açıksa kapatıp yeniden deneyin."), "Vetra", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        _root.Children.Add(Buttons(keep, delete));
    }

    private void ShowEnd()
    {
        _root.Children.Clear();
        _root.Children.Add(Head("Bitti", "Şifreleriniz Vetra'da, dosya silindi. Bir siteye girerken hesabınız artık listede çıkar."));
        var ok = new Button { Content = Loc.T("Tamam"), IsDefault = true, Padding = new Thickness(26, 9, 26, 9) };
        ok.Click += (_, _) => Close();
        _root.Children.Add(Buttons(ok));
    }

    // ------------------------------------------------------------------ Parçalar

    /// <summary>Tarayıcı kuruluysa programının yeri.</summary>
    private static string? ExeOf(PasswordMove.Browser browser)
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            try
            {
                using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + browser.Exe);
                if ((key?.GetValue("") as string)?.Trim('"') is { Length: > 0 } path && File.Exists(path)) return path;
            }
            catch { }
        return null;
    }

    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private static StackPanel Head(string title, string? text)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        p.Children.Add(new TextBlock { Text = Loc.T(title), FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap });
        if (text is not null) p.Children.Add(new TextBlock { Text = Loc.T(text), FontSize = 14, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        return p;
    }

    private static DockPanel Step(int number, string title, string text, UIElement? actions = null)
    {
        var row = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
        row.Children.Add(new TextBlock { Text = number.ToString(), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("AccentText"), Width = 30, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -2, 0, 0) });
        var texts = new StackPanel();
        texts.Children.Add(new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg"), TextWrapping = TextWrapping.Wrap });
        texts.Children.Add(new TextBlock { Text = text, FontSize = 12.5, Foreground = Res("FgMuted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        if (actions is not null) texts.Children.Add(actions);
        row.Children.Add(texts);
        return row;
    }

    private static Button TextBtn(string label, Action<Button> click)
    {
        var b = new Button { Style = (Style)Application.Current.FindResource("TextButton"), Content = label };
        AutomationProperties.SetName(b, label);
        b.Click += (_, _) => click(b);
        return b;
    }

    private static StackPanel Buttons(params Button[] buttons)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        foreach (var b in buttons) p.Children.Add(b);
        return p;
    }
}
