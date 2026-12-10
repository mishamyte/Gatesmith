namespace Gatesmith.App.Preferences;

/// <summary>
/// What <see cref="PreferencesStore.Load"/> found: the preferences, and why the file could not be used.
/// </summary>
/// <param name="Preferences">The saved preferences; the defaults when there is no file or it could not be used.</param>
/// <param name="Problem">Why the file could not be read or understood; null when it was read or there is none.</param>
public sealed record LoadedPreferences(AppPreferences Preferences, Exception? Problem);
