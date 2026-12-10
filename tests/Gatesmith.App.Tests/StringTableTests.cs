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

    [Theory]
    [InlineData("Strings.resx", "en")]
    [InlineData("Strings.uk.resx", "uk")]
    [InlineData("Strings.ru.resx", "ru")]
    public void Every_string_with_a_placeholder_formats(string file, string language)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo(language);
        foreach (var (key, text) in Load(file))
        {
            var count = Placeholders(text)
                .Select(p => int.Parse(p.Trim('{', '}'), culture) + 1)
                .DefaultIfEmpty(0)
                .Max();
            if (count > 0)
            {
                var args = Enumerable.Range(0, count).Select(i => (object)$"arg{i}").ToArray();
                var formatted = string.Format(culture, text, args);
                Assert.DoesNotContain("{", formatted);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void Every_string_is_translated(string language)
    {
        var english = Load("Strings.resx");
        var translated = Load($"Strings.{language}.resx");

        foreach (var (key, text) in english)
        {
            Assert.True(translated[key] != text, $"{key} is still English in {language}");
        }
    }

    /// <summary>
    /// A view shows text only through <c>{l:Tr Key}</c> or a binding: no text in an element or a text attribute, and
    /// no format or fallback inside a binding. "Gatesmith" is a name. A resource with a key (an icon's path) is data.
    /// </summary>
    [Fact]
    public void Every_text_in_a_view_comes_from_the_tables()
    {
        string[] textAttributes =
        [
            "Text", "Content", "Title", "Header", "ToolTip.Tip", "AutomationProperties.Name", "Watermark",
            "PlaceholderText", "OnContent", "OffContent",
        ];
        XName key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");

        foreach (var file in AppFiles(".axaml"))
        {
            var text = File.ReadAllText(file);
            var name = Path.GetFileName(file);
            foreach (var element in XDocument.Parse(text).Descendants())
            {
                if (element.Attribute(key) is null)
                {
                    foreach (var node in element.Nodes().OfType<XText>())
                    {
                        Assert.True(string.IsNullOrWhiteSpace(node.Value), $"{name}: <{element.Name.LocalName}>{node}");
                    }
                }

                foreach (var a in element.Attributes())
                {
                    Assert.True(!AnyTrPattern().IsMatch(a.Value) || ExactTrPattern().IsMatch(a.Value), $"{name}: {a}");
                    var literal = textAttributes.Contains(a.Name.LocalName) && !a.Value.StartsWith('{');
                    Assert.True(!literal || a.Value is "" or "Gatesmith", $"{name}: {a}");
                    Assert.False(BindingTextPattern().IsMatch(a.Value), $"{name}: {a}");
                }
            }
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

    /// <summary>Keys in <c>{l:Tr Key}</c> in the views, and key-shaped literals (Word_Word) in the code.</summary>
    private static HashSet<string> UsedKeys()
    {
        var used = new HashSet<string>();
        foreach (var file in AppFiles(".axaml"))
        {
            used.UnionWith(TrPattern().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value));
        }

        foreach (var file in AppFiles(".cs"))
        {
            used.UnionWith(KeyLiteralPattern().Matches(File.ReadAllText(file)).Select(m => m.Groups[1].Value));
        }

        return used;
    }

    private static IEnumerable<string> AppFiles(string extension)
    {
        var skip = new[] { "obj", "bin" }.Select(d => $"{Path.DirectorySeparatorChar}{d}{Path.DirectorySeparatorChar}");
        return Directory.EnumerateFiles(RepoFiles.AppSource, "*" + extension, SearchOption.AllDirectories)
            .Where(f => !skip.Any(f.Contains));
    }

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderPattern();

    [GeneratedRegex(@"\{l:Tr (\w+)\}")]
    private static partial Regex TrPattern();

    [GeneratedRegex(@"\{\s*\w+:Tr\b")]
    private static partial Regex AnyTrPattern();

    [GeneratedRegex(@"^\{l:Tr \w+\}$")]
    private static partial Regex ExactTrPattern();

    [GeneratedRegex("\"([A-Z][A-Za-z]*_\\w+)\"")]
    private static partial Regex KeyLiteralPattern();

    /// <summary>Text a binding would show that does not come from the tables.</summary>
    [GeneratedRegex(@"\b(StringFormat|FallbackValue|TargetNullValue)\s*=")]
    private static partial Regex BindingTextPattern();
}
