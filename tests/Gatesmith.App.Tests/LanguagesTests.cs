namespace Gatesmith.App.Tests;

using System.Globalization;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;

public sealed class LanguagesTests
{
    [Theory]
    [InlineData("uk-UA", "uk")]
    [InlineData("ru-RU", "ru")]
    [InlineData("ru-UA", "ru")]
    [InlineData("en-US", "en")]
    [InlineData("de-DE", "en")]
    [InlineData("", "en")]
    public void The_system_language_is_used_when_the_app_has_it(string system, string expected)
    {
        var culture = CultureInfo.GetCultureInfo(system);

        Languages.Resolve(LanguageChoice.System, culture).Name.ShouldBe(expected);
    }

    [Theory]
    [InlineData(LanguageChoice.English, "English")]
    [InlineData(LanguageChoice.Ukrainian, "Українська")]
    [InlineData(LanguageChoice.Russian, "Русский")]
    public void A_language_is_named_in_itself(LanguageChoice choice, string name)
    {
        Languages.NativeName(choice).ShouldBe(name);
    }

    [Fact]
    public void Every_choice_has_a_language_and_a_theme_has_a_variant()
    {
        foreach (var choice in Enum.GetValues<LanguageChoice>())
        {
            Languages.NativeName(choice).ShouldNotBeEmpty();
        }

        foreach (var theme in Enum.GetValues<ThemeChoice>())
        {
            Appearance.VariantOf(theme).ShouldNotBeNull();
        }
    }
}
