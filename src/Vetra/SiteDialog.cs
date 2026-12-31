using System.Windows;
using System.Windows.Controls;

namespace Vetra;

/// <summary>Ana sayfaya kısayol eklemek için küçük bir pencere: site adresi ve (isteğe bağlı) ad.</summary>
public static class SiteDialog
{
    /// <param name="edit">Verilirse o kısayol değiştirilir; yoksa yenisi eklenir.</param>
    public static SiteShortcut? Ask(Window? owner, SiteShortcut? edit = null)
    {
        var url = new TextBox { Margin = new Thickness(0, 6, 0, 12), Text = edit?.Url ?? "" };
        var title = new TextBox { Margin = new Thickness(0, 6, 0, 0), Text = edit?.Title ?? "" };
        System.Windows.Automation.AutomationProperties.SetName(url, "Site adresi");
        System.Windows.Automation.AutomationProperties.SetName(title, "Kısayol adı");
        var error = new TextBlock { Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("Danger"), Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        var ok = new Button { Content = Loc.T(edit is null ? "Ekle" : "Kaydet"), IsDefault = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 16, 8, 0) };
        var cancel = new Button { Content = Loc.T("Vazgeç"), IsCancel = true, Padding = new Thickness(22, 8, 22, 8), Margin = new Thickness(0, 16, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var muted = (System.Windows.Media.Brush)Application.Current.FindResource("FgMuted");
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = Loc.T("Site adresi"), Foreground = muted });
        panel.Children.Add(url);
        panel.Children.Add(new TextBlock { Text = Loc.T("Ad (isteğe bağlı)"), Foreground = muted });
        panel.Children.Add(title);
        panel.Children.Add(error);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = Loc.T(edit is null ? "Siteyi ana sayfaya ekle" : "Kısayolu düzenle"), Content = panel, Width = 420, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            Owner = owner, WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, Style = (Style)Application.Current.FindResource("AppWindow"),
        };

        SiteShortcut? result = null;
        ok.Click += (_, _) =>
        {
            var address = Normalize(url.Text);
            if (address is null) { error.Text = Loc.T("Geçerli bir site adresi yazın (ör. youtube.com)."); error.Visibility = Visibility.Visible; return; }
            var name = title.Text.Trim();
            if (name.Length == 0) name = new Uri(address).Host.Replace("www.", "");
            result = new SiteShortcut { Title = name.Length > 40 ? name[..40] : name, Url = address };
            window.DialogResult = true;
        };
        window.Loaded += (_, _) => { var first = edit is null ? url : title; first.Focus(); first.SelectAll(); };
        window.ShowDialog();
        return result;
    }

    /// <summary>"youtube.com" gibi girdiyi https adresine çevirir; yalnızca http/https kabul edilir.</summary>
    public static string? Normalize(string? input)
    {
        var text = (input ?? "").Trim();
        if (text.Length == 0 || text.Length > 2000 || text.Any(char.IsWhiteSpace)) return null;
        if (!text.Contains("://")) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        return uri.Host.Contains('.') || uri.Host == "localhost" ? uri.AbsoluteUri : null;
    }
}
