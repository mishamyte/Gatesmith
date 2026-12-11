namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;

/// <summary>
/// A small rounded label saying how something ended: green when <see cref="IsOk"/>, signal yellow when
/// <see cref="IsWarn"/>, plain otherwise. Themes/Badge.axaml draws it.
/// </summary>
public sealed class Badge : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<Badge, string?>(nameof(Text));

    public static readonly StyledProperty<bool> IsOkProperty =
        AvaloniaProperty.Register<Badge, bool>(nameof(IsOk));

    public static readonly StyledProperty<bool> IsWarnProperty =
        AvaloniaProperty.Register<Badge, bool>(nameof(IsWarn));

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsOk
    {
        get => GetValue(IsOkProperty);
        set => SetValue(IsOkProperty, value);
    }

    public bool IsWarn
    {
        get => GetValue(IsWarnProperty);
        set => SetValue(IsWarnProperty, value);
    }
}
