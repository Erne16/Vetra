using System.Windows;
using System.Windows.Controls;

namespace Vetra;

/// <summary>
/// Sekme şeridi paneli: az sekmede her biri en fazla MaxTabWidth genişliğinde, çok sekmede hepsi
/// sığacak şekilde daralır (en az MinTabWidth), böylece "+" düğmesi hiçbir zaman dışarıda kalmaz.
/// </summary>
public sealed class TabStripPanel : Panel
{
    public TabStripPanel()
    {
        void Changed() => Dispatcher.BeginInvoke(new Action(() => { InvalidateMeasure(); InvalidateArrange(); }));
        Loaded += (_, _) => ThemeManager.TabMaxWidthChanged += Changed;
        Unloaded += (_, _) => ThemeManager.TabMaxWidthChanged -= Changed;
    }

    public double MaxTabWidth { get; set; } = double.NaN;
    private double Max => double.IsNaN(MaxTabWidth) ? ThemeManager.TabMaxWidth : MaxTabWidth;
    public double MinTabWidth { get; set; } = 46;

    private double TabWidth(double available, int count)
    {
        if (count == 0) return 0;
        if (double.IsInfinity(available)) return Max;
        return Math.Max(MinTabWidth, Math.Min(Max, available / count));
    }

    public double PinnedWidth { get; set; } = 48;

    private static bool IsPinned(UIElement child) => child is FrameworkElement { DataContext: BrowserTab { IsPinned: true } };
    private static bool IsVisibleChild(UIElement child) => child.Visibility != Visibility.Collapsed;

    /// <summary>Sabitlenmiş sekmeler dar ve sabit genişlikte; geri kalan alan diğer sekmelere bölünür.</summary>
    private (double Pinned, double Normal) Widths(double available)
    {
        var visible = InternalChildren.Cast<UIElement>().Where(IsVisibleChild).ToList();
        var pinned = visible.Count(IsPinned);
        var normal = visible.Count - pinned;
        var rest = double.IsInfinity(available) ? available : Math.Max(0, available - pinned * PinnedWidth);
        return (PinnedWidth, TabWidth(rest, normal));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var (pw, nw) = Widths(availableSize.Width);
        double h = 0, total = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (!IsVisibleChild(child)) { child.Measure(new Size(0, 0)); continue; }
            var w = IsPinned(child) ? pw : nw;
            child.Measure(new Size(w, availableSize.Height));
            h = Math.Max(h, child.DesiredSize.Height);
            total += w;
        }
        return new Size(total, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (pw, nw) = Widths(finalSize.Width);
        var x = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            if (!IsVisibleChild(child)) { child.Arrange(new Rect(0, 0, 0, 0)); continue; }
            var w = IsPinned(child) ? pw : nw;
            child.Arrange(new Rect(x, 0, w, finalSize.Height));
            x += w;
        }
        return finalSize;
    }
}
