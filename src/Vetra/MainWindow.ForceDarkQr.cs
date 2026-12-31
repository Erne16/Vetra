using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vetra.Cef;

namespace Vetra;

public partial class MainWindow
{
    // ---------------------------------------------------------------- Site bazlı koyu mod (Force Dark)

    private void UpdatePageActionButtons()
    {
        var url = CurrentCore?.Source;
        var web = IsWebAddress(url);
        AddrDarkBtn.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
        AddrQrBtn.Visibility = web ? Visibility.Visible : Visibility.Collapsed;
        if (!web) return;

        var active = _prefs.IsForceDarkFor(HostOf(url));
        if (active)
        {
            AddrDarkIcon.Fill = (Brush)FindResource("Accent");
            AddrDarkBtn.ToolTip = Loc.T("Bu siteyi koyu göstermeyi bırak");
        }
        else
        {
            AddrDarkIcon.ClearValue(System.Windows.Shapes.Shape.FillProperty);
            AddrDarkBtn.ToolTip = Loc.T("Bu siteyi koyu göster");
        }
    }

    private async Task ApplyForceDarkAsync(VetraWebCore core, string? url = null)
    {
        var host = HostOf(url ?? core.Source);
        var enabled = host is not null && _prefs.IsForceDarkFor(host);
        try
        {
            await core.CallDevToolsProtocolMethodAsync("Emulation.setAutoDarkModeOverride", enabled ? "{\"enabled\":true}" : "{}");
        }
        catch { }
    }

    private void AddrDark_Click(object sender, RoutedEventArgs e) => ToggleForceDarkCurrentSite();

    private async void ToggleForceDarkCurrentSite()
    {
        var url = CurrentCore?.Source;
        var host = HostOf(url);
        if (host is null) return;

        var next = !_prefs.IsForceDarkFor(host);
        _prefs.SetForceDarkFor(host, next);
        try { _prefs.Save(); } catch { }

        foreach (var tab in _tabs.ToList())
        {
            if (tab.View.CoreWebView2 is { } core && string.Equals(HostOf(core.Source), host, StringComparison.OrdinalIgnoreCase))
                await ApplyForceDarkAsync(core);
        }

        UpdatePageActionButtons();
        ShowToast(next ? Loc.Fmt("{0} artık koyu gösterilecek.", host) : Loc.Fmt("{0} artık kendi renkleriyle gösterilecek.", host));
    }

    // ---------------------------------------------------------------- Yerel QR kod paylaşımı

    private void AddrQr_Click(object sender, RoutedEventArgs e)
    {
        if (PopupWindow.JustClosed(AddrQrBtn)) return;
        _ = ShowQrPopupAsync(AddrQrBtn);
    }

    private async Task ShowQrPopupAsync(FrameworkElement anchor)
    {
        var url = CurrentCore?.Source;
        if (!IsWebAddress(url)) return;

        Brush Res(string k) => (Brush)FindResource(k);
        PopupWindow? popup = null;
        var root = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };

        root.Children.Add(new TextBlock
        {
            Text = Loc.T("QR kod"),
            FontSize = 18,
            FontWeight = FontWeights.SemiBold,
            Foreground = Res("Fg"),
        });
        root.Children.Add(new TextBlock
        {
            Text = Loc.T("Telefonla tarayıp bu sayfayı anında açın."),
            FontSize = 12.5,
            Foreground = Res("FgMuted"),
            Margin = new Thickness(0, 2, 0, 12),
            TextWrapping = TextWrapping.Wrap,
        });

        var image = new Image
        {
            Width = 220,
            Height = 220,
            Stretch = Stretch.Uniform,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);

