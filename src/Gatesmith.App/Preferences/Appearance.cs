namespace Gatesmith.App.Preferences;

using Avalonia;
using Avalonia.Styling;
using Gatesmith.App.Localization;

/// <summary>
/// Applies the language and theme of <see cref="AppPreferences"/> to the running app. The app's startup and the
/// Preferences page call it; nothing else should.
/// </summary>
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

    /// <summary>System is <see cref="ThemeVariant.Default"/>: Avalonia then follows the system, also live.</summary>
    public static ThemeVariant VariantOf(ThemeChoice theme) => theme switch
    {
        ThemeChoice.System => ThemeVariant.Default,
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => throw new ArgumentOutOfRangeException(nameof(theme), theme, null),
    };
}
