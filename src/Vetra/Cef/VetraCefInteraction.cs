using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CefSharp;
using CefSharp.Handler;

namespace Vetra.Cef;

/// <summary>
/// Sayfa odaktayken tuşlar Chromium'un kendi penceresine gider ve WPF'e hiç ulaşmaz; bu işleyici tarayıcı kısayollarını
/// (F5, Ctrl+R, yakınlaştırma, Ctrl+T...) Vetra penceresine iletir. Tuş sayfaya da gitmesin diye ele alınmışsa true döner.
/// </summary>
internal sealed class VetraCefKeyboardHandler : KeyboardHandler
{
    private readonly VetraWebCore _core;
    public VetraCefKeyboardHandler(VetraWebCore core) => _core = core;

    protected override bool OnPreKeyEvent(IWebBrowser chromiumWebBrowser, IBrowser browser, KeyType type, int windowsKeyCode, int nativeKeyCode,
        CefEventFlags modifiers, bool isSystemKey, ref bool isKeyboardShortcut)
    {
        if (type != KeyType.RawKeyDown) return false;
        var handler = _core.PreviewShortcut;
        if (handler is null) return false;
        try
        {
            var key = KeyInterop.KeyFromVirtualKey(windowsKeyCode);
            if (key == Key.None) return false;
            return handler(key,
                modifiers.HasFlag(CefEventFlags.ControlDown),
                modifiers.HasFlag(CefEventFlags.ShiftDown),
                modifiers.HasFlag(CefEventFlags.AltDown));
        }
        catch { return false; }
    }
}

/// <summary>Sayfaya tıklanınca klavye doğrudan Chromium'un penceresine geçer, WPF bunu görmez; bölünmüş ekranda hangi yarıda olunduğu buradan anlaşılır.</summary>
internal sealed class VetraCefFocusHandler : CefSharp.Wpf.HwndHost.FocusHandler
{
    private readonly VetraWebCore _core;
    public VetraCefFocusHandler(VetraWebCore core) => _core = core;

    protected override void OnGotFocus(IWebBrowser chromiumWebBrowser, IBrowser browser)
    {
        if (!_core.IsOtherWindow(browser)) _core.RaiseGotFocus();
    }
}

/// <summary>Sayfadaki "dosya seç" (input type=file, yükleme düğmeleri) ve "farklı kaydet" pencereleri: Windows'un kendi iletişim kutusu, Vetra penceresine bağlı.</summary>
internal sealed class VetraCefDialogHandler : DialogHandler
{
    private readonly VetraWebCore _core;
    public VetraCefDialogHandler(VetraWebCore core) => _core = core;

    protected override bool OnFileDialog(IWebBrowser chromiumWebBrowser, IBrowser browser, CefFileDialogMode mode, string title, string defaultFilePath,
        IReadOnlyCollection<string> acceptFilters, IReadOnlyCollection<string> acceptExtensions, IReadOnlyCollection<string> acceptDescriptions, IFileDialogCallback callback)
    {
        var kind = (int)mode & 0xFF; // 0 aç, 1 çoklu aç, 2 klasör, 3 kaydet (üst bitler bayrak)
        var filters = acceptFilters?.ToList() ?? new List<string>();
        var extensions = acceptExtensions?.ToList() ?? new List<string>();
        _core.InvokeOnUi(() =>
        {
            var owner = _core.OwnerWindow;
            var panel = owner as PopupWindow;
            if (panel is not null) panel.KeepOpen = true; // uzantı penceresi, açtığı dosya seçme penceresi yüzünden kapanmasın
            try
            {
                if (kind == 2)
                {
                    var folder = new Microsoft.Win32.OpenFolderDialog { Title = string.IsNullOrWhiteSpace(title) ? Loc.T("Klasör seç") : title };
                    if (folder.ShowDialog(owner) == true) callback.Continue(new List<string> { folder.FolderName });
                    else callback.Cancel();
                    return;
                }

                var filter = EnginePolicies.BuildFileFilter(filters, extensions, Loc.T("Desteklenen dosyalar"), Loc.T("Tüm dosyalar"));
                var initialDir = "";
                var fileName = "";
                if (!string.IsNullOrWhiteSpace(defaultFilePath))
                {
                    try
                    {
                        if (Directory.Exists(defaultFilePath)) initialDir = defaultFilePath;
                        else { initialDir = Path.GetDirectoryName(defaultFilePath) ?? ""; fileName = Path.GetFileName(defaultFilePath); }
                    }
                    catch { }
                }
                if (kind == 3)
                {
                    var dlg = new Microsoft.Win32.SaveFileDialog { Title = string.IsNullOrWhiteSpace(title) ? "" : title, FileName = fileName, Filter = filter, OverwritePrompt = true };
                    if (initialDir.Length > 0 && Directory.Exists(initialDir)) dlg.InitialDirectory = initialDir;
                    if (dlg.ShowDialog(owner) == true) callback.Continue(new List<string> { dlg.FileName });
                    else callback.Cancel();
                }
                else
                {
                    var dlg = new Microsoft.Win32.OpenFileDialog { Title = string.IsNullOrWhiteSpace(title) ? "" : title, Multiselect = kind == 1, Filter = filter, CheckFileExists = true };
                    if (initialDir.Length > 0 && Directory.Exists(initialDir)) dlg.InitialDirectory = initialDir;
                    if (dlg.ShowDialog(owner) == true) callback.Continue(dlg.FileNames.ToList());
                    else callback.Cancel();
                }
            }
            catch { try { callback.Cancel(); } catch { } }
            finally { if (panel is not null) panel.KeepOpen = false; }
        });
        return true;
    }
}

