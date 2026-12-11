namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Metadata;

/// <summary>
/// One setting the user can change: its <see cref="Caption"/>, what it does (<see cref="Help"/>), what the reader holds
/// while it differs (<see cref="Was"/>), why a value was not taken (<see cref="Problem"/>), and its
/// <see cref="Control"/> on the right. Tinted yellow while <see cref="IsChanged"/>; disabled, it greys the caption
/// and its control is disabled with it. The <c>heading</c> class makes a card-sized setting (Preferences): the
/// caption a heading, the help full size. When <see cref="Stacked"/> (a phone) a control that needs width
/// (<see cref="ControlBelow"/>: a list, a number) goes under the text. Themes/FieldRow.axaml draws it.
/// </summary>
public sealed class FieldRow : TemplatedControl
{
    public static readonly StyledProperty<string?> CaptionProperty =
        AvaloniaProperty.Register<FieldRow, string?>(nameof(Caption));

    public static readonly StyledProperty<string?> HelpProperty =
        AvaloniaProperty.Register<FieldRow, string?>(nameof(Help));

    public static readonly StyledProperty<string?> WasProperty =
        AvaloniaProperty.Register<FieldRow, string?>(nameof(Was));

    public static readonly StyledProperty<string?> ProblemProperty =
        AvaloniaProperty.Register<FieldRow, string?>(nameof(Problem));

    public static readonly StyledProperty<bool> IsChangedProperty =
        AvaloniaProperty.Register<FieldRow, bool>(nameof(IsChanged));

    public static readonly StyledProperty<object?> ControlProperty =
        AvaloniaProperty.Register<FieldRow, object?>(nameof(Control));

    public static readonly StyledProperty<bool> ControlBelowProperty =
        AvaloniaProperty.Register<FieldRow, bool>(nameof(ControlBelow));

    public static readonly StyledProperty<bool> StackedProperty =
        NarrowLayout.StackedProperty.AddOwner<FieldRow>();

    public string? Caption
    {
        get => GetValue(CaptionProperty);
        set => SetValue(CaptionProperty, value);
    }

    public string? Help
    {
        get => GetValue(HelpProperty);
        set => SetValue(HelpProperty, value);
    }

    public string? Was
    {
        get => GetValue(WasProperty);
        set => SetValue(WasProperty, value);
    }

    public string? Problem
    {
        get => GetValue(ProblemProperty);
        set => SetValue(ProblemProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the value differs from what the reader holds.</summary>
    public bool IsChanged
    {
        get => GetValue(IsChangedProperty);
        set => SetValue(IsChangedProperty, value);
    }

    [Content]
    public object? Control
    {
        get => GetValue(ControlProperty);
        set => SetValue(ControlProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the control goes under the text when stacked.</summary>
    public bool ControlBelow
    {
        get => GetValue(ControlBelowProperty);
        set => SetValue(ControlBelowProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the row is laid out for a narrow screen.</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }
}
