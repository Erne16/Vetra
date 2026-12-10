using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using ToggleButton = System.Windows.Controls.Primitives.ToggleButton;

namespace Vetra;

/// <summary>
/// Arayüz animasyonları. Ayarlardaki "Animasyonlar" kapalıysa hiçbiri oynamaz, öğeler son hâline anında geçer.
/// </summary>
public static class Anim
{
    public static bool On => AppState.Settings.Animations;

    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    private static DoubleAnimation To(double to, int ms, double? from = null) => new()
    {
        From = from, To = to, Duration = TimeSpan.FromMilliseconds(ms), EasingFunction = Ease,
    };

    /// <summary>Saydamdan görünüre, hafifçe aşağıdan yukarı kayarak belirir.</summary>
    public static void FadeIn(UIElement element, double fromY = 8, int ms = 180)
    {
        if (!On) { element.BeginAnimation(UIElement.OpacityProperty, null); element.Opacity = 1; return; }
        var move = new TranslateTransform(0, fromY);
        element.RenderTransform = move;
        element.BeginAnimation(UIElement.OpacityProperty, To(1, ms, 0));
        move.BeginAnimation(TranslateTransform.YProperty, To(0, ms + 40));
    }

    /// <summary>Küçükten büyüyerek belirir (yeni sekme, menü).</summary>
    public static void Pop(FrameworkElement element, int ms = 170, double fromScale = 0.9)
    {
        if (!On) return;
        var scale = new ScaleTransform(fromScale, fromScale);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = scale;
        element.BeginAnimation(UIElement.OpacityProperty, To(1, ms, 0));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, To(1, ms));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, To(1, ms));
    }

    // ------------------------------------------------------------------ Anahtar düğmesi (ToggleSwitch) topuzu

    private const double KnobTravel = 19;

    /// <summary>Uygulama açılırken bir kez çağrılır: tüm anahtar düğmelerinin topuzu kayarak hareket eder.</summary>
    public static void HookToggles()
    {
        EventManager.RegisterClassHandler(typeof(CheckBox), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => MoveKnob(s, animate: false)));
        // Sayfa görünür olunca da konum doğrulanır (ayar sekmeler arasında gizlenip gösterilir).
        EventManager.RegisterClassHandler(typeof(CheckBox), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((s, _) => MoveKnob(s, animate: false)));
        EventManager.RegisterClassHandler(typeof(CheckBox), ToggleButton.CheckedEvent, new RoutedEventHandler((s, _) => MoveKnob(s, animate: true)));
        EventManager.RegisterClassHandler(typeof(CheckBox), ToggleButton.UncheckedEvent, new RoutedEventHandler((s, _) => MoveKnob(s, animate: true)));
    }

    private static void MoveKnob(object sender, bool animate)
    {
        if (sender is not CheckBox box) return;
        // Gizli (Collapsed) sayfadaki düğmelerin şablonu henüz kurulmamış olabilir: önce kurulur, yoksa topuz yerinde kalırdı.
        box.ApplyTemplate();
        if (box.Template?.FindName("Knob", box) is not Ellipse knob) return;
        if (knob.RenderTransform is not TranslateTransform move || move.IsFrozen) knob.RenderTransform = move = new TranslateTransform();
        var target = box.IsChecked == true ? KnobTravel : 0;
        if (animate && On && box.IsLoaded) move.BeginAnimation(TranslateTransform.XProperty, To(target, 160));
        else { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = target; }
    }
}
