namespace Gatesmith.App.Preferences;

using Avalonia;
using Avalonia.Styling;
using Gatesmith.App.Localization;

/// <summary>Applies the language and theme of <see cref="AppPreferences"/> to the running app.</summary>
public static class Appearance
{
    public static void Apply(AppPreferences p)
    {
        Localizer.Instance.Use(p.Language);
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = VariantOf(p.Theme);
        }
    }

    public static ThemeVariant VariantOf(ThemeChoice theme) => theme switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
