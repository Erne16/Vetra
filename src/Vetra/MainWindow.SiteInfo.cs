using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Vetra;

/// <summary>Adres çubuğundaki kilit/uyarı simgesine tıklayınca: bağlantı durumu, sertifika ayrıntısı ve site kısayolları.</summary>
public partial class MainWindow
{
    private void SecurityIcon_Click(object sender, MouseButtonEventArgs e)
    {
        if (CurrentCore is null || !IsWebAddress(CurrentCore.Source)) return;
        e.Handled = true;
        _ = ShowSiteInfoAsync();
    }

    private async Task ShowSiteInfoAsync()
    {
        if (CurrentCore is not { } core) return;
        var src = core.Source;
        var https = src.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        var origin = VaultEntry.OriginOf(src);
        var host = HostOf(src) ?? "";
        System.Windows.Media.Brush Res(string k) => (System.Windows.Media.Brush)FindResource(k);

        string? subject = null, issuer = null, validity = null, thumb = null;
        if (https && origin.Length > 0)
        {
            try
            {
                var json = await core.CallDevToolsProtocolMethodAsync("Network.getCertificate", JsonSerializer.Serialize(new { origin }));
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("tableNames", out var names) && names.GetArrayLength() > 0)
                {
                    using var cert = new X509Certificate2(Convert.FromBase64String(names[0].GetString() ?? ""));
                    subject = cert.GetNameInfo(X509NameType.SimpleName, false);
                    issuer = cert.GetNameInfo(X509NameType.SimpleName, true);
                    validity = $"{cert.NotBefore:yyyy-MM-dd} → {cert.NotAfter:yyyy-MM-dd}";
                    thumb = cert.Thumbprint;
                }
            }
            catch { /* sertifika okunamadı: yalnızca durum gösterilir */ }
        }

        var win = new Window
        {
            Title = Loc.T("Site bilgisi"), Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Style = (Style)FindResource("AppWindow"),
        };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = host, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = Res("Fg") });
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T(https ? "Bağlantı güvenli" : "Bağlantı güvenli değil: bu sayfaya yazdıklarınız okunabilir"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 12), Foreground = https ? Res("FgMuted") : Res("Warn"),
        });
        void Row(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) }); g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new TextBlock { Text = Loc.T(label), Foreground = Res("FgMuted") });
            var v = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Foreground = Res("Fg") }; Grid.SetColumn(v, 1); g.Children.Add(v);
            panel.Children.Add(g);
        }
        Row("Kime ait", subject); Row("Onaylayan", issuer); Row("Geçerli olduğu günler", validity); Row("Kimlik numarası", thumb);
        if (https && subject is null) panel.Children.Add(new TextBlock { Text = Loc.T("Sitenin kimliği okunamadı."), Foreground = Res("FgDim"), Margin = new Thickness(0, 2, 0, 0) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 0) };
        Button B(string text, Action a) { var b = new Button { Content = Loc.T(text), Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 0) }; b.Click += (_, _) => { win.Close(); a(); }; return b; }
        buttons.Children.Add(B("Site izinleri", ShowSitePermissions));
        buttons.Children.Add(B("Bu sitenin kayıtları", () => _ = ShowSiteCookiesAsync()));
        buttons.Children.Add(B("Nerelere bağlandı", ShowXray));
        panel.Children.Add(buttons);
        win.Content = panel;
        win.ShowDialog();
    }
}
