namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;

/// <summary>
/// One step of a write or an update: a dot, its <see cref="Label"/>, and how it went (<see cref="Detail"/>) on the
/// right. Classes colour it: <c>done</c> green, <c>active</c> signal yellow, <c>failed</c> red, <c>unknown</c>
/// (no answer) yellow, <c>waiting</c> (not reached) muted. Themes/StepLine.axaml draws it.
/// </summary>
public sealed class StepLine : TemplatedControl
{
    public static readonly StyledProperty<string?> LabelProperty =
        AvaloniaProperty.Register<StepLine, string?>(nameof(Label));

    public static readonly StyledProperty<string?> DetailProperty =
        AvaloniaProperty.Register<StepLine, string?>(nameof(Detail));

    public string? Label
    {
        get => GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Gets or sets how the step went; none when null.</summary>
    public string? Detail
    {
        get => GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }
}
