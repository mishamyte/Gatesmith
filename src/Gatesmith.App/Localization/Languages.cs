namespace Gatesmith.App.Localization;

using System.Globalization;
using Gatesmith.App.Preferences;

/// <summary>The languages the app has, and which one a <see cref="LanguageChoice"/> means.</summary>
public static class Languages
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");
    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk");
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru");

    /// <summary>The system's language when the app started.</summary>
    private static readonly CultureInfo SystemCulture = CultureInfo.CurrentUICulture;

    public static CultureInfo Resolve(LanguageChoice choice) => Resolve(choice, SystemCulture);

    /// <summary>The app's language for <paramref name="choice"/> on a system in <paramref name="system"/>.</summary>
    public static CultureInfo Resolve(LanguageChoice choice, CultureInfo system) => choice switch
    {
        LanguageChoice.System => FromSystem(system),
        LanguageChoice.English => English,
        LanguageChoice.Ukrainian => Ukrainian,
        LanguageChoice.Russian => Russian,
        _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, null),
    };

    /// <summary>
    /// The app's language for a system language: that language when the app has it, English otherwise.
    /// </summary>
    public static CultureInfo FromSystem(CultureInfo system) => system.TwoLetterISOLanguageName switch
    {
        "uk" => Ukrainian,
        "ru" => Russian,
        _ => English,
    };

    /// <summary>One of the app's languages by its name in that language, as a language list shows it.</summary>
    public static string NativeName(CultureInfo culture) => culture.TwoLetterISOLanguageName switch
    {
        "en" => "English",
        "uk" => "Українська",
        "ru" => "Русский",
        _ => throw new ArgumentOutOfRangeException(nameof(culture), culture.Name, "not one of the app's languages"),
    };
}
