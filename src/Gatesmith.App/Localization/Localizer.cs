namespace Gatesmith.App.Localization;

using System.ComponentModel;
using System.Globalization;
using System.Resources;
using Avalonia.Threading;
using Gatesmith.App.Preferences;

/// <summary>
/// The app's strings in the current language. Bindings to its indexer (<see cref="TrExtension"/>) follow a change of
/// language at once, with no restart.
/// </summary>
public sealed class Localizer : INotifyPropertyChanged
{
    private static readonly ResourceManager Strings =
        new("Gatesmith.App.Localization.Strings", typeof(Localizer).Assembly);

    private Localizer()
    {
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static Localizer Instance { get; } = new();

    public CultureInfo Culture { get; private set; } = Languages.Resolve(LanguageChoice.System);

    /// <summary>
    /// The string for <paramref name="key"/> in <see cref="Culture"/>, or the English one when the translation lacks
    /// it; the key itself only when Strings.resx lacks it too, so the gap shows.
    /// </summary>
    public string this[string key] => Strings.GetString(key, Culture) ?? key;

    public string Format(string key, params object[] args) => string.Format(Culture, this[key], args);

    /// <summary>
    /// Switches the language, on the UI thread (views bound to it update at once); only
    /// <see cref="Preferences.Appearance"/> should call it.
    /// </summary>
    public void Use(LanguageChoice choice)
    {
        Dispatcher.UIThread.VerifyAccess();
        var culture = Languages.Resolve(choice);
        if (culture.Name == Culture.Name)
        {
            return;
        }

        Culture = culture;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Culture)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
    }
}
