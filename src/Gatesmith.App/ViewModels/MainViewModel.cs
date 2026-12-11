namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;

/// <summary>The shell: the navigation, the page shown and the connection status. It opens on the reader page.</summary>
public sealed partial class MainViewModel : LocalizedObject
{
    private readonly ReaderService reader;
    private bool noticeDismissed;

    public MainViewModel(PreferencesViewModel preferences, ReaderService reader, IPlatform platform)
    {
        this.reader = reader;
        Preferences = preferences;
        AutoConnect = new AutoConnect(reader, () => preferences.Current.AutoConnect);
        var settingsPage = new SettingsPageViewModel(reader, preferences, ShowReaderPage);
        SettingsNav = Nav(settingsPage);
        FiltersNav = Nav(new FiltersPageViewModel(reader, preferences, ShowReaderPage));
        FirmwareNav = Nav(new FirmwarePageViewModel(reader, preferences, platform, ShowReaderPage));
        HistoryNav = Nav(new HistoryPageViewModel(reader, preferences, settingsPage, () => Show(SettingsNav)));
        PreferencesNav = Nav(preferences);
        var settings = SettingsNav;
        var filters = FiltersNav;
        var firmware = FirmwareNav;
        var history = HistoryNav;
        ReaderNav = Nav(new ReaderPageViewModel(
            reader,
            preferences,
            () => Show(settings),
            () => Show(filters),
            () => Show(firmware),
            () => Show(history)));
        Items = [ReaderNav, SettingsNav, FiltersNav, FirmwareNav, HistoryNav, PreferencesNav];
        Current = ReaderNav.Page;
        reader.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ReaderService.Port) or nameof(ReaderService.Connecting))
            {
                OnPropertyChanged(nameof(IsConnected));
                OnPropertyChanged(nameof(IsConnecting));
                OnPropertyChanged(nameof(Status));
            }
        };

        // Technical details on or off changes what the notice says.
        preferences.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Notice));
    }

    public PreferencesViewModel Preferences { get; }

    /// <summary>Connects to the only Z-397 plugged in, when Preferences say so; GatesmithApp runs its watch.</summary>
    public AutoConnect AutoConnect { get; }

    public bool IsConnected => reader.Port is not null;

    /// <summary>A connection is opening and reading the reader for the first time: the status shows a spinner.</summary>
    public bool IsConnecting => reader.Connecting is not null;

    /// <summary>
    /// That the saved preferences could not be read, on every page but Preferences (which says so itself) until
    /// dismissed; null otherwise.
    /// </summary>
    public string? Notice => noticeDismissed || Current == PreferencesNav.Page ? null : Preferences.ReadProblem;

    /// <summary>The connection, as the sidebar shows it.</summary>
    public string Status => IsConnecting ? Localizer.Instance["Status_Connecting"]
        : reader.Port is { } p ? ReaderPageViewModel.Label(p)
        : Localizer.Instance["Status_NoReader"];

    public NavItem ReaderNav { get; }

    public NavItem SettingsNav { get; }

    public NavItem FiltersNav { get; }

    public NavItem FirmwareNav { get; }

    public NavItem HistoryNav { get; }

    public NavItem PreferencesNav { get; }

    public IReadOnlyList<NavItem> Items { get; }

    /// <summary>The page shown; exactly one item, the one for this page, is selected.</summary>
    [ObservableProperty]
    public partial PageViewModel Current { get; private set; }

    internal ReaderService Reader => reader;

    /// <summary>Shows <paramref name="item"/>'s page: the one way to navigate.</summary>
    public void Show(NavItem item)
    {
        Current = item.Page;
        item.Page.OnShown();
        foreach (var i in Items)
        {
            i.Refresh();
        }
    }

    private NavItem Nav(PageViewModel page) => new(page, item => item.Page == Current, Show);

    partial void OnCurrentChanged(PageViewModel oldValue, PageViewModel newValue)
    {
        // Null before the first page is set.
        if (oldValue is not null)
        {
            oldValue.IsShown = false;
        }

        newValue.IsShown = true;
        OnPropertyChanged(nameof(Notice));
    }

    [RelayCommand]
    private Task OpenPreferencesAsync()
    {
        Show(PreferencesNav);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task DismissNoticeAsync()
    {
        noticeDismissed = true;
        OnPropertyChanged(nameof(Notice));
        return Task.CompletedTask;
    }

    private void ShowReaderPage() => Show(ReaderNav);
}
