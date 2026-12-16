using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Vetra;

/// <summary>
/// MessageBox yerine uygulamanın kendi temasında onay/uyarı penceresi: metin ve başlık geçerli dile çevrilir (Loc.T).
/// Windows'un eski görünümlü kutusu yerine her yerde aynı kart, renk, köşe ve düğme dili kullanılır (bkz. docs/DESIGN.md).
/// </summary>
public static class Msg
{
    public static MessageBoxResult Show(string text, string caption = "", MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
        => Show(null, text, caption, button, icon, defaultResult);

    public static MessageBoxResult Show(Window? owner, string text, string caption = "", MessageBoxButton button = MessageBoxButton.OK, MessageBoxImage icon = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None)
    {
        text = Loc.T(text); caption = Loc.T(caption);
        try
        {
            if (Application.Current is null || Application.Current.Resources["BgRaised"] is null)
                return owner is null ? MessageBox.Show(text, caption, button, icon, defaultResult) : MessageBox.Show(owner, text, caption, button, icon, defaultResult);
            return Dialog(owner, text, caption, button, icon, defaultResult);
        }
        catch
        {
            // Tema yüklenemediyse (çok erken bir hata) sistem kutusuna düş: hata iletisi hiçbir zaman yutulmaz.
            return owner is null ? MessageBox.Show(text, caption, button, icon, defaultResult) : MessageBox.Show(owner, text, caption, button, icon, defaultResult);
        }
    }

    private static MessageBoxResult Dialog(Window? owner, string text, string caption, MessageBoxButton buttons, MessageBoxImage icon, MessageBoxResult defaultResult)
    {
        static object Res(string key) => Application.Current.FindResource(key);
        var hostPopup = owner as PopupWindow;
        var dialogOwner = hostPopup is not null ? hostPopup.Owner : owner;
        if (dialogOwner is not null && (!dialogOwner.IsVisible || dialogOwner.WindowState == WindowState.Minimized)) dialogOwner = null;
        if (hostPopup is not null) hostPopup.KeepOpen = true;
        try
        {

        var result = buttons switch { MessageBoxButton.YesNo => MessageBoxResult.No, MessageBoxButton.YesNoCancel => MessageBoxResult.Cancel, MessageBoxButton.OKCancel => MessageBoxResult.Cancel, _ => MessageBoxResult.OK };
        var win = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height, Width = 448,
            ShowInTaskbar = dialogOwner is null, Topmost = dialogOwner is null,
            Owner = dialogOwner, WindowStartupLocation = dialogOwner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"), FontSize = 13, UseLayoutRounding = true,
            Title = string.IsNullOrEmpty(caption) ? "Vetra" : caption,
        };

        var (iconKey, iconBrush) = icon switch
        {
            MessageBoxImage.Warning => ("IconWarning", "Warn"),
            MessageBoxImage.Error => ("IconWarning", "Danger"),
            MessageBoxImage.Question => ("IconInfo", "Accent"),
            MessageBoxImage.Information => ("IconInfo", "Accent"),
            _ => ("", ""),
        };

        var body = new StackPanel { Margin = new Thickness(24, 22, 24, 20) };
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (iconKey.Length > 0)
        {
            head.Children.Add(new Path { Data = (Geometry)Res(iconKey), Fill = (Brush)Res(iconBrush), Width = 24, Height = 24, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 14, 0) });
        }
        var texts = new StackPanel();
        Grid.SetColumn(texts, 1);
        if (!string.IsNullOrEmpty(caption))
            texts.Children.Add(new TextBlock { Text = caption, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = (Brush)Res("Fg"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        texts.Children.Add(new TextBlock { Text = text, FontSize = 13, Foreground = (Brush)Res(string.IsNullOrEmpty(caption) ? "Fg" : "FgMuted"), TextWrapping = TextWrapping.Wrap, LineHeight = 19 });
        head.Children.Add(texts);
        body.Children.Add(head);

        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        Button Make(string label, MessageBoxResult value, bool primary)
        {
            var b = new Button { Content = Loc.T(label), MinWidth = 88, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 8, 16, 8), IsDefault = primary };
            b.Click += (_, _) => { result = value; win.Close(); };
            row.Children.Add(b);
            return b;
        }
        var first = buttons switch
        {
            MessageBoxButton.YesNo or MessageBoxButton.YesNoCancel => MessageBoxResult.Yes,
            _ => MessageBoxResult.OK,
        };
        // Varsayılan düğme (Enter): çağıranın seçtiği; yoksa olumlu olan. Silme gibi tehlikeli sorularda çağıran "Hayır"ı seçer.
        var primaryResult = defaultResult != MessageBoxResult.None ? defaultResult : first;
        switch (buttons)
        {
            case MessageBoxButton.OK: Make("Tamam", MessageBoxResult.OK, true); break;
            case MessageBoxButton.OKCancel: Make("İptal", MessageBoxResult.Cancel, primaryResult == MessageBoxResult.Cancel); Make("Tamam", MessageBoxResult.OK, primaryResult != MessageBoxResult.Cancel); break;
            case MessageBoxButton.YesNo: Make("Hayır", MessageBoxResult.No, primaryResult == MessageBoxResult.No); Make("Evet", MessageBoxResult.Yes, primaryResult != MessageBoxResult.No); break;
            case MessageBoxButton.YesNoCancel: Make("İptal", MessageBoxResult.Cancel, primaryResult == MessageBoxResult.Cancel); Make("Hayır", MessageBoxResult.No, primaryResult == MessageBoxResult.No); Make("Evet", MessageBoxResult.Yes, primaryResult == MessageBoxResult.Yes); break;
        }
        body.Children.Add(row);

        var card = new Border
        {
            Background = (Brush)Res("BgRaised"), BorderBrush = (Brush)Res("Border"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
            Child = body, Margin = new Thickness(18),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black },
        };
        win.Content = card;
        win.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            result = buttons == MessageBoxButton.OK ? MessageBoxResult.OK : buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : MessageBoxResult.Cancel;
            win.Close();
        };
        win.MouseLeftButtonDown += (_, e) => { if (e.GetPosition(win).Y < 60) { try { win.DragMove(); } catch { } } };
        win.Loaded += (_, _) => { try { win.Activate(); } catch { } };
        win.Closing += (_, _) =>
        {
            var targetOwner = hostPopup is { IsVisible: true } ? (Window)hostPopup : dialogOwner;
            NativeScreen.BringOwnerToFrontBeforeClose(win, targetOwner, forceFocusToOwner: true);
        };
        win.ShowDialog();
        NativeScreen.EnsureOwnerStillInFrontAfterClose(hostPopup is { IsVisible: true } ? hostPopup : dialogOwner, hadOtherVetraPopup: false);
        return result;
        }
        finally
        {
            if (hostPopup is not null) hostPopup.KeepOpen = false;
        }
    }
}
