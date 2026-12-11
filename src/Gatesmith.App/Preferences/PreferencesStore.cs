namespace Gatesmith.App.Preferences;

using System.Text.Json;

/// <summary>
/// Keeps <see cref="AppPreferences"/> in one small JSON file. Each choice is stored as a fixed word ("system", "en",
/// "uk", "ru"; "system", "light", "dark"), not its enum name: never change a word, only add new ones. A missing or
/// unknown word reads as that preference's default, and so does a switch ("technical", "autoConnect") that is not
/// JSON true or false.
/// </summary>
public sealed class PreferencesStore(string path)
{
    /// <summary>The file's name in Gatesmith's data folder.</summary>
    public const string FileName = "preferences.json";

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

    /// <summary>Where <see cref="Save"/> writes first; the file then replaces <see cref="Path"/>.</summary>
    internal string TemporaryPath => Path + ".tmp";

    /// <summary>
    /// The saved preferences. The defaults when there is no file yet (no problem), or when it cannot be opened or is
    /// not a JSON object (with the problem); the next save then replaces a damaged file.
    /// </summary>
    public LoadedPreferences Load()
    {
        string text;
        try
        {
            if (!File.Exists(Path))
            {
                return new LoadedPreferences(AppPreferences.Default, null);
            }

            text = File.ReadAllText(Path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new LoadedPreferences(AppPreferences.Default, e);
        }

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return new LoadedPreferences(AppPreferences.Default, new FormatException("not a JSON object"));
            }

            var d = AppPreferences.Default;
            var p = new AppPreferences(
                Parse(Word(root, "language"), LanguageWords, d.Language),
                Parse(Word(root, "theme"), ThemeWords, d.Theme),
                Flag(root, "technical", d.ShowTechnical),
                Flag(root, "autoConnect", d.AutoConnect));
            return new LoadedPreferences(p, null);
        }
        catch (JsonException e)
        {
            return new LoadedPreferences(AppPreferences.Default, e);
        }
    }

    /// <summary>
    /// Saves <paramref name="p"/> whole, through a temporary file that is removed if the save fails. Throws when the
    /// disk refuses.
    /// </summary>
    public void Save(AppPreferences p)
    {
        var folder = System.IO.Path.GetDirectoryName(Path);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var temporary = TemporaryPath;
        try
        {
            using (var stream = File.Create(temporary))
            using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteString("language", WordOf(p.Language, LanguageWords));
                json.WriteString("theme", WordOf(p.Theme, ThemeWords));
                json.WriteBoolean("technical", p.ShowTechnical);
                json.WriteBoolean("autoConnect", p.AutoConnect);
                json.WriteEndObject();
            }

            File.Move(temporary, Path, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

    private static string? Word(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>A JSON true or false, or <paramref name="fallback"/> for anything else.</summary>
    private static bool Flag(JsonElement root, string name, bool fallback) =>
        root.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback,
        } : fallback;

    private static T Parse<T>(string? word, (T Choice, string Word)[] words, T fallback) =>
        words.Where(x => x.Word == word).Select(x => x.Choice).DefaultIfEmpty(fallback).First();

    private static string WordOf<T>(T choice, (T Choice, string Word)[] words)
        where T : struct, Enum =>
        words.FirstOrDefault(x => x.Choice.Equals(choice)).Word
        ?? throw new ArgumentOutOfRangeException(nameof(choice), choice, "no word for this choice");

    /// <summary>A cleanup that fails, for whatever reason, must not hide the error that led to it.</summary>
    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception)
        {
        }
    }
}
