using System.Windows;
using System.Windows.Controls;

namespace Vetra;

/// <summary>
/// Sekme şeridi paneli: az sekmede her biri en fazla MaxTabWidth genişliğinde, çok sekmede hepsi
/// sığacak şekilde daralır (en az MinTabWidth), böylece "+" düğmesi hiçbir zaman dışarıda kalmaz.
/// </summary>
public sealed class TabStripPanel : Panel
{
    public double MaxTabWidth { get; set; } = 230;
    public double MinTabWidth { get; set; } = 46;

    private double TabWidth(double available, int count)
    {
        if (count == 0) return 0;
        if (double.IsInfinity(available)) return MaxTabWidth;
        return Math.Max(MinTabWidth, Math.Min(MaxTabWidth, available / count));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        var w = TabWidth(availableSize.Width, count);
        double h = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(w, availableSize.Height));
            h = Math.Max(h, child.DesiredSize.Height);
        }
        return new Size(w * count, h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var count = InternalChildren.Count;
        var w = TabWidth(finalSize.Width, count);
        var x = 0.0;
        foreach (UIElement child in InternalChildren)
        {
            child.Arrange(new Rect(x, 0, w, finalSize.Height));
            x += w;
        }
        return finalSize;
    }
}
