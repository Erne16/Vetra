using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Vetra;

public partial class MainWindow
{
    // Bağlantının üstüne gelince hedef adresi sol altta gösterir (sahte / oltalama bağlantısını tıklamadan görmek için).
    // Sayfa yerel bir pencere üzerinde çizildiği için çubuk, sayfanın üstüne çıkabilen ayrı bir açılır pencere (Popup) olarak çizilir.
    private Popup? _statusPopup;
    private TextBlock? _statusText;

    private void ShowStatusBubble(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || _fullscreen || !IsActive) { HideStatusBubble(); return; }
        if (_statusPopup is null)
        {
            _statusText = new TextBlock { FontSize = 12, Foreground = (Brush)FindResource("Fg"), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 720 };
            var border = new Border
            {
                Background = (Brush)FindResource("BgRaised"),
                BorderBrush = (Brush)FindResource("Border"),
                BorderThickness = new Thickness(1, 1, 1, 0),
                CornerRadius = new CornerRadius(0, 8, 0, 0),
                Padding = new Thickness(10, 4, 12, 4),
                Child = _statusText,
            };
            _statusPopup = new Popup
            {
                Child = border,
                AllowsTransparency = true,
                StaysOpen = true,
                IsHitTestVisible = false,
                Placement = PlacementMode.Relative,
                PlacementTarget = ContentHost,
                HorizontalOffset = 0,
                PopupAnimation = PopupAnimation.None,
            };
            Deactivated += (_, _) => HideStatusBubble();
        }
        _statusText!.Text = Vetra.Cef.EnginePolicies.ShortenForStatus(text);
        _statusPopup.VerticalOffset = Math.Max(0, ContentHost.ActualHeight - 28);
        _statusPopup.IsOpen = true;
    }

    private void HideStatusBubble()
    {
        if (_statusPopup is { IsOpen: true }) _statusPopup.IsOpen = false;
    }
}
