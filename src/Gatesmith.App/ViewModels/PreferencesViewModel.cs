namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;

/// <summary>
/// Language, theme, technical details and the diagnostic log. A choice applies at once and is saved; when it cannot be
/// saved it still applies until the app closes, and <see cref="SaveProblem"/> says so. A problem names its cause only
/// with technical details on: the cause comes from the system, in English.
/// </summary>
public sealed partial class PreferencesViewModel : PageViewModel
{
    private readonly PreferencesStore store;
    private readonly IPlatform platform;
    private readonly Problem? readProblem;
    private Problem? saveProblem;
    private Problem? folderProblem;

    public PreferencesViewModel(PreferencesStore store, LoadedPreferences loaded, string logFolder, IPlatform platform)
        : base("Nav_Preferences")
    {
        this.store = store;
        this.platform = platform;
        LogFolder = logFolder;
        Current = loaded.Preferences;
        readProblem = loaded.Problem is { } e ? new Problem("Prefs_NotRead", e.Message) : null;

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
        set => FromBinding.Apply(() => SetTechnical(value));
    }

    /// <summary>That the saved preferences could not be read when the app started; it stays for the session.</summary>
    public string? ReadProblem => Describe(readProblem);

    /// <summary>Why the last choice was not saved; null once a save works.</summary>
    public string? SaveProblem => Describe(saveProblem);

    /// <summary>Why the log folder did not open; null once it opens.</summary>
    public string? FolderProblem => Describe(folderProblem);

    /// <summary>Turns technical details on or off now, unless they already are.</summary>
    public void SetTechnical(bool on)
    {
        if (on != Current.ShowTechnical)
        {
            Update(Current with { ShowTechnical = on });
        }
    }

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
        Current = p;
        Appearance.Apply(p);
        try
        {
            store.Save(p);
            saveProblem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            saveProblem = new Problem("Prefs_NotSaved", e.Message);
        }

        // Everything shown may have changed: the language, a problem, whether problems name their cause.
        OnPropertyChanged(string.Empty);
        RefreshChoices();
    }

    private void RefreshChoices()
    {
        foreach (var c in LanguageChoices.Concat(ThemeChoices))
        {
            c.Refresh();
        }
    }

    private string? Describe(Problem? problem) => problem switch
    {
        null => null,
        { Cause: { } cause } when Current.ShowTechnical => $"{Localizer.Instance[problem.Key]} ({cause})",
        _ => Localizer.Instance[problem.Key],
    };

    [RelayCommand]
    private async Task OpenLogFolderAsync()
    {
        try
        {
            // The platform says no more than that it failed (Avalonia logs why, which only a debugger sees for now).
            var opened = await platform.OpenFolderAsync(LogFolder);
            folderProblem = opened ? null : new Problem("Prefs_FolderNotOpened", null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            folderProblem = new Problem("Prefs_FolderNotOpened", e.Message);
        }

        OnPropertyChanged(nameof(FolderProblem));
    }

    /// <summary>A problem: the string that says it, and the system's message about its cause, if any.</summary>
    private sealed record Problem(string Key, string? Cause);
}
