namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// Cards in pairs: side by side, each pair as tall as its taller card, in two equal columns or with the second
/// <see cref="SideWidth"/> wide; or, when <see cref="Stacked"/> (a phone) or the first card would be narrower than
/// <see cref="MainMinWidth"/>, one under another at their own heights, as a squeezed column or equal heights would
/// leave a card unreadable or half empty. Hidden cards take no place: a card left alone in its row has the whole row.
/// </summary>
public sealed class PairPanel : Panel
{
    public static readonly StyledProperty<bool> StackedProperty =
        NarrowLayout.StackedProperty.AddOwner<PairPanel>();

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<PairPanel, double>(nameof(Spacing), 16, validate: v => v >= 0 && double.IsFinite(v));

    public static readonly StyledProperty<double> SideWidthProperty =
        AvaloniaProperty.Register<PairPanel, double>(
            nameof(SideWidth), double.NaN, validate: v => double.IsNaN(v) || (v >= 0 && double.IsFinite(v)));

    public static readonly StyledProperty<double> MainMinWidthProperty =
        AvaloniaProperty.Register<PairPanel, double>(
            nameof(MainMinWidth), 0, validate: v => v >= 0 && double.IsFinite(v));

    static PairPanel()
    {
        AffectsMeasure<PairPanel>(StackedProperty, SpacingProperty, SideWidthProperty, MainMinWidthProperty);
    }

    /// <summary>Gets or sets a value indicating whether the cards stack instead of standing in pairs.</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }

    /// <summary>Gets or sets the space between the cards, across and down.</summary>
    public double Spacing
    {
        get => GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>Gets or sets the second card's width side by side; NaN (the default) halves the width.</summary>
    public double SideWidth
    {
        get => GetValue(SideWidthProperty);
        set => SetValue(SideWidthProperty, value);
    }

    /// <summary>Gets or sets the first card's narrowest width side by side: narrower, the cards stack.</summary>
    public double MainMinWidth
    {
        get => GetValue(MainMinWidthProperty);
        set => SetValue(MainMinWidthProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var widths = ColumnWidths(availableSize.Width);
        var widest = new double[2];
        double lone = 0;
        var rows = Rows(widths.Length);
        double height = 0;
        foreach (var row in rows)
        {
            if (row.Length == 1)
            {
                row[0].Measure(new Size(availableSize.Width, double.PositiveInfinity));
                lone = Math.Max(lone, row[0].DesiredSize.Width);
            }
            else
            {
                for (var i = 0; i < row.Length; i++)
                {
                    row[i].Measure(new Size(widths[i], double.PositiveInfinity));
                    widest[i] = Math.Max(widest[i], row[i].DesiredSize.Width);
                }
            }

            height += RowHeight(row);
        }

        // Paired, the first column asks for MainMinWidth at least: arranged at this width, the cards stay paired.
        var main = Math.Max(widest[0], MainMinWidth);
        var pairs = !rows.Any(r => r.Length == 2) ? 0
            : double.IsNaN(SideWidth) ? (2 * Math.Max(main, widest[1])) + Spacing
            : main + Spacing + SideWidth;
        return new Size(Math.Max(lone, pairs), height + (Spacing * Math.Max(0, rows.Length - 1)));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = ColumnWidths(finalSize.Width);
        double y = 0;
        foreach (var row in Rows(widths.Length))
        {
            var height = RowHeight(row);
            for (var i = 0; i < row.Length; i++)
            {
                var x = i == 0 ? 0 : widths[0] + Spacing;
                row[i].Arrange(new Rect(x, y, row.Length == 1 ? finalSize.Width : widths[i], height));
            }

            y += height + Spacing;
        }

        return finalSize;
    }

    private static double RowHeight(Control[] row) => row.Max(c => c.DesiredSize.Height);

    private Control[][] Rows(int columns) => [.. Children.Where(c => c.IsVisible).Chunk(columns)];

    /// <summary>
    /// One column when stacked or too narrow for <see cref="MainMinWidth"/>; otherwise two, the second
    /// <see cref="SideWidth"/> wide or half.
    /// </summary>
    private double[] ColumnWidths(double width)
    {
        if (Stacked)
        {
            return [width];
        }

        var side = !double.IsNaN(SideWidth) ? SideWidth
            : double.IsInfinity(width) ? width
            : Math.Max(0, (width - Spacing) / 2);
        var main = double.IsInfinity(width) ? width : Math.Max(0, width - Spacing - side);
        return main < MainMinWidth ? [width] : [main, side];
    }
}
