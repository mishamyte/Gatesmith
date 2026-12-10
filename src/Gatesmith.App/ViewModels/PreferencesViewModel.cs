namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;

/// <summary>
/// Language, theme, technical details and the diagnostic log. A choice applies at once and is saved; when it cannot be
/// saved it still applies until the app closes, and <see cref="SaveProblem"/> says so. Problems name their cause only
/// with technical details on: the cause comes from the system, in English.
/// </summary>
public sealed partial class PreferencesViewModel : PageViewModel
{
    private readonly PreferencesStore store;
    private readonly IPlatform platform;
    private (string Key, string Detail)? saveProblem;
    private (string Key, string Detail)? folderProblem;

    public PreferencesViewModel(PreferencesStore store, LoadedPreferences loaded, string logFolder, IPlatform platform)
        : base("Nav_Preferences")
    {
        this.store = store;
        this.platform = platform;
        LogFolder = logFolder;
        Current = loaded.Preferences;
        saveProblem = loaded.Problem is { } e ? ("Prefs_NotRead", e.Message) : null;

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

    /// <summary>What applies now: saved, unless <see cref="SaveProblem"/> says otherwise.</summary>
    public AppPreferences Current { get; private set; }

    /// <summary>Where each session's diagnostic log is kept.</summary>
    public string LogFolder { get; }

    public IReadOnlyList<Choice> LanguageChoices { get; }

    public IReadOnlyList<Choice> ThemeChoices { get; }

    public bool ShowTechnical
    {
        get => Current.ShowTechnical;
        set => Update(Current with { ShowTechnical = value });
    }

    /// <summary>Why the preferences could not be read or the last choice saved; null once a save works.</summary>
    public string? SaveProblem => Describe(saveProblem);

    /// <summary>Why the log folder did not open; null once it opens.</summary>
    public string? FolderProblem => Describe(folderProblem);

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        RefreshChoices();
    }

    private Choice Language(LanguageChoice choice, Func<string> label) =>
        new(label, () => Current.Language == choice, () => Update(Current with { Language = choice }));

    private Choice Theme(ThemeChoice choice, string key) =>
        new(
            () => Localizer.Instance[key],
            () => Current.Theme == choice,
            () => Update(Current with { Theme = choice }));

    private void Update(AppPreferences p)
    {
        if (p == Current)
        {
            return;
        }

        Current = p;
        Appearance.Apply(p);
        try
        {
            store.Save(p);
            saveProblem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            saveProblem = ("Prefs_NotSaved", e.Message);
        }

        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(ShowTechnical));
        OnPropertyChanged(nameof(SaveProblem));
        OnPropertyChanged(nameof(FolderProblem));
        RefreshChoices();
    }

    private void RefreshChoices()
    {
        foreach (var c in LanguageChoices.Concat(ThemeChoices))
        {
            c.Refresh();
        }
    }

    private string? Describe((string Key, string Detail)? problem) => problem switch
    {
        null => null,
        var (key, detail) when Current.ShowTechnical => $"{Localizer.Instance[key]} ({detail})",
        var (key, _) => Localizer.Instance[key],
    };

    [RelayCommand]
    private async Task OpenLogFolderAsync()
    {
        try
        {
            folderProblem = await platform.OpenFolderAsync(LogFolder) ? null : ("Prefs_FolderNotOpened", LogFolder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            folderProblem = ("Prefs_FolderNotOpened", e.Message);
        }

        OnPropertyChanged(nameof(FolderProblem));
    }
}
