namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;

/// <summary>The shell: the navigation and the page it shows. It opens on the reader page.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(PreferencesViewModel preferences)
    {
        Preferences = preferences;
        ReaderNav = Nav(new PlaceholderPageViewModel("Nav_Reader", "Page_Reader_About"));
        SettingsNav = Nav(new PlaceholderPageViewModel("Nav_Settings", "Page_Settings_About"));
        FiltersNav = Nav(new PlaceholderPageViewModel("Nav_Filters", "Page_Filters_About"));
        FirmwareNav = Nav(new PlaceholderPageViewModel("Nav_Firmware", "Page_Firmware_About"));
        HistoryNav = Nav(new PlaceholderPageViewModel("Nav_History", "Page_History_About"));
        PreferencesNav = Nav(preferences);
        Items = [ReaderNav, SettingsNav, FiltersNav, FirmwareNav, HistoryNav, PreferencesNav];
        Current = ReaderNav.Page;
    }

    public PreferencesViewModel Preferences { get; }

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
}
