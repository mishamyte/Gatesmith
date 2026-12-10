namespace Gatesmith.App.Tests;

using System.Text.RegularExpressions;
using System.Xml.Linq;

/// <summary>The string tables: every language has every string, and every string is used.</summary>
public sealed partial class StringTableTests
{
    private static readonly string Folder = Path.Combine(RepoFiles.AppSource, "Localization");

    public static TheoryData<string> Translations => new() { "uk", "ru" };

    [Theory]
    [MemberData(nameof(Translations))]
    public void A_translation_has_the_same_keys_as_English(string language)
    {
        var english = Load("Strings.resx");
        var translated = Load($"Strings.{language}.resx");

        Assert.Equal(english.Keys.Order(), translated.Keys.Order());
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void A_translation_keeps_every_placeholder(string language)
    {
        var english = Load("Strings.resx");
        var translated = Load($"Strings.{language}.resx");

        foreach (var (key, text) in english)
        {
            Assert.True(
                Placeholders(text).SequenceEqual(Placeholders(translated[key])),
                $"{key}: '{text}' and '{translated[key]}' differ in placeholders");
        }
    }

    [Theory]
    [InlineData("Strings.resx")]
    [InlineData("Strings.uk.resx")]
    [InlineData("Strings.ru.resx")]
    public void No_string_is_empty_or_names_the_original(string file)
    {
        foreach (var (key, text) in Load(file))
        {
            Assert.False(string.IsNullOrWhiteSpace(text), $"{file}: {key} is empty");
            Assert.DoesNotContain("V15", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Avto", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Every_key_the_app_uses_exists()
    {
        var keys = Load("Strings.resx").Keys.ToHashSet();
        var used = UsedKeys();

        Assert.Empty(used.Except(keys));
    }

    [Fact]
    public void Every_string_is_used()
    {
        var used = UsedKeys();

        Assert.Empty(Load("Strings.resx").Keys.Except(used));
    }

    private static Dictionary<string, string> Load(string file) =>
        XDocument.Load(Path.Combine(Folder, file))
            .Root!
            .Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? string.Empty);

    private static IEnumerable<string> Placeholders(string text) =>
        PlaceholderPattern().Matches(text).Select(m => m.Value).Order();

    /// <summary>Keys in <c>{l:Tr Key}</c> in the views, and key-shaped string literals in the code.</summary>
    private static HashSet<string> UsedKeys()
    {
        var used = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(RepoFiles.AppSource, "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            {
                continue;
            }

            var pattern = Path.GetExtension(file) switch
            {
                ".axaml" => TrPattern(),
                ".cs" => KeyLiteralPattern(),
                _ => null,
            };

            if (pattern is not null)
            {
                used.UnionWith(pattern.Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value));
            }
        }

        return used;
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"\{l:Tr (\w+)\}")]
    private static partial Regex TrPattern();

    [GeneratedRegex("\"((?:Nav|Page|Prefs|Status)_\\w+)\"")]
    private static partial Regex KeyLiteralPattern();
}
