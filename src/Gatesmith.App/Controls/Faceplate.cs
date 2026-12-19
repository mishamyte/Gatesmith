namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;

/// <summary>
/// The reader as a dark plate with a status light, in either theme: a tile, the <see cref="Header"/> (the model)
/// beside the light and its <see cref="Status"/>, a line of <see cref="Details"/>, and the <see cref="Actions"/> on
/// the right. The light is green, yellow while the reader <see cref="IsWaiting"/>, or out (a hollow ring) while it
/// <see cref="IsQuiet"/>. When <see cref="Stacked"/> (a phone) the tile goes and the actions move under the details.
/// Themes/Faceplate.axaml draws it.
/// </summary>
public sealed class Faceplate : TemplatedControl
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<Faceplate, object?>(nameof(Header));

    public static readonly StyledProperty<string?> StatusProperty =
        AvaloniaProperty.Register<Faceplate, string?>(nameof(Status));

    public static readonly StyledProperty<bool> IsWaitingProperty =
        AvaloniaProperty.Register<Faceplate, bool>(nameof(IsWaiting));

    public static readonly StyledProperty<bool> IsQuietProperty =
        AvaloniaProperty.Register<Faceplate, bool>(nameof(IsQuiet));

    public static readonly StyledProperty<object?> DetailsProperty =
        AvaloniaProperty.Register<Faceplate, object?>(nameof(Details));

    public static readonly StyledProperty<object?> ActionsProperty =
        AvaloniaProperty.Register<Faceplate, object?>(nameof(Actions));

    public static readonly StyledProperty<bool> StackedProperty =
        NarrowLayout.StackedProperty.AddOwner<Faceplate>();

    /// <summary>Gets or sets what the plate is: the reader's model.</summary>
    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Gets or sets what the status light says.</summary>
    public string? Status
    {
        get => GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the light is yellow: not read, waiting or updating.</summary>
    public bool IsWaiting
    {
        get => GetValue(IsWaitingProperty);
        set => SetValue(IsWaitingProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the light is out, a hollow ring: the reader does not answer.
    /// </summary>
    public bool IsQuiet
    {
        get => GetValue(IsQuietProperty);
        set => SetValue(IsQuietProperty, value);
    }

    /// <summary>Gets or sets the line under the header, in the plate's muted colour.</summary>
    public object? Details
    {
        get => GetValue(DetailsProperty);
        set => SetValue(DetailsProperty, value);
    }

    /// <summary>Gets or sets the buttons, plain on the plate (<c>Button.plate</c>).</summary>
    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the plate is laid out for a narrow screen.</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }
}
