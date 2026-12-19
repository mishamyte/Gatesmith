namespace Gatesmith.App.Controls;

using Avalonia.Controls.Primitives;

/// <summary>
/// A preset on a ChoiceList with the <c>presets</c> class: a card that sets every switch at once, pressed while the
/// switches match it. A click only runs its <c>Command</c> and never presses it by itself: the press follows the owner
/// (IsChecked bound one way), so a preset its owner refuses, or that cannot set every switch, does not show pressed.
/// Screen readers hear a toggle button, pressed or not. Themes/PresetButton.axaml draws it.
/// </summary>
public sealed class PresetButton : ToggleButton
{
    protected override void Toggle()
    {
    }
}
