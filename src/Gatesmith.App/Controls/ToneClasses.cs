namespace Gatesmith.App.Controls;

using Avalonia;
using Gatesmith.App.ViewModels;

/// <summary>
/// Sets one of a control's ok, warn and bad classes from a <see cref="Tone"/>, so a view binds one value
/// (<c>c:ToneClasses.Tone="{Binding Tone}"</c>) instead of a binding for each class that could disagree.
/// </summary>
public sealed class ToneClasses
{
    public static readonly AttachedProperty<Tone> ToneProperty =
        AvaloniaProperty.RegisterAttached<ToneClasses, StyledElement, Tone>("Tone");

    static ToneClasses() =>
        ToneProperty.Changed.AddClassHandler<StyledElement>((e, a) => Apply(e, a.GetNewValue<Tone>()));

    private ToneClasses()
    {
    }

    public static Tone GetTone(StyledElement element) => element.GetValue(ToneProperty);

    public static void SetTone(StyledElement element, Tone value) => element.SetValue(ToneProperty, value);

    private static void Apply(StyledElement element, Tone tone)
    {
        element.Classes.Set("ok", tone == Tone.Ok);
        element.Classes.Set("warn", tone == Tone.Warn);
        element.Classes.Set("bad", tone == Tone.Bad);
    }
}
