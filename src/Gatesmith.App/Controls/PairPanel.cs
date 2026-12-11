namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// Cards in pairs: side by side in two equal columns, each pair as tall as its taller card; or, when
/// <see cref="Stacked"/> (a phone), one under another at their own heights, as equal heights would leave a short card
/// half empty. Hidden cards take no place.
/// </summary>
public sealed class PairPanel : Panel
{
    public static readonly StyledProperty<bool> StackedProperty =
        AvaloniaProperty.Register<PairPanel, bool>(nameof(Stacked));

    public static readonly StyledProperty<double> SpacingProperty =
        AvaloniaProperty.Register<PairPanel, double>(nameof(Spacing), 16);

    static PairPanel()
    {
        AffectsMeasure<PairPanel>(StackedProperty, SpacingProperty);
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

    protected override Size MeasureOverride(Size availableSize)
    {
        var rows = Rows();
        var columns = Columns(rows);
        var cell = new Size(CellWidth(availableSize.Width, columns), double.PositiveInfinity);
        double widest = 0, height = 0;
        foreach (var row in rows)
        {
            foreach (var card in row)
            {
                card.Measure(cell);
                widest = Math.Max(widest, card.DesiredSize.Width);
            }

            height += RowHeight(row);
        }

        var gaps = Spacing * Math.Max(0, rows.Length - 1);
        return new Size((widest * columns) + (Spacing * Math.Max(0, columns - 1)), height + gaps);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var rows = Rows();
        var width = CellWidth(finalSize.Width, Columns(rows));
        double y = 0;
        foreach (var row in rows)
        {
            var height = RowHeight(row);
            for (var i = 0; i < row.Length; i++)
            {
                row[i].Arrange(new Rect(i * (width + Spacing), y, width, height));
            }

            y += height + Spacing;
        }

        return finalSize;
    }

    private static double RowHeight(Control[] row) => row.Max(c => c.DesiredSize.Height);

    private static int Columns(Control[][] rows) => rows.Length == 0 ? 0 : rows.Max(r => r.Length);

    private Control[][] Rows() => [.. Children.Where(c => c.IsVisible).Chunk(Stacked ? 1 : 2)];

    private double CellWidth(double width, int columns) =>
        double.IsInfinity(width) || columns == 0
            ? width
            : Math.Max(0, (width - (Spacing * (columns - 1))) / columns);
}
