namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// Choices one of which is picked: a radio button for each <c>Choice</c> item, grouped by <see cref="GroupName"/>, one
/// under another. The <c>row</c> class lines them up across; <c>tabs</c> draws them as tabs in a row. <c>presets</c>
/// draws them as cards in pairs (PairPanel), each with its <c>Detail</c>: PresetButtons, pressed only while their
/// owner says so (none may be), so GroupName does not apply.
/// Themes/ChoiceList.axaml draws it.
/// </summary>
public sealed class ChoiceList : ItemsControl
{
    public static readonly StyledProperty<string?> GroupNameProperty =
        AvaloniaProperty.Register<ChoiceList, string?>(nameof(GroupName));

    /// <summary>Gets or sets the radio buttons' group, unique in the window.</summary>
    public string? GroupName
    {
        get => GetValue(GroupNameProperty);
        set => SetValue(GroupNameProperty, value);
    }
}
