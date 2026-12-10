namespace Gatesmith.App.Tests;

using Gatesmith.App.Preferences;

public sealed class PreferencesStoreTests
{
    [Fact]
    public void A_first_run_has_the_defaults()
    {
        using var temp = new TempFolder();

        var loaded = new PreferencesStore(temp.File("preferences.json")).Load();

        Assert.Equal(AppPreferences.Default, loaded.Preferences);
        Assert.Null(loaded.Problem);
    }

    [Theory]
    [InlineData(LanguageChoice.Ukrainian, ThemeChoice.Dark, true)]
    [InlineData(LanguageChoice.Russian, ThemeChoice.Light, false)]
    [InlineData(LanguageChoice.English, ThemeChoice.System, true)]
    [InlineData(LanguageChoice.System, ThemeChoice.System, false)]
    public void What_is_saved_loads_back(LanguageChoice language, ThemeChoice theme, bool technical)
    {
        using var temp = new TempFolder();
        var store = new PreferencesStore(Path.Combine(temp.Path, "new folder", "preferences.json"));
        var p = new AppPreferences(language, theme, technical);

        store.Save(p);

        Assert.Equal(new LoadedPreferences(p, null), store.Load());
        Assert.False(File.Exists(store.Path + ".tmp"));
    }

    [Fact]
    public void The_words_on_disk_stay_the_same()
    {
        using var temp = new TempFolder();
        var store = new PreferencesStore(temp.File("preferences.json"));

        store.Save(new AppPreferences(LanguageChoice.Ukrainian, ThemeChoice.Dark, true));

        var text = File.ReadAllText(store.Path);
        Assert.Contains("\"language\": \"uk\"", text);
        Assert.Contains("\"theme\": \"dark\"", text);
        Assert.Contains("\"technical\": true", text);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("")]
    public void A_damaged_file_reads_as_the_defaults(string text)
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("preferences.json"), text);

        var loaded = new PreferencesStore(temp.File("preferences.json")).Load();

        Assert.Equal(AppPreferences.Default, loaded.Preferences);
        Assert.NotNull(loaded.Problem);
    }

    [Fact]
    public void An_unknown_word_reads_as_that_preferences_default()
    {
        using var temp = new TempFolder();
        File.WriteAllText(
            temp.File("preferences.json"), "{\"language\": \"de\", \"theme\": \"dark\", \"technical\": \"yes\"}");

        var loaded = new PreferencesStore(temp.File("preferences.json")).Load();

        Assert.Equal(new LoadedPreferences(new AppPreferences(LanguageChoice.System, ThemeChoice.Dark, false), null), loaded);
    }

    [Fact]
    public void Saving_where_no_folder_can_be_made_throws()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("blocker"), string.Empty);
        var store = new PreferencesStore(Path.Combine(temp.File("blocker"), "preferences.json"));

        Assert.ThrowsAny<IOException>(() => store.Save(AppPreferences.Default));
    }

    [Fact]
    public void A_failed_save_leaves_no_temporary_file()
    {
        using var temp = new TempFolder();
        Directory.CreateDirectory(temp.File("preferences.json"));
        var store = new PreferencesStore(temp.File("preferences.json"));

        Assert.ThrowsAny<Exception>(() => store.Save(AppPreferences.Default));

        Assert.False(File.Exists(store.Path + ".tmp"));
    }

    [Fact]
    public void Every_choice_has_a_word_on_disk()
    {
        using var temp = new TempFolder();
        var store = new PreferencesStore(temp.File("preferences.json"));

        foreach (var language in Enum.GetValues<LanguageChoice>())
        {
            foreach (var theme in Enum.GetValues<ThemeChoice>())
            {
                var p = new AppPreferences(language, theme, true);
                store.Save(p);
                Assert.Equal(p, store.Load().Preferences);
            }
        }
    }
}
