namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Metadata;

/// <summary>
/// The bar under what the user edits: its <see cref="Text"/> says what is not sent yet, in signal yellow while
/// <see cref="IsPending"/>, or that nothing is sent until reviewed; its <see cref="Actions"/> review or drop the edits.
/// When <see cref="Stacked"/> (a phone) the actions go under the text. Themes/PendingBar.axaml draws it.
/// </summary>
public sealed class PendingBar : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<PendingBar, string?>(nameof(Text));

    public static readonly StyledProperty<bool> IsPendingProperty =
        AvaloniaProperty.Register<PendingBar, bool>(nameof(IsPending));

    public static readonly StyledProperty<object?> ActionsProperty =
        AvaloniaProperty.Register<PendingBar, object?>(nameof(Actions));

    public static readonly StyledProperty<bool> StackedProperty =
        AvaloniaProperty.Register<PendingBar, bool>(nameof(Stacked));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether there are edits not sent yet.</summary>
    public bool IsPending
    {
        get => GetValue(IsPendingProperty);
        set => SetValue(IsPendingProperty, value);
    }

    [Content]
    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the bar is laid out for a narrow screen.</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }
}
