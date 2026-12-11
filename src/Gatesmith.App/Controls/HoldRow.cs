namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Metadata;

/// <summary>
/// One line of a list of what something holds: a <see cref="Caption"/>, the <see cref="Value"/> with a line of
/// <see cref="Detail"/> under it, and an <see cref="Action"/> (the way to change it) on the right. A line above it
/// parts it from the row before, except with the <c>top</c> class. When <see cref="Stacked"/> (a phone) the caption
/// goes above the value. Themes/HoldRow.axaml draws it.
/// </summary>
public sealed class HoldRow : TemplatedControl
{
    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<HoldRow, string?>(nameof(Caption));

    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<HoldRow, string?>(nameof(Value));

    public static readonly StyledProperty<string?> DetailProperty =
        AvaloniaProperty.Register<HoldRow, string?>(nameof(Detail));

    public static readonly StyledProperty<object?> ActionProperty =
        AvaloniaProperty.Register<HoldRow, object?>(nameof(Action));

    public static readonly StyledProperty<bool> StackedProperty =
        AvaloniaProperty.Register<HoldRow, bool>(nameof(Stacked));

    public string? Caption
    {
        get => GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Gets or sets a line about the value; none when null.</summary>
    public string? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    /// <summary>Gets or sets the way to change the value, such as a button that opens its page.</summary>
    [Content]
    public object? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the row is laid out for a narrow screen.</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }
}
