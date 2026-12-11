namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;

/// <summary>
/// A small rounded label: how something ended, or one of a list. Plain, or green with the <c>ok</c> class, yellow
/// with <c>warn</c>, red with <c>bad</c>. Themes/Badge.axaml draws it.
/// </summary>
public sealed class Badge : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<Badge, string?>(nameof(Text));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}
