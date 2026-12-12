namespace Gatesmith.App.Tests;

using Gatesmith.App.Preferences;

public sealed class PreferencesStoreTests
{
    [Fact]
    public void A_first_run_has_the_defaults()
    {
        using var temp = new TempFolder();

        var loaded = Store(temp).Load();

        loaded.Preferences.ShouldBe(AppPreferences.Default);
        loaded.Problem.ShouldBeNull();
    }

    [Theory]
    [InlineData(LanguageChoice.Ukrainian, ThemeChoice.Dark, true)]
    [InlineData(LanguageChoice.Russian, ThemeChoice.Light, false)]
    [InlineData(LanguageChoice.English, ThemeChoice.System, true)]
    [InlineData(LanguageChoice.System, ThemeChoice.System, false)]
    public void What_is_saved_loads_back(LanguageChoice language, ThemeChoice theme, bool technical)
    {
        using var temp = new TempFolder();
        var store = new PreferencesStore(Path.Combine(temp.Path, "new folder", PreferencesStore.FileName));
        var p = new AppPreferences(language, theme, technical);

        store.Save(p);

        store.Load().ShouldBe(new LoadedPreferences(p, null));
        File.Exists(store.TemporaryPath).ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"language": "en"}""", true)]
    [InlineData("""{"autoConnect": true}""", true)]
    [InlineData("""{"autoConnect": "no"}""", true)]
    [InlineData("""{"autoConnect": false}""", false)]
    public void Connecting_automatically_is_off_only_when_saved_off(string json, bool on)
    {
        using var temp = new TempFolder();
        var store = Store(temp);
        File.WriteAllText(store.Path, json);

        store.Load().Preferences.AutoConnect.ShouldBe(on);

        store.Save(AppPreferences.Default with { AutoConnect = false });
        store.Load().Preferences.AutoConnect.ShouldBeFalse();
    }

    /// <summary>Files already on disk hold these words: a renamed word would read as the default.</summary>
    [Theory]
    [InlineData("system", LanguageChoice.System)]
    [InlineData("en", LanguageChoice.English)]
    [InlineData("uk", LanguageChoice.Ukrainian)]
    [InlineData("ru", LanguageChoice.Russian)]
    public void A_language_keeps_its_word_on_disk(string word, LanguageChoice choice)
    {
        using var temp = new TempFolder();
        var store = Store(temp);
        File.WriteAllText(store.Path, $$"""{"language": "{{word}}", "theme": "dark", "technical": true}""");

        store.Load().Preferences.ShouldBe(new AppPreferences(choice, ThemeChoice.Dark, true));

        store.Save(new AppPreferences(choice, ThemeChoice.Dark, true));
        File.ReadAllText(store.Path).ShouldContain($"\"language\": \"{word}\"", Case.Sensitive);
    }

    [Theory]
    [InlineData("system", ThemeChoice.System)]
    [InlineData("light", ThemeChoice.Light)]
    [InlineData("dark", ThemeChoice.Dark)]
    public void A_theme_keeps_its_word_on_disk(string word, ThemeChoice choice)
    {
        using var temp = new TempFolder();
        var store = Store(temp);
        File.WriteAllText(store.Path, $$"""{"language": "uk", "theme": "{{word}}", "technical": false}""");

        store.Load().Preferences.ShouldBe(new AppPreferences(LanguageChoice.Ukrainian, choice, false));

        store.Save(new AppPreferences(LanguageChoice.Ukrainian, choice, false));
        File.ReadAllText(store.Path).ShouldContain($"\"theme\": \"{word}\"", Case.Sensitive);
    }

    [Fact]
    public void A_file_another_program_holds_reads_as_the_defaults_with_the_problem()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // Only Windows enforces FileShare.None.
        }

        using var temp = new TempFolder();
        var store = Store(temp);
        store.Save(new AppPreferences(LanguageChoice.Ukrainian, ThemeChoice.Dark, true));
        using var held = new FileStream(store.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var loaded = store.Load();

        loaded.Preferences.ShouldBe(AppPreferences.Default);
        loaded.Problem.ShouldNotBeNull().ShouldBeAssignableTo<IOException>();
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("")]
    public void A_damaged_file_reads_as_the_defaults(string text)
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File(PreferencesStore.FileName), text);

        var loaded = Store(temp).Load();

        loaded.Preferences.ShouldBe(AppPreferences.Default);
        loaded.Problem.ShouldNotBeNull();
    }

    [Fact]
    public void An_unknown_word_reads_as_that_preferences_default()
    {
        using var temp = new TempFolder();
        File.WriteAllText(
            temp.File(PreferencesStore.FileName),
            "{\"language\": \"de\", \"theme\": \"dark\", \"technical\": \"yes\"}");

        var loaded = Store(temp).Load();

        loaded.Preferences.ShouldBe(new AppPreferences(LanguageChoice.System, ThemeChoice.Dark, false));
        loaded.Problem.ShouldBeNull();
    }

    [Fact]
    public void Saving_where_no_folder_can_be_made_throws()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("blocker"), string.Empty);
        var store = new PreferencesStore(Path.Combine(temp.File("blocker"), PreferencesStore.FileName));

        Should.Throw<IOException>(() => store.Save(AppPreferences.Default));
    }

    [Fact]
    public void A_failed_save_leaves_no_temporary_file()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(temp.File(PreferencesStore.FileName));
        var store = Store(temp);

        // The view model reports exactly these two; anything else would be a crash.
        var e = Record.Exception(() => store.Save(AppPreferences.Default));

        (e is IOException or UnauthorizedAccessException).ShouldBeTrue(e?.ToString());
        File.Exists(store.TemporaryPath).ShouldBeFalse();
    }

    [Fact]
    public void Every_choice_has_a_word_on_disk()
    {
        using var temp = new TempFolder();
        var store = Store(temp);

        foreach (var language in Enum.GetValues<LanguageChoice>())
        {
            foreach (var theme in Enum.GetValues<ThemeChoice>())
            {
                var p = new AppPreferences(language, theme, true);
                store.Save(p);
                store.Load().Preferences.ShouldBe(p);
            }
        }
    }

    private static PreferencesStore Store(TempFolder temp) => new(temp.File(PreferencesStore.FileName));
}
