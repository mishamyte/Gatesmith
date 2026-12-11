namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;

/// <summary>
/// How something ended, as a heading after a round mark: a question mark in yellow when it is neither good nor bad
/// (not confirmed, stopped, a file that may fit), a tick in green with the <c>ok</c> class, an exclamation mark in red
/// with <c>bad</c>. Themes/OutcomeMark.axaml draws it.
/// </summary>
public sealed class OutcomeMark : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<OutcomeMark, string?>(nameof(Text));

    /// <summary>Gets or sets the heading: how it ended, in one sentence.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }
}
