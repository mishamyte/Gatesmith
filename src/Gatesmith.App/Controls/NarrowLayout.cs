namespace Gatesmith.App.Controls;

using Avalonia;
using Avalonia.Controls;

/// <summary>
/// The narrow layout (a phone, a narrowed window), as one inherited value: MainView sets <see cref="StackedProperty"/>
/// on itself and every control under it inherits it. A control laid out differently when narrow owns it as its
/// <c>Stacked</c> property, so its theme can select <c>[Stacked=True]</c> (PairPanel reads it in its layout code).
/// </summary>
public sealed class NarrowLayout
{
    public static readonly AttachedProperty<bool> StackedProperty =
        AvaloniaProperty.RegisterAttached<NarrowLayout, Control, bool>("Stacked", inherits: true);

    private NarrowLayout()
    {
    }

    public static bool GetStacked(Control control) => control.GetValue(StackedProperty);

    public static void SetStacked(Control control, bool value) => control.SetValue(StackedProperty, value);
}
