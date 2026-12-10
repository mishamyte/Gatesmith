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

        Assert.Equal(expected, Languages.FromSystem(culture).Name);
        Assert.Equal(expected, Languages.Resolve(LanguageChoice.System, culture).Name);
    }

    [Theory]
    [InlineData(LanguageChoice.English, "English")]
    [InlineData(LanguageChoice.Ukrainian, "Українська")]
    [InlineData(LanguageChoice.Russian, "Русский")]
    public void A_language_is_named_in_itself(LanguageChoice choice, string name)
    {
        Assert.Equal(name, Languages.NativeName(Languages.Resolve(choice, CultureInfo.GetCultureInfo("de-DE"))));
    }

    [Fact]
    public void Every_choice_has_a_language_and_a_theme_has_a_variant()
    {
        foreach (var choice in Enum.GetValues<LanguageChoice>())
        {
            Assert.NotEmpty(Languages.NativeName(Languages.Resolve(choice)));
        }

        foreach (var theme in Enum.GetValues<ThemeChoice>())
        {
            Assert.NotNull(Appearance.VariantOf(theme));
        }
    }
}
