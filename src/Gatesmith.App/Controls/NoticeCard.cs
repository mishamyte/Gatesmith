namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Metadata;

/// <summary>
/// A message on a page: its <see cref="Text"/> and the way forward under it (<see cref="Action"/>, a button or two).
/// Hidden while the text is null. A card by default; the <c>warn</c> class makes it yellow, <c>bad</c> red, and
/// <c>muted</c> greys a plain card's text; <c>beside</c> puts the action at the text's right, except while
/// <see cref="Stacked"/> (a phone). Themes/NoticeCard.axaml draws it.
/// </summary>
public sealed class NoticeCard : TemplatedControl
{
    public static readonly StyledProperty<bool> StackedProperty =
        NarrowLayout.StackedProperty.AddOwner<NoticeCard>();

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<NoticeCard, string?>(nameof(Text));

    public static readonly StyledProperty<object?> ActionProperty =
        AvaloniaProperty.Register<NoticeCard, object?>(nameof(Action));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets a value indicating whether the action goes under the text, whatever the class.</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }

    /// <summary>Gets or sets what to do about it; none when null.</summary>
    [Content]
    public object? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }
}
