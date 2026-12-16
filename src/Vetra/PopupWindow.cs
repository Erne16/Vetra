using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Vetra;

/// <summary>
/// Araç çubuğundaki bir düğmenin altında açılan küçük, kenarlıksız açılır pencere (popup).
/// Modal çalışır (çağıran kod kapanana kadar bekler), başka yere tıklanınca kapanır.
/// </summary>
public sealed class PopupWindow : Window
{
    private readonly FrameworkElement _anchor;
    private bool _closing;

    /// <summary>Windows Hello PIN penceresi açıkken panel kapanmasın.</summary>
    public bool KeepOpen { get; set; }

    public PopupWindow(Window owner, FrameworkElement anchor, UIElement content, double width)
    {
        _anchor = anchor;
        Owner = owner;
        Width = width;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;

        var card = new Border
        {
            Background = (Brush)Application.Current.FindResource("BgRaised"),
            BorderBrush = (Brush)Application.Current.FindResource("Border"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Margin = new Thickness(0),
            Padding = new Thickness(0),
            Child = content,
        };
        System.Windows.Documents.TextElement.SetForeground(card, (Brush)Application.Current.FindResource("Fg"));
        Content = card;

        Loaded += (_, _) => { Place(); AnimateIn(card); };
        Deactivated += (_, _) => { if (!KeepOpen) CloseOnce(); };
        // Panel kapanınca imleç uygulamanın içindeyse (düğmeye, sayfaya ya da başlık çubuğuna tıklandıysa) uygulama öne alınır;
        // yoksa Windows sıradaki pencereyi (başka bir uygulamayı) etkinleştirip Vetra'yı arkaya atabiliyordu.
        Closed += (_, _) => KeepOwnerInFront();
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { CloseOnce(); e.Handled = true; } };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    private void KeepOwnerInFront()
    {
        var owner = Owner;
        if (owner is null) return;
        Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            try
            {
                if (!owner.IsVisible || owner.WindowState == WindowState.Minimized || owner.IsActive) return;
                if (!GetCursorPos(out var p)) return;
                var source = PresentationSource.FromVisual(owner);
                var dip = source?.CompositionTarget?.TransformFromDevice.Transform(new Point(p.X, p.Y)) ?? new Point(p.X, p.Y);
                var inside = dip.X >= owner.Left && dip.X <= owner.Left + owner.ActualWidth && dip.Y >= owner.Top && dip.Y <= owner.Top + owner.ActualHeight;
                if (inside) owner.Activate();
            }
            catch { }
        });
    }

    private static FrameworkElement? _lastAnchor;
    private static DateTime _lastClosedUtc;

    /// <summary>
    /// Aynı düğmeye tekrar basmak paneli kapatır (açık panel, düğmeye tıklanınca zaten odağı kaybedip kapanmıştır;
    /// hemen ardından gelen tıklama yeniden açmasın).
    /// </summary>
    public static bool JustClosed(FrameworkElement anchor)
        => ReferenceEquals(_lastAnchor, anchor) && DateTime.UtcNow - _lastClosedUtc < TimeSpan.FromMilliseconds(300);

    /// <summary>Paneli modal olmadan açar (dışarı tıklayınca kapanır); kapanınca tamamlanan görev döner.</summary>
    public Task ShowAsync()
    {
        var done = new TaskCompletionSource();
        Closed += (_, _) => { _lastAnchor = _anchor; _lastClosedUtc = DateTime.UtcNow; done.TrySetResult(); };
        Show();
        Activate();
        return done.Task;
    }

    public void CloseOnce()
    {
        if (_closing) return;
        _closing = true;
        var reactivate = IsActive && Owner is { IsVisible: true };
        try { Close(); } catch { /* zaten kapanmış olabilir */ }
        if (reactivate) try { Owner?.Activate(); } catch { }
    }

    /// <summary>Düğmenin sağ kenarına hizalı, hemen altında; ekrandan taşarsa içeri çekilir.</summary>
    private void Place()
    {
        try
        {
            var source = PresentationSource.FromVisual(_anchor);
            var toDip = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var topLeft = toDip.Transform(_anchor.PointToScreen(new Point(0, 0)));
            var bottomRight = toDip.Transform(_anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight)));
            var work = SystemParameters.WorkArea;
            Left = Math.Clamp(bottomRight.X - ActualWidth, work.Left, Math.Max(work.Left, work.Right - ActualWidth));
            Top = Math.Min(bottomRight.Y + 4, Math.Max(work.Top, work.Bottom - ActualHeight));
        }
        catch { /* yerleştirilemezse varsayılan konum */ }
    }

    private void AnimateIn(UIElement card)
    {
        if (!AppState.Settings.Animations) return;
        card.Opacity = 0;
        card.RenderTransform = new TranslateTransform(0, -6);
        card.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(1, TimeSpan.FromMilliseconds(130)));
        ((TranslateTransform)card.RenderTransform).BeginAnimation(TranslateTransform.YProperty,
            new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(150))
            { EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut } });
    }
}
