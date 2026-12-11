using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Vetra;

/// <summary>
/// Anahtar düğmesine basınca açılan küçük şifre paneli: kilit açma, bu siteye ait hesaplar (doldur / kopyala),
/// tam yönetim için sekme açma ve kilitleme. Çağıran kod panel kapanana kadar bekler (modal).
/// </summary>
public static class VaultPopup
{
    public static async Task ShowAsync(Window owner, FrameworkElement anchor, string? currentUrl, Action<VaultEntry> fill, Action openManager, bool closeOnUnlock = false)
    {
        var vault = AppState.Vault;
        var root = new StackPanel { Margin = new Thickness(18) };
        PopupWindow? popup = null;
        var busy = false;
        var helloAvailable = vault.Exists; // Windows ile açma: Hello varsa o, yoksa Windows giriş penceresi
        var autoTried = false;

        Brush Res(string key) => (Brush)Application.Current.FindResource(key);
        TextBlock Text(string text, double size = 13, string brush = "Fg", FontWeight? weight = null, Thickness? margin = null) => new()
        {
            Text = Loc.T(text), FontSize = size, Foreground = Res(brush), FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap, Margin = margin ?? new Thickness(0),
        };
        Button Btn(string label, Action action, bool primary = false)
        {
            var t = Loc.T(label);
            var b = new Button { Content = t, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) };
            if (primary) b.IsDefault = true;
            b.Click += (_, _) => action();
            System.Windows.Automation.AutomationProperties.SetName(b, t);
            return b;
        }

        void Render()
        {
            root.Children.Clear();
            AppState.TouchVault();

            if (!vault.Exists)
            {
                root.Children.Add(Text("Şifre kasası", 16, weight: FontWeights.SemiBold));
                root.Children.Add(Text("Henüz bir kasa yok. Şifreleriniz yalnızca bu bilgisayarda, ana parolanızla şifrelenerek saklanır.", 12.5, "FgMuted", margin: new Thickness(0, 6, 0, 14)));
                root.Children.Add(Btn("Kasa oluştur", () => { popup?.CloseOnce(); openManager(); }, primary: true));
                return;
            }

            if (!vault.IsUnlocked)
            {
                root.Children.Add(Text("Şifre kasası kilitli", 16, weight: FontWeights.SemiBold));
                var box = new PasswordBox { Margin = new Thickness(0, 12, 0, 0) };
                System.Windows.Automation.AutomationProperties.SetName(box, "Ana parola");
                var error = Text("", 12.5, "Danger", margin: new Thickness(0, 8, 0, 0));
                error.Visibility = Visibility.Collapsed;
                var unlock = Btn("Kilidi aç", () => { }, primary: true);
                unlock.Margin = new Thickness(0, 12, 0, 0);
                System.Windows.Automation.AutomationProperties.SetAutomationId(unlock, "PopupUnlockBtn");
                System.Windows.Automation.AutomationProperties.SetAutomationId(box, "PopupUnlockBox");

                async void TryUnlock()
                {
                    if (busy) return;
                    var wait = AppState.UnlockRetryRemaining();
                    if (wait > TimeSpan.Zero)
                    {
                        error.Text = Loc.Fmt("Çok fazla deneme. {0} sn bekleyin.", Math.Ceiling(wait.TotalSeconds));
                        error.Visibility = Visibility.Visible;
                        return;
                    }
                    busy = true; unlock.IsEnabled = false;
                    var password = box.Password;
                    var ok = await Task.Run(() => vault.TryUnlock(password));
                    busy = false; unlock.IsEnabled = true;
                    if (ok) { AppState.ResetUnlockFailures(); AppState.TouchVault(); if (closeOnUnlock) { popup?.CloseOnce(); return; } Render(); return; }
                    AppState.RecordUnlockFailure();
                    box.Clear();
                    error.Text = Loc.T("Ana parola yanlış.");
                    error.Visibility = Visibility.Visible;
                    box.Focus();
                }
                unlock.Click += (_, _) => TryUnlock();
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { TryUnlock(); e.Handled = true; } };
                async void TryHello()
                {
                    if (busy) return;
                    busy = true;
                    popup!.KeepOpen = true; // Windows PIN penceresi açılırken bu panel kapanmasın
                    var ok = false;
                    try { ok = await QuickUnlock.UnlockAsync(vault); }
                    finally { busy = false; popup.KeepOpen = false; }
                    if (!popup.IsVisible) return;
                    popup.Activate();
                    if (ok) { AppState.TouchVault(); if (closeOnUnlock) { popup?.CloseOnce(); return; } Render(); return; }
                    error.Text = "Windows ile açılamadı" + (QuickUnlock.LastError.Length > 0 ? " (" + QuickUnlock.LastError + ")" : "") + ". Ana parolanızı yazabilirsiniz.";
                    error.Visibility = Visibility.Visible;
                    box.Focus();
                }

                if (helloAvailable && QuickUnlock.IsEnrolled)
                {
                    var hello = Btn("Windows PIN'i ile aç", TryHello, primary: true);
                    hello.Margin = new Thickness(0, 12, 0, 0);
                    System.Windows.Automation.AutomationProperties.SetAutomationId(hello, "PopupHelloBtn");
                    root.Children.Add(hello);
                    if (vault.HasPassword) root.Children.Add(Text("ya da ana parola:", 12, "FgMuted", margin: new Thickness(0, 14, 0, 0)));
                    unlock.IsDefault = false;
                    if (!autoTried) { autoTried = true; popup!.KeepOpen = true; popup.Loaded += (_, _) => popup.Dispatcher.BeginInvoke(TryHello, System.Windows.Threading.DispatcherPriority.Background); }
                }
                if (vault.HasPassword)
                {
                    root.Children.Add(box);
                    root.Children.Add(error);
                    root.Children.Add(unlock);
                }
                else
                {
                    // Ana parolasız kasa: yalnızca Windows ile açılır.
                    if (!QuickUnlock.IsEnrolled) root.Children.Add(Text("Bu kasa yalnızca Windows ile açılır, ama Windows kaydı bulunamadı.", 12.5, "Danger", margin: new Thickness(0, 10, 0, 0)));
                    root.Children.Add(error);
                }
                popup!.Loaded += (_, _) => box.Focus();
                box.Dispatcher.BeginInvoke(() => box.Focus(), System.Windows.Threading.DispatcherPriority.Input);
                return;
            }

