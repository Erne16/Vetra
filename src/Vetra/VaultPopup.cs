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
                root.Children.Add(Text("Şifreler", 20, weight: FontWeights.SemiBold));
                root.Children.Add(Text("Vetra sitelerin şifrelerini hatırlayıp sizin yerinize yazabilir. Şifreleriniz yalnızca bu bilgisayarda durur.", 12.5, "FgMuted", margin: new Thickness(0, 6, 0, 14)));
                root.Children.Add(Btn("Başla", () => { popup?.CloseOnce(); openManager(); }, primary: true));
                return;
            }

            if (!vault.IsUnlocked)
            {
                root.Children.Add(Text("Şifreler kilitli", 20, weight: FontWeights.SemiBold));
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
                        error.Text = Loc.Fmt("Çok fazla yanlış deneme. {0} saniye bekleyin.", Math.Ceiling(wait.TotalSeconds));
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
                    var hello = Btn("Windows PIN'iyle aç", TryHello, primary: true);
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
                    if (!QuickUnlock.IsEnrolled) root.Children.Add(Text("Şifreleriniz yalnızca Windows PIN'iyle açılıyor, ama bu bilgisayarda PIN kaydı bulunamadı.", 12.5, "Danger", margin: new Thickness(0, 10, 0, 0)));
                    root.Children.Add(error);
                }
                popup!.Loaded += (_, _) => box.Focus();
                box.Dispatcher.BeginInvoke(() => box.Focus(), System.Windows.Threading.DispatcherPriority.Input);
                return;
            }

            // Açık: hesaba tıklamak doldurur, sağdaki simgeler kopyalar; kalan işlemler altta tek tek satırdır.
            root.Margin = new Thickness(0, 12, 0, 4);
            var header = new DockPanel { LastChildFill = false, Margin = new Thickness(16, 0, 10, 4) };
            header.Children.Add(Text("Şifreler", 20, weight: FontWeights.SemiBold));
            var lockBtn = DownloadRow.TextBtn("Kilitle", _ => { vault.Lock(); root.Margin = new Thickness(18); Render(); });
            DockPanel.SetDock(lockBtn, Dock.Right);
            header.Children.Add(lockBtn);
            root.Children.Add(header);

            Button Line(string icon, string text, string sub, Action action, FrameworkElement? picture = null)
            {
                var content = new DockPanel();
                if (picture is not null) { picture.Margin = new Thickness(-4, 0, 10, 0); content.Children.Add(picture); }
                else content.Children.Add(new System.Windows.Shapes.Path { Data = (Geometry)Application.Current.FindResource(icon), Fill = Res("FgMuted"), Width = 16, Height = 16, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(new TextBlock { Text = text, Foreground = Res("Fg"), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
                if (sub.Length > 0) texts.Children.Add(new TextBlock { Text = sub, Foreground = Res("FgMuted"), FontSize = 12, Margin = new Thickness(0, 1, 0, 0) });
                content.Children.Add(texts);
                var b = new Button { Style = (Style)Application.Current.FindResource("RowButton"), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(4, 0, 4, 0), Content = content };
                b.Click += (_, _) => action();
                System.Windows.Automation.AutomationProperties.SetName(b, text);
                return b;
            }
            Border Rule() => new() { Height = 1, Background = Res("Border"), Margin = new Thickness(0, 4, 0, 4) };

            var origin = VaultEntry.OriginOf(currentUrl);
            var matches = PasswordMatch.Order(origin.Length > 0 ? vault.FindForOrigin(origin) : new List<VaultEntry>());
            if (matches.Count == 0)
                root.Children.Add(Text(origin.Length > 0 ? "Bu site için kayıtlı hesap yok." : "Bu sayfada kullanılacak hesap yok.", 13, "FgMuted", margin: new Thickness(16, 6, 16, 12)));
            foreach (var entry in matches)
            {
                var e = entry;
                var row = new StackPanel();
                row.Children.Add(Line("IconKey", e.Username.Length > 0 ? e.Username : Loc.T("(kullanıcı adı yok)"), Loc.T("Bu sayfaya yaz"), () => { popup?.CloseOnce(); fill(e); },
                    AppState.VaultIcons.ImageFor(e.Origin) is { } siteIcon ? SiteAvatar.Create(e.Origin, e.Title, 24, siteIcon) : null));
                Button Copy(string label, Action copy)
                {
                    var b = new Button { Style = (Style)Application.Current.FindResource("TextButton"), Content = Loc.T(label), FontSize = 12.5, Padding = new Thickness(8, 4, 8, 4) };
                    b.Click += (_, _) => { AppState.TouchVault(); try { copy(); b.Content = Loc.T("Kopyalandı"); } catch { /* pano başka uygulamada açık */ } };
                    System.Windows.Automation.AutomationProperties.SetName(b, Loc.T(label));
                    return b;
                }
                var copies = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(38, 0, 0, 6) };
                if (e.Username.Length > 0) copies.Children.Add(Copy("Kullanıcı adını kopyala", () => Clipboard.SetText(e.Username)));
                copies.Children.Add(Copy("Şifreyi kopyala", () => SecretClipboard.Copy(e.Password)));
                row.Children.Add(copies);
                root.Children.Add(row);
            }

            root.Children.Add(Rule());
            root.Children.Add(Line("IconSettings", Loc.T("Bütün şifreleri göster"), Loc.Fmt("{0} hesap", vault.Entries.Count), () => { popup?.CloseOnce(); openManager(); }));
            if (helloAvailable && !QuickUnlock.IsEnrolled)
            {
                Button enable = null!;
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
                    root.Children.Add(Text(ok ? "Tamam: şifreleriniz artık Windows PIN'inizle açılır."
                        : "Etkinleştirilemedi" + (QuickUnlock.LastError.Length > 0 ? " (" + QuickUnlock.LastError + ")" : "") + ".",
                        12.5, ok ? "FgMuted" : "Danger", margin: new Thickness(16, 6, 16, 10)));
                }
                enable = Line("IconLock", Loc.T("Windows PIN'iyle açılsın"), "", Enroll);
                root.Children.Add(enable);
            }
        }

        popup = new PopupWindow(owner, anchor, root, 360);
        Render();
        await popup.ShowAsync();
        AppState.TouchVault();
    }
}
