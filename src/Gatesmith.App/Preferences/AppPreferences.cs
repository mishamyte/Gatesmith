namespace Gatesmith.App.Preferences;

/// <summary>What the user chose in Preferences. They apply to the app, not to the reader.</summary>
public sealed record AppPreferences(LanguageChoice Language, ThemeChoice Theme, bool ShowTechnical)
{
    /// <summary>
    /// The first run, and what an unreadable file or an unknown word reads as: language and theme follow the system,
    /// no technical details.
    /// </summary>
    public static AppPreferences Default { get; } = new(LanguageChoice.System, ThemeChoice.System, false);
}