        var card = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = image,
        };
        root.Children.Add(card);

        var errText = new TextBlock
        {
            Text = Loc.T("Bu sayfanın adresi karekod için çok uzun."),
            Foreground = Res("Warn"),
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        root.Children.Add(errText);

        var box = new TextBox
        {
            Text = url,
            Margin = new Thickness(0, 12, 0, 10),
            FontSize = 12.5,
            Padding = new Thickness(10, 7, 10, 7),
            MaxLength = QrCode.MaxBytes,
        };
        System.Windows.Automation.AutomationProperties.SetName(box, Loc.T("QR kod"));
        root.Children.Add(box);

        QrMatrix? currentMatrix = null;
        void RefreshQr()
        {
            currentMatrix = QrCode.Encode((box.Text ?? "").Trim());
            if (currentMatrix is null)
            {
                image.Source = null;
                card.Visibility = Visibility.Collapsed;
                errText.Visibility = string.IsNullOrWhiteSpace(box.Text) ? Visibility.Collapsed : Visibility.Visible;
            }
            else
            {
                image.Source = RenderQrBitmap(currentMatrix, modulePx: 8, quiet: 4);
                card.Visibility = Visibility.Visible;
                errText.Visibility = Visibility.Collapsed;
            }
        }
        box.TextChanged += (_, _) => RefreshQr();
        RefreshQr();

        var saveBtn = new Button
        {
            Content = Loc.T("Resim olarak kaydet"),
            Padding = new Thickness(14, 7, 14, 7),
            Margin = new Thickness(0, 0, 8, 0),
        };
        saveBtn.Click += (_, _) =>
        {
            if (currentMatrix is null) return;
            var host = HostOf((box.Text ?? "").Trim()) ?? "qr";
            var safe = string.Concat(host.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = Loc.T("Resim olarak kaydet"),
                Filter = "PNG (*.png)|*.png",
                FileName = (safe.Length > 0 ? safe : "qr") + ".png",
            };
            bool? saved;
            if (popup is not null) popup.KeepOpen = true;
            try { saved = dlg.ShowDialog(this); }
            finally { if (popup is not null) popup.KeepOpen = false; }
            if (saved != true) return;
            try
            {
                var bmp = RenderQrBitmap(currentMatrix, modulePx: 12, quiet: 4);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(dlg.FileName);
                enc.Save(fs);
                popup?.CloseOnce();
                ShowToast("QR kod kaydedildi.");
            }
            catch { }
        };

        var copyBtn = new Button
        {
            Content = Loc.T("Bağlantıyı kopyala"),
            Style = (Style)FindResource("PrimaryButton"),
            Padding = new Thickness(14, 7, 14, 7),
        };
        copyBtn.Click += (_, _) =>
        {
            var txt = (box.Text ?? "").Trim();
            if (txt.Length == 0) return;
            try { Clipboard.SetText(txt); } catch { }
            popup?.CloseOnce();
            ShowToast("Adres kopyalandı.");
        };

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        actions.Children.Add(saveBtn);
        actions.Children.Add(copyBtn);
        root.Children.Add(actions);

        popup = new PopupWindow(this, anchor, root, 330);
        await popup.ShowAsync();
    }

    private static BitmapSource RenderQrBitmap(QrMatrix qr, int modulePx = 8, int quiet = 4)
    {
        var modules = qr.Size + quiet * 2;
        var px = modules * modulePx;
        var stride = px * 4;
        var buf = new byte[stride * px];
        Array.Fill(buf, (byte)255); // beyaz arka plan

        for (var r = 0; r < qr.Size; r++)
        {
            for (var c = 0; c < qr.Size; c++)
            {
                if (!qr[r, c]) continue;
                var y0 = (r + quiet) * modulePx;
                var x0 = (c + quiet) * modulePx;
                for (var dy = 0; dy < modulePx; dy++)
                {
                    var rowOff = (y0 + dy) * stride + x0 * 4;
                    for (var dx = 0; dx < modulePx; dx++)
                    {
                        var i = rowOff + dx * 4;
                        buf[i] = 0;     // B
                        buf[i + 1] = 0; // G
                        buf[i + 2] = 0; // R
                        buf[i + 3] = 255;
                    }
                }
            }
        }

        var wb = new WriteableBitmap(px, px, 96, 96, PixelFormats.Bgra32, null);
        wb.WritePixels(new Int32Rect(0, 0, px, px), buf, stride, 0);
        wb.Freeze();
        return wb;
    }
}
