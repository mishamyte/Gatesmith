namespace Gatesmith.App.Localization;

using System.ComponentModel;
using System.Globalization;
using System.Resources;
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

    /// <summary>The string for <paramref name="key"/>; the key itself when there is none, so a gap shows.</summary>
    public string this[string key] => Strings.GetString(key, Culture) ?? key;

    public string Format(string key, params object[] args) => string.Format(Culture, this[key], args);

    public void Use(LanguageChoice choice)
    {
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