            // Açık
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(Text("Şifre kasası", 16, weight: FontWeights.SemiBold));
            var count = Text(Loc.Fmt("{0} şifre", vault.Entries.Count), 12.5, "FgMuted");
            Grid.SetColumn(count, 1);
            count.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(count);
            root.Children.Add(header);

            var origin = VaultEntry.OriginOf(currentUrl);
            var matches = origin.Length > 0 ? vault.FindForOrigin(origin) : new List<VaultEntry>();
            if (matches.Count == 0)
            {
                root.Children.Add(Text(origin.Length > 0 ? "Bu site için kayıtlı hesap yok." : "Bu sayfada kullanılacak hesap yok.", 12.5, "FgMuted", margin: new Thickness(0, 12, 0, 12)));
            }
            else
            {
                root.Children.Add(Text("Bu site için", 12, "FgMuted", margin: new Thickness(0, 12, 0, 4)));
                foreach (var entry in matches)
                {
                    var row = new Border { Background = Res("BgField"), CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 6) };
                    var inner = new StackPanel();
                    inner.Children.Add(Text(entry.Username.Length > 0 ? entry.Username : "(kullanıcı adı yok)", 13.5, weight: FontWeights.SemiBold));
                    var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
                    var e = entry;
                    buttons.Children.Add(Btn("Doldur", () => { popup?.CloseOnce(); fill(e); }));
                    buttons.Children.Add(Btn("Kullanıcıyı kopyala", () => { Clipboard.SetText(e.Username); }));
                    buttons.Children.Add(Btn("Şifreyi kopyala", () => { SecretClipboard.Copy(e.Password); AppState.TouchVault(); }));
                    inner.Children.Add(buttons);
                    row.Child = inner;
                    root.Children.Add(row);
                }
            }

            var footer = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            footer.Children.Add(Btn("Şifre yöneticisini aç", () => { popup?.CloseOnce(); openManager(); }));
            footer.Children.Add(Btn("Kilitle", () => { vault.Lock(); Render(); }));
            if (helloAvailable && !QuickUnlock.IsEnrolled)
            {
                var enable = Btn("Windows PIN'iyle açmayı aç", () => { }, primary: false);
                async void Enroll()
                {
                    enable.IsEnabled = false;
                    popup!.KeepOpen = true;
                    var ok = false;
                    try { ok = await QuickUnlock.EnrollAsync(vault); }
                    finally { popup.KeepOpen = false; }
                    if (!popup.IsVisible) return;
                    popup.Activate();
                    Render();
                    root.Children.Add(Text(ok ? "Tamam: bundan sonra kasa Windows PIN'inizle açılır."
                        : "Etkinleştirilemedi" + (QuickUnlock.LastError.Length > 0 ? " (" + QuickUnlock.LastError + ")" : "") + ".",
                        12.5, ok ? "FgMuted" : "Danger", margin: new Thickness(0, 10, 0, 0)));
                }
                enable.Click += (_, _) => Enroll();
                footer.Children.Add(enable);
            }
            root.Children.Add(footer);
        }

        popup = new PopupWindow(owner, anchor, root, 420);
        Render();
        await popup.ShowAsync();
        AppState.TouchVault();
    }
}