/// <summary>HTTP kimlik doğrulama (401 / proxy) istemi: kullanıcı adı ve parola sorar; hiçbir yere kaydedilmez.</summary>
internal static class VetraAuthPrompt
{
    public static (string User, string Pass)? Ask(Window? owner, string host, int port, string realm, bool isProxy)
    {
        var win = new Window
        {
            Title = Loc.T("Giriş gerekli"), Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        if (owner is not null && owner.IsVisible) win.Owner = owner;
        try { win.Style = (Style)Application.Current.FindResource("AppWindow"); } catch { }
        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
        var what = isProxy ? Loc.T("Ara sunucu (proxy)") : Loc.T("Site");
        panel.Children.Add(new TextBlock
        {
            Text = Loc.Fmt("{0} {1}:{2} kullanıcı adı ve parola istiyor.", what, host, port) + (string.IsNullOrWhiteSpace(realm) ? "" : "\n“" + realm + "”"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
        });
        panel.Children.Add(new TextBlock { Text = Loc.T("Bilgiler yalnızca bu siteye gönderilir ve kaydedilmez."), FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var user = new TextBox { Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(8, 6, 8, 6) };
        var pass = new PasswordBox { Margin = new Thickness(0, 0, 0, 14), Padding = new Thickness(8, 6, 8, 6) };
        System.Windows.Automation.AutomationProperties.SetName(user, Loc.T("Kullanıcı adı"));
        System.Windows.Automation.AutomationProperties.SetName(pass, Loc.T("Parola"));
        panel.Children.Add(new TextBlock { Text = Loc.T("Kullanıcı adı"), Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(user);
        panel.Children.Add(new TextBlock { Text = Loc.T("Parola"), Margin = new Thickness(0, 0, 0, 4) });
        panel.Children.Add(pass);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = Loc.T("Giriş yap"), IsDefault = true, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Loc.T("İptal"), IsCancel = true, Padding = new Thickness(16, 6, 16, 6) };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        win.Content = panel;
        var accepted = false;
        ok.Click += (_, _) => { accepted = true; win.Close(); };
        win.Loaded += (_, _) => user.Focus();
        win.ShowDialog();
        return accepted ? (user.Text, pass.Password) : null;
    }
}

/// <summary>Geçersiz / kendinden imzalı sertifika: varsayılan "hayır" olan bir uyarıyla sorulur; "evet" yalnızca bu oturumda o alan adı için geçerlidir.</summary>
internal static class VetraCertTrust
{
    private static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, List<IRequestCallback>> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    public static void Decide(VetraWebCore core, string host, CefErrorCode code, IRequestCallback callback)
    {
        lock (Gate)
        {
            if (code != CefErrorCode.CertRevoked && Allowed.Contains(host)) { callback.Continue(true); return; }
            if (Pending.TryGetValue(host, out var list)) { list.Add(callback); return; }
            Pending[host] = new List<IRequestCallback> { callback };
        }
        core.InvokeOnUi(() =>
        {
            var yes = false;
            try
            {
                if (code == CefErrorCode.CertRevoked)
                    // Sertifika çalındığı ya da yanlış verildiği için iptal edilmiştir: devam etme seçeneği yok.
                    Msg.Show(core.OwnerWindow, Loc.Fmt("{0} sitesine artık güvenilmiyor: kimliği iptal edilmiş. Karşınızdaki, sitenin kendisi olmayabilir. Güvenliğiniz için açılmadı.", host),
                        Loc.T("Güvenlik uyarısı"), MessageBoxButton.OK, MessageBoxImage.Warning);
                else
                {
                    var text = Loc.Fmt("{0} sitesinin gerçekten o site olduğu doğrulanamadı.\n\nBuraya yazacağınız şifreleri ve kişisel bilgileri başkası görebilir. Emin değilseniz girmeyin. Yine de girilsin mi?\n\n(Hata adı: {1})", host, code.ToString());
                    yes = Msg.Show(core.OwnerWindow, text, Loc.T("Güvenlik uyarısı"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
                }
            }
            catch { }
            List<IRequestCallback> waiting;
            lock (Gate)
            {
                if (yes) Allowed.Add(host);
                waiting = Pending[host];
                Pending.Remove(host);
            }
            foreach (var cb in waiting) { try { cb.Continue(yes); } catch { } }
        });
    }
}

/// <summary>Sayfaların alert / confirm / prompt ve "sayfadan ayrılınsın mı" pencereleri: hangi sitenin konuştuğu görünür; Vetra temalı.</summary>
internal sealed class VetraCefJsDialogHandler : JsDialogHandler
{
    private readonly VetraWebCore _core;
    public VetraCefJsDialogHandler(VetraWebCore core) => _core = core;

    protected override bool OnJSDialog(IWebBrowser chromiumWebBrowser, IBrowser browser, string originUrl, CefJsDialogType dialogType, string messageText, string defaultPromptText, IJsDialogCallback callback, ref bool suppressMessage)
    {
        var host = "";
        try { host = new Uri(originUrl).Host; } catch { }
        var caption = host.Length > 0 ? Loc.Fmt("{0} sitesi şunu diyor", host) : Loc.T("Sayfa şunu diyor");
        _core.InvokeOnUi(() =>
        {
            try
            {
                var owner = _core.OwnerWindow;
                switch (dialogType)
                {
                    case CefJsDialogType.Alert:
                        Msg.Show(owner, messageText ?? "", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                        callback.Continue(true);
                        break;
                    case CefJsDialogType.Confirm:
                        callback.Continue(Msg.Show(owner, messageText ?? "", caption, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK);
                        break;
                    default:
                        var text = VetraPromptDialog.Ask(owner, caption, messageText ?? "", defaultPromptText ?? "");
                        callback.Continue(text is not null, text ?? "");
                        break;
                }
            }
            catch { try { callback.Continue(false); } catch { } }
        });
        return true;
    }

    protected override bool OnBeforeUnloadDialog(IWebBrowser chromiumWebBrowser, IBrowser browser, string messageText, bool isReload, IJsDialogCallback callback)
    {
        // Sekme kapatılıyor: kullanıcıya zaten soruldu. Yeniden sorulursa sahipsiz bir pencere açılır ve Vetra onun yanıtını bekleyip kapanmazdı.
        if (_core.IsDisposed) { callback.Continue(true); return true; }
        _core.InvokeOnUi(() =>
        {
            try
            {
                var leave = Msg.Show(_core.OwnerWindow, Loc.T("Bu sayfadan ayrılmak istiyor musunuz?\nYaptığınız değişiklikler kaydedilmeyebilir."),
                    isReload ? Loc.T("Sayfa yenilensin mi?") : Loc.T("Sayfadan ayrıl"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
                callback.Continue(leave);
            }
            catch { try { callback.Continue(true); } catch { } }
        });
        return true;
    }
}

internal static class VetraPromptDialog
{
    public static string? Ask(Window? owner, string caption, string message, string defaultText)
    {
        var win = new Window
        {
            Title = caption, Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
        };
        if (owner is not null && owner.IsVisible) win.Owner = owner;
        try { win.Style = (Style)Application.Current.FindResource("AppWindow"); } catch { }
        var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 20) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var box = new TextBox { Text = defaultText, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 14) };
        System.Windows.Automation.AutomationProperties.SetName(box, message);
        panel.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var ok = new Button { Content = Loc.T("Tamam"), IsDefault = true, Padding = new Thickness(16, 6, 16, 6), Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = Loc.T("İptal"), IsCancel = true, Padding = new Thickness(16, 6, 16, 6) };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        win.Content = panel;
        string? result = null;
        ok.Click += (_, _) => { result = box.Text; win.Close(); };
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.ShowDialog();
        return result;
    }
}
