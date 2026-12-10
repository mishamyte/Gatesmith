namespace Gatesmith.App.Preferences;

using System.Text.Json;

/// <summary>
/// Keeps <see cref="AppPreferences"/> in one small JSON file. The words on disk never change; a word this version does
/// not know reads as that preference's default.
/// </summary>
public sealed class PreferencesStore(string path)
{
    private static readonly (LanguageChoice Choice, string Word)[] LanguageWords =
    [
        (LanguageChoice.System, "system"),
        (LanguageChoice.English, "en"),
        (LanguageChoice.Ukrainian, "uk"),
        (LanguageChoice.Russian, "ru"),
    ];

    private static readonly (ThemeChoice Choice, string Word)[] ThemeWords =
    [
        (ThemeChoice.System, "system"),
        (ThemeChoice.Light, "light"),
        (ThemeChoice.Dark, "dark"),
    ];

    public string Path { get; } = path;

    /// <summary>
    /// The saved preferences; the defaults when there are none yet or the file cannot be read (it is then
    /// replaced at the next save).
    /// </summary>
    public AppPreferences Load()
    {
        string text;
        try
        {
            if (!File.Exists(Path))
            {
                return AppPreferences.Default;
            }

            text = File.ReadAllText(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return AppPreferences.Default;
        }

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return AppPreferences.Default;
            }

            var d = AppPreferences.Default;
            return new AppPreferences(
                Parse(Word(root, "language"), LanguageWords, d.Language),
                Parse(Word(root, "theme"), ThemeWords, d.Theme),
                root.TryGetProperty("technical", out var t) && t.ValueKind == JsonValueKind.True);
        }
        catch (JsonException)
        {
            return AppPreferences.Default;
        }
    }

    /// <summary>Saves <paramref name="p"/> whole, through a temporary file. Throws when the disk refuses.</summary>
    public void Save(AppPreferences p)
    {
        var folder = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var temporary = Path + ".tmp";
        using (var stream = File.Create(temporary))
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("language", WordOf(p.Language, LanguageWords));
            json.WriteString("theme", WordOf(p.Theme, ThemeWords));
            json.WriteBoolean("technical", p.ShowTechnical);
            json.WriteEndObject();
        }

        File.Move(temporary, Path, overwrite: true);
    }

    private static string? Word(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static T Parse<T>(string? word, (T Choice, string Word)[] words, T fallback)
    {
        foreach (var (choice, w) in words)
        {
            if (w == word)
            {
                return choice;
            }
        }

        return fallback;
    }

    private static string WordOf<T>(T choice, (T Choice, string Word)[] words)
        where T : struct, Enum
    {
        foreach (var (c, w) in words)
        {
            if (EqualityComparer<T>.Default.Equals(c, choice))
            {
                return w;
            }
        }

        throw new ArgumentOutOfRangeException(nameof(choice), choice, "no word for this choice");
    }
}
