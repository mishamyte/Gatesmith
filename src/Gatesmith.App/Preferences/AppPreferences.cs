namespace Gatesmith.App.Preferences;

/// <summary>
/// What the user chose in Preferences. They apply to the app, not to the reader. <paramref name="AutoConnect"/>:
/// connect on its own to the only Z-397 plugged in (<see cref="Readers.AutoConnect"/>).
/// </summary>
public sealed record AppPreferences(
    LanguageChoice Language, ThemeChoice Theme, bool ShowTechnical, bool AutoConnect = true)
{
    /// <summary>
    /// The first run, and what an unreadable file or an unknown word reads as: language and theme follow the system,
    /// no technical details, connecting on its own.
    /// </summary>
    public static AppPreferences Default { get; } =
        new(LanguageChoice.System, ThemeChoice.System, ShowTechnical: false, AutoConnect: true);
}
