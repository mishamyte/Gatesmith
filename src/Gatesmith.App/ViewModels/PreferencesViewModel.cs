namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;

/// <summary>
/// Language, theme, technical details and the diagnostic log. A choice applies at once and is saved; when it cannot be
/// saved it still applies until the app closes, and <see cref="Problem"/> says so.
/// </summary>
public sealed partial class PreferencesViewModel : PageViewModel
{
    private readonly PreferencesStore store;
    private readonly string logFolder;
    private readonly Func<string, Task<bool>> openFolder;

    public PreferencesViewModel(
        PreferencesStore store, AppPreferences initial, string logFolder, Func<string, Task<bool>> openFolder)
        : base("Nav_Preferences")
    {
        this.store = store;
        this.logFolder = logFolder;
        this.openFolder = openFolder;
        Current = initial;
        ShowTechnical = initial.ShowTechnical;

        LanguageChoices =
        [
            Language(
                LanguageChoice.System,
                () => Localizer.Instance.Format(
                    "Prefs_LanguageSystem", Languages.NativeName(Languages.Resolve(LanguageChoice.System)))),
            Language(LanguageChoice.English, () => Languages.NativeName(Languages.Resolve(LanguageChoice.English))),
            Language(LanguageChoice.Ukrainian, () => Languages.NativeName(Languages.Resolve(LanguageChoice.Ukrainian))),
            Language(LanguageChoice.Russian, () => Languages.NativeName(Languages.Resolve(LanguageChoice.Russian))),
        ];

        ThemeChoices =
        [
            Theme(ThemeChoice.System, "Prefs_ThemeSystem"),
            Theme(ThemeChoice.Light, "Prefs_ThemeLight"),
            Theme(ThemeChoice.Dark, "Prefs_ThemeDark"),
        ];
    }

    public AppPreferences Current { get; private set; }

    public IReadOnlyList<Choice> LanguageChoices { get; }

    public IReadOnlyList<Choice> ThemeChoices { get; }

    [ObservableProperty]
    public partial bool ShowTechnical { get; set; }

    /// <summary>Why the last choice was not saved or the folder did not open; null when all went well.</summary>
    [ObservableProperty]
    public partial string? Problem { get; private set; }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        foreach (var c in LanguageChoices.Concat(ThemeChoices))
        {
            c.Refresh();
        }
    }

    partial void OnShowTechnicalChanged(bool value) => Update(Current with { ShowTechnical = value });

    private Choice Language(LanguageChoice choice, Func<string> label) =>
        new(label, () => Current.Language == choice, () => Update(Current with { Language = choice }));

    private Choice Theme(ThemeChoice choice, string key) =>
        new(() => Localizer.Instance[key], () => Current.Theme == choice, () => Update(Current with { Theme = choice }));

    private void Update(AppPreferences p)
    {
        if (p == Current)
        {
            return;
        }

        Current = p;
        Appearance.Apply(p);
        foreach (var c in LanguageChoices.Concat(ThemeChoices))
        {
            c.Refresh();
        }

        try
        {
            store.Save(p);
            Problem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = Localizer.Instance.Format("Prefs_NotSaved", e.Message);
        }
    }

    [RelayCommand]
    private async Task OpenLogFolderAsync()
    {
        try
        {
            Problem = await openFolder(logFolder) ? null : Localizer.Instance.Format("Prefs_FolderNotOpened", logFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Problem = Localizer.Instance.Format("Prefs_FolderNotOpened", e.Message);
        }
    }
}
