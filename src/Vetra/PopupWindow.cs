using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Vetra;

/// <summary>
/// Araç çubuğundaki bir düğmenin altında açılan küçük, kenarlıksız açılır pencere (popup).
/// Kapanırken sahip pencerenin (Vetra'nın) başka uygulamaların arkasına düşmesini Win32 Z-sırası ve ertelenmiş kapanışla önler.
/// </summary>
public sealed class PopupWindow : Window
{
    private static PopupWindow? _active;
    private static FrameworkElement? _lastAnchor;
    private static DateTime _lastClosedUtc;

    private readonly FrameworkElement _anchor;
    private bool _closing;
    private bool _dismissing;

    /// <summary>Windows Hello PIN / dosya seçici / onay penceresi açıkken panel kapanmasın.</summary>
    public bool KeepOpen { get; set; }

    /// <param name="hostsBrowser">İçinde web sayfası varsa true: saydam pencerede Windows, motorun kendi penceresini hiç çizmez.</param>
    public PopupWindow(Window owner, FrameworkElement anchor, UIElement content, double width, bool hostsBrowser = false)
    {
        _anchor = anchor;
        Owner = owner;
        Width = width;
        SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = !hostsBrowser;
        Background = hostsBrowser ? (Brush)Application.Current.FindResource("BgRaised") : Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        if (hostsBrowser) SourceInitialized += (_, _) => WindowStyling.Apply(this); // köşeleri Windows yuvarlar
        else Opacity = 0;

        var card = new Border
        {
            Background = (Brush)Application.Current.FindResource("BgRaised"),
            BorderBrush = (Brush)Application.Current.FindResource("Border"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(hostsBrowser ? 0 : 14),
            Margin = new Thickness(0),
            Padding = new Thickness(0),
            Child = content,
        };
        System.Windows.Documents.TextElement.SetForeground(card, (Brush)Application.Current.FindResource("Fg"));
        Content = card;

        Loaded += (_, _) => { Place(); Opacity = 1; if (!hostsBrowser) AnimateIn(card); };
        SizeChanged += (_, _) => { if (IsLoaded && !_closing && !_dismissing) Place(); };
        Deactivated += (_, _) =>
        {
            // Bu panelin açtığı bir pencere öne geçtiyse panel kapanmaz: kapanırsa o pencere de kapanır ve ana pencere kilitli kalırdı.
            if (KeepOpen || _closing || _dismissing || OwnedWindows.Count > 0) return;
            DismissFromDeactivate();
        };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) { CloseOnce(); e.Handled = true; } };
    }

    private void DismissFromDeactivate()
    {
        _dismissing = true;
        _lastAnchor = _anchor;
        _lastClosedUtc = DateTime.UtcNow;
        if (AllowsTransparency) Opacity = 0;
        IsHitTestVisible = false;
        if (ReferenceEquals(_active, this)) _active = null;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Normal, () => CloseOnce());
    }

    /// <summary>
    /// Aynı düğmeye tekrar basmak paneli kapatır (açık panel, düğmeye tıklanınca zaten odağı kaybedip kapanmıştır;
    /// hemen ardından gelen tıklama yeniden açmasın).
    /// </summary>
    public static bool JustClosed(FrameworkElement anchor)
        => ReferenceEquals(_lastAnchor, anchor) && DateTime.UtcNow - _lastClosedUtc < TimeSpan.FromMilliseconds(300);

    /// <summary>Panelin ait olduğu penceredeki sayfaya tıklandı: panel kapanır. Panelin kendi içindeki sayfaya (uzantı) ve onun açtığı listelere tıklamak kapatmaz.</summary>
    public static void CloseForPageClick(IntPtr clickedWindow)
    {
        if (_active is not { KeepOpen: false } open || open._closing || open._dismissing || open.OwnedWindows.Count > 0) return;
        if (open.Owner is { } owner && new System.Windows.Interop.WindowInteropHelper(owner).Handle == clickedWindow) open.DismissFromDeactivate();
    }

    /// <summary>Paneli modal olmadan açar (dışarı tıklayınca kapanır); kapanınca tamamlanan görev döner.</summary>
    public Task ShowAsync()
    {
        var previous = _active;
        if (previous is not null && !ReferenceEquals(previous, this))
            previous.CloseOnce(suppressReactivate: true);

        _active = this;
        var done = new TaskCompletionSource();
        Closed += (_, _) =>
        {
            if (ReferenceEquals(_active, this)) _active = null;
            _lastAnchor = _anchor;
            _lastClosedUtc = DateTime.UtcNow;
            done.TrySetResult();
        };

        Place();
        Show();
        Activate();
        return done.Task;
    }

    public void CloseOnce(bool suppressReactivate = false)
    {
        if (_closing) return;
        _closing = true;
        _dismissing = true;
        _lastAnchor = _anchor;
        _lastClosedUtc = DateTime.UtcNow;

        var owner = Owner;
        var wasActive = IsActive;
        if (ReferenceEquals(_active, this)) _active = null;

        if (!suppressReactivate)
            NativeScreen.BringOwnerToFrontBeforeClose(this, owner, forceFocusToOwner: wasActive);

        try { Close(); } catch { /* zaten kapanmış olabilir */ }

        if (!suppressReactivate)
            NativeScreen.EnsureOwnerStillInFrontAfterClose(owner, hadOtherVetraPopup: _active is not null);
    }

    /// <summary>Düğmenin sağ kenarına hizalı, hemen altında; bulunduğu monitörün çalışma alanına sığdırılır.</summary>
    private void Place()
    {
        try
        {
            var work = WindowStyling.GetMonitorWorkArea(Owner ?? this);
            MaxHeight = Math.Max(200, work.Height - 24);

            var source = PresentationSource.FromVisual(_anchor);
            var toDip = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var bottomRight = toDip.Transform(_anchor.PointToScreen(new Point(_anchor.ActualWidth, _anchor.ActualHeight)));
            var w = ActualWidth > 0 ? ActualWidth : Width;
            var h = ActualHeight;

            Left = Math.Clamp(bottomRight.X - w, work.Left, Math.Max(work.Left, work.Right - w));
            Top = h > 0
                ? Math.Clamp(bottomRight.Y + 4, work.Top, Math.Max(work.Top, work.Bottom - h))
                : Math.Max(work.Top, bottomRight.Y + 4);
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
