namespace Gatesmith.App.Tests;

using System.Globalization;
using Gatesmith.App.Localization;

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
        Assert.Equal(expected, Languages.FromSystem(CultureInfo.GetCultureInfo(system)).Name);
    }
}
