namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;

/// <summary>The shell: the navigation, the page shown and the connection status. It opens on the reader page.</summary>
public sealed partial class MainViewModel : LocalizedObject
{
    private readonly ReaderService reader;

    public MainViewModel(PreferencesViewModel preferences, ReaderService reader)
    {
        this.reader = reader;
        Preferences = preferences;
        SettingsNav = Nav(new SettingsPageViewModel(reader, preferences, ShowReaderPage));
        FiltersNav = Nav(new PlaceholderPageViewModel("Nav_Filters", "Page_Filters_About"));
        FirmwareNav = Nav(new PlaceholderPageViewModel("Nav_Firmware", "Page_Firmware_About"));
        HistoryNav = Nav(new PlaceholderPageViewModel("Nav_History", "Page_History_About"));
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
            if (e.PropertyName == nameof(ReaderService.Port))
            {
                OnPropertyChanged(nameof(IsConnected));
                OnPropertyChanged(nameof(Status));
            }
        };
    }

    public PreferencesViewModel Preferences { get; }

    public bool IsConnected => reader.Port is not null;

    /// <summary>The connection, as the sidebar shows it.</summary>
    public string Status => reader.Port is { } p ? ReaderPageViewModel.Label(p) : Localizer.Instance["Status_NoReader"];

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
        foreach (var i in Items)
        {
            i.Refresh();
        }
    }

    private NavItem Nav(PageViewModel page) => new(page, item => item.Page == Current, Show);

    private void ShowReaderPage() => Show(ReaderNav);
}
