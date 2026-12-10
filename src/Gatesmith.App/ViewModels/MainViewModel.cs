namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using Gatesmith.App.Preferences;

/// <summary>The shell: the navigation and the page it shows. It opens on the reader page.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public MainViewModel(PreferencesStore store, string logFolder, Func<string, Task<bool>> openFolder)
    {
        var saved = store.Load();
        Appearance.Apply(saved);
        Preferences = new PreferencesViewModel(store, saved, logFolder, openFolder);

        ReaderNav = Nav(new PlaceholderPageViewModel("Nav_Reader", "Page_Reader_About"));
        SettingsNav = Nav(new PlaceholderPageViewModel("Nav_Settings", "Page_Settings_About"));
        FiltersNav = Nav(new PlaceholderPageViewModel("Nav_Filters", "Page_Filters_About"));
        FirmwareNav = Nav(new PlaceholderPageViewModel("Nav_Firmware", "Page_Firmware_About"));
        HistoryNav = Nav(new PlaceholderPageViewModel("Nav_History", "Page_History_About"));
        PreferencesNav = Nav(Preferences);
        Items = [ReaderNav, SettingsNav, FiltersNav, FirmwareNav, HistoryNav, PreferencesNav];

        Current = ReaderNav.Page;
        ReaderNav.IsSelected = true;
    }

    public PreferencesViewModel Preferences { get; }

    public NavItem ReaderNav { get; }

    public NavItem SettingsNav { get; }

    public NavItem FiltersNav { get; }

    public NavItem FirmwareNav { get; }

    public NavItem HistoryNav { get; }

    public NavItem PreferencesNav { get; }

    public IReadOnlyList<NavItem> Items { get; }

    [ObservableProperty]
    public partial PageViewModel Current { get; private set; }

    private NavItem Nav(PageViewModel page) => new(page, Show);

    private void Show(NavItem item)
    {
        Current = item.Page;
        foreach (var other in Items ?? [])
        {
            if (other != item)
            {
                other.IsSelected = false;
            }
        }
    }
}
