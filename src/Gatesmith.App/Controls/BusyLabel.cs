namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls.Primitives;

/// <summary>
/// A button's label that turns a spinner before itself while <see cref="IsBusy"/>, and says <see cref="BusyText"/>
/// then if it has one. The spinner turns only while busy: even paused, an animation keeps the app redrawing.
/// Themes/BusyLabel.axaml draws it.
/// </summary>
public sealed class BusyLabel : TemplatedControl
{
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<BusyLabel, string?>(nameof(Text));

    public static readonly StyledProperty<string?> BusyTextProperty =
        AvaloniaProperty.Register<BusyLabel, string?>(nameof(BusyText));

    public static readonly StyledProperty<bool> IsBusyProperty =
        AvaloniaProperty.Register<BusyLabel, bool>(nameof(IsBusy));

    public static readonly DirectProperty<BusyLabel, string?> ShownProperty =
        AvaloniaProperty.RegisterDirect<BusyLabel, string?>(nameof(Shown), l => l.Shown);

    private string? shown;

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Gets or sets what the label says while busy; <see cref="Text"/> when null.</summary>
    public string? BusyText
    {
        get => GetValue(BusyTextProperty);
        set => SetValue(BusyTextProperty, value);
    }

    public bool IsBusy
    {
        get => GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    /// <summary>Gets what the label says now.</summary>
    public string? Shown
    {
        get => shown;
        private set => SetAndRaise(ShownProperty, ref shown, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == BusyTextProperty || change.Property == IsBusyProperty)
        {
            Shown = IsBusy && BusyText is { } busy ? busy : Text;
        }
    }
}
