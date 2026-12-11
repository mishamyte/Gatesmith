namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// Tabs in one row, as equal as their labels allow: a tab wider than an equal share keeps its own width, and the
/// others share the rest equally, so a long word ("Налаштування") fits a small phone without shrinking every label.
/// Hidden tabs take no place.
/// </summary>
public sealed class TabStrip : Panel
{
    /// <summary>The tabs shown at the last measure, and their widths unconstrained: arrange shares those.</summary>
    private List<Control> tabs = [];
    private double[] natural = [];

    protected override Size MeasureOverride(Size availableSize)
    {
        tabs = [.. Children.Where(c => c.IsVisible)];
        natural = [.. tabs.Select(c =>
        {
            c.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            return c.DesiredSize.Width;
        })];
        if (double.IsInfinity(availableSize.Width))
        {
            return new Size(natural.Sum(), tabs.Count == 0 ? 0 : tabs.Max(c => c.DesiredSize.Height));
        }

        var widths = Share(availableSize.Width, natural);
        double height = 0;
        for (var i = 0; i < tabs.Count; i++)
        {
            tabs[i].Measure(new Size(widths[i], availableSize.Height));
            height = Math.Max(height, tabs[i].DesiredSize.Height);
        }

        return new Size(availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = Share(finalSize.Width, natural);
        double x = 0;
        for (var i = 0; i < tabs.Count; i++)
        {
            tabs[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i];
        }

        return finalSize;
    }

    /// <summary>
    /// Equal shares of <paramref name="total"/>, except for those wider than a share, which keep their width; when even
    /// that cannot fit, every width shrinks in proportion.
    /// </summary>
    private static double[] Share(double total, double[] wants)
    {
        if (wants.Length == 0)
        {
            return [];
        }

        if (wants.Sum() > total)
        {
            return [.. wants.Select(w => w * total / wants.Sum())];
        }

        var own = new bool[wants.Length];
        double share;
        bool changed;
        do
        {
            var left = own.Count(o => !o);
            share = (total - wants.Where((_, i) => own[i]).Sum()) / left;
            changed = false;
            for (var i = 0; i < wants.Length; i++)
            {
                if (!own[i] && wants[i] > share)
                {
                    own[i] = changed = true;
                }
            }
        }
        while (changed);

        return [.. wants.Select((w, i) => own[i] ? w : share)];
    }
}
