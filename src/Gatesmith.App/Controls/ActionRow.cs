namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// The buttons that end a step (a review, a result, a question), in the order the step reads them: what goes back or
/// cancels first, the action last. Side by side at their own widths at the row's right end; when
/// <see cref="Stacked"/> (a phone) they share the row in equal parts. When they do not fit side by side each has a row
/// of its own, the whole width, in the same order. Hidden buttons take no place.
/// </summary>
public sealed class ActionRow : Panel
{
    public static readonly StyledProperty<bool> StackedProperty =
        NarrowLayout.StackedProperty.AddOwner<ActionRow>();

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<ActionRow, double>(nameof(Spacing), 10, validate: v => v >= 0 && double.IsFinite(v));

    /// <summary>The last measure found the buttons too wide for one row; arranging follows it.</summary>
    private bool rows;

    static ActionRow()
    {
        AffectsMeasure<ActionRow>(StackedProperty, SpacingProperty);
    }

    /// <summary>Gets or sets a value indicating whether the buttons share the row in equal parts.</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }

    /// <summary>Gets or sets the space between the buttons, across and down.</summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var shown = Shown();
        foreach (var child in shown)
        {
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        if (shown.Length == 0)
        {
            return default;
        }

        var gaps = Spacing * (shown.Length - 1);
        rows = !OneRow(shown, availableSize.Width);
        if (!rows)
        {
            var width = Stacked && double.IsFinite(availableSize.Width)
                ? availableSize.Width
                : shown.Sum(c => c.DesiredSize.Width) + gaps;
            return new Size(width, shown.Max(c => c.DesiredSize.Height));
        }

        // One under another, each as wide as the row: measured again at that width, so a long label wraps.
        foreach (var child in shown)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        }

        return new Size(
            Math.Min(availableSize.Width, shown.Max(c => c.DesiredSize.Width)),
            shown.Sum(c => c.DesiredSize.Height) + gaps);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var shown = Shown();
        if (shown.Length == 0)
        {
            return finalSize;
        }

        if (rows)
        {
            double y = 0;
            foreach (var child in shown)
            {
                child.Arrange(new Rect(0, y, finalSize.Width, child.DesiredSize.Height));
                y += child.DesiredSize.Height + Spacing;
            }

            return finalSize;
        }

        var height = shown.Max(c => c.DesiredSize.Height);
        if (Stacked)
        {
            var share = Share(shown.Length, finalSize.Width);
            for (var i = 0; i < shown.Length; i++)
            {
                shown[i].Arrange(new Rect(i * (share + Spacing), 0, share, height));
            }

            return finalSize;
        }

        var x = finalSize.Width - shown.Sum(c => c.DesiredSize.Width) - (Spacing * (shown.Length - 1));
        foreach (var child in shown)
        {
            child.Arrange(new Rect(x, 0, child.DesiredSize.Width, height));
            x += child.DesiredSize.Width + Spacing;
        }

        return finalSize;
    }

    private Control[] Shown() => [.. Children.Where(c => c.IsVisible)];

    private double Share(int count, double width) => (width - (Spacing * (count - 1))) / count;

    /// <summary>
    /// The buttons, measured at their own widths, fit side by side in <paramref name="width"/>: in all, or, stacked,
    /// each in an equal part. An unbounded width always fits.
    /// </summary>
    private bool OneRow(Control[] shown, double width) =>
        !double.IsFinite(width) || (Stacked
            ? shown.All(c => c.DesiredSize.Width <= Share(shown.Length, width))
            : shown.Sum(c => c.DesiredSize.Width) + (Spacing * (shown.Length - 1)) <= width);
}
