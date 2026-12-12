namespace Gatesmith.App.ViewModels;

using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;

/// <summary>The shell: the navigation, the page shown and the connection status. It opens on the reader page.</summary>
public sealed partial class MainViewModel : LocalizedObject
{
    /// <summary>
    /// How long Stop and close waits for the update to end before closing anyway (it ends within seconds; closing the
    /// port can hang on an unplugged converter).
    /// </summary>
    public static readonly TimeSpan StopLimit = TimeSpan.FromSeconds(30);

    private readonly ReaderService reader;
    private readonly IPlatform platform;
    private readonly FirmwarePageViewModel updates;
    private bool noticeDismissed;

    /// <summary>What the platform was told of the running update last; null while none runs.</summary>
    private UpdateNotice? updateShown;

    /// <summary>
    /// The page shown before Preferences, however it was opened, for the phone's close button and the back button.
    /// </summary>
    private NavItem? openedFrom;

    public MainViewModel(PreferencesViewModel preferences, ReaderService reader, IPlatform platform)
    {
        this.reader = reader;
        this.platform = platform;
        Preferences = preferences;
        AutoConnect = new AutoConnect(reader, () => preferences.Current.AutoConnect);
        updates = new FirmwarePageViewModel(reader, preferences, platform, ShowReaderPage);
        FirmwareNav = Nav(updates);
        var firmware = FirmwareNav;
        var settingsPage = new SettingsPageViewModel(reader, preferences, ShowReaderPage, () => Show(firmware));
        SettingsNav = Nav(settingsPage);

        updates.PropertyChanged += (_, _) => ShowUpdate();
        FiltersNav = Nav(new FiltersPageViewModel(reader, preferences, ShowReaderPage, () => Show(firmware)));
        HistoryNav = Nav(new HistoryPageViewModel(reader, preferences, settingsPage, () => Show(SettingsNav)));
        PreferencesNav = Nav(preferences);
        var settings = SettingsNav;
        var filters = FiltersNav;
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
            if (e.PropertyName is nameof(ReaderService.Port) or nameof(ReaderService.Connecting)
                or nameof(ReaderService.BusyPort))
            {
                OnPropertyChanged(nameof(IsConnected));
                OnPropertyChanged(nameof(IsConnecting));
                OnPropertyChanged(nameof(Status));
            }

            if (e.PropertyName is nameof(ReaderService.IsFlashing))
            {
                ShowUpdate();

                // An update that ended while the question showed leaves nothing to stop: its result shows instead.
                if (!reader.IsFlashing && !IsClosing)
                {
                    AsksToClose = false;
                }
            }
        };

        // Technical details on or off changes what the notice says.
        preferences.PropertyChanged += (_, _) => OnPropertyChanged(nameof(Notice));
    }

    /// <summary>Raised once the app may close: the update the user chose to stop has ended.</summary>
    public event EventHandler? ReadyToClose;

    public PreferencesViewModel Preferences { get; }

    /// <summary>Connects to the only Z-397 plugged in, when Preferences say so; GatesmithApp runs its watch.</summary>
    public AutoConnect AutoConnect { get; }

    public bool IsConnected => reader.Port is not null;

    /// <summary>A connection is opening and reading the reader for the first time (the status spins).</summary>
    public bool IsConnecting => reader.Connecting is not null;

    /// <summary>
    /// That the saved preferences could not be read, on every page but Preferences (which says so itself) until
    /// dismissed; null otherwise.
    /// </summary>
    public string? Notice => noticeDismissed || ShowsPreferences ? null : Preferences.ReadProblem;

    /// <summary>Preferences is shown: the phone's top bar offers to close it instead of opening it.</summary>
    public bool ShowsPreferences => Current == PreferencesNav.Page;

    /// <summary>The connection, as the sidebar shows it: a port another program holds is named too.</summary>
    public string Status => IsConnecting ? Localizer.Instance["Status_Connecting"]
        : reader.Port is { } p ? ReaderPageViewModel.Label(p)
        : reader.BusyPort is { } busy ? Localizer.Instance.Format("Status_PortBusy", ReaderPageViewModel.Label(busy))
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

    /// <summary>Closing was asked for during an update: the shell asks whether to stop it first.</summary>
    [ObservableProperty]
    public partial bool AsksToClose { get; private set; }

    /// <summary>The user chose to stop the update and close: the app closes once it ended.</summary>
    [ObservableProperty]
    public partial bool IsClosing { get; private set; }

    internal ReaderService Reader => reader;

    /// <summary>
    /// Whether the app may close now: yes unless an update runs, which closing would cut off mid-record and leave
    /// unfinished in the record; then the shell asks first (<see cref="AsksToClose"/>) and the answer is no.
    /// </summary>
    public bool MayClose()
    {
        if (!reader.IsFlashing)
        {
            return true;
        }

        AsksToClose = true;
        return false;
    }

    /// <summary>
    /// The platform's back button (Android's; a mouse's back button or Alt+Left on the desktop): on Preferences it goes
    /// back to the page shown before, posted as a view's call is. Anywhere else during an update it shows the update,
    /// as leaving the app could cut it off. Otherwise the platform handles it.
    /// </summary>
    /// <returns>Whether the button was handled here.</returns>
    public bool Back()
    {
        if (ShowsPreferences)
        {
            FromView.Apply(LeavePreferences);
            return true;
        }

        if (reader.IsFlashing)
        {
            FromView.Apply(() => Show(FirmwareNav));
            return true;
        }

        return false;
    }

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

            // While Preferences shows, this is the page shown before it.
            openedFrom = Items.FirstOrDefault(i => i.Page == oldValue);
        }

        newValue.IsShown = true;

        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(ShowsPreferences));
    }

    /// <summary>Closing is called off: an update still running goes on.</summary>
    [RelayCommand]
    private Task KeepUpdatingAsync()
    {
        AsksToClose = false;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Stops the update, waits for its end, then lets the app close (<see cref="ReadyToClose"/>): after
    /// <see cref="StopLimit"/> it closes anyway, and the record keeps the update unfinished. An update that ended in an
    /// error (a bug) does not close the app: the error reaches the crash handler.
    /// </summary>
    [RelayCommand]
    private async Task StopAndCloseAsync()
    {
        IsClosing = true;
        await reader.StopFlashAsync(StopLimit);
        ReadyToClose?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private Task OpenPreferencesAsync()
    {
        if (!ShowsPreferences)
        {
            Show(PreferencesNav);
        }

        return Task.CompletedTask;
    }

    /// <summary>Goes back from Preferences to the page shown before it, or to the reader.</summary>
    [RelayCommand]
    private Task ClosePreferencesAsync()
    {
        LeavePreferences();
        return Task.CompletedTask;
    }

    private void LeavePreferences()
    {
        if (ShowsPreferences)
        {
            Show(openedFrom ?? ReaderNav);
        }
    }

    [RelayCommand]
    private Task DismissNoticeAsync()
    {
        noticeDismissed = true;
        OnPropertyChanged(nameof(Notice));
        return Task.CompletedTask;
    }

    private void ShowReaderPage() => Show(ReaderNav);

    /// <summary>
    /// Tells the platform that an update runs and how far it is, or that none does, each time that changes: a phone
    /// that went to sleep, or an app Android stopped in the background, would stop the update with it. Called on every
    /// change of the firmware page (its progress, the language) and of <see cref="ReaderService.IsFlashing"/>; only a
    /// different notice reaches the platform.
    /// </summary>
    private void ShowUpdate()
    {
        var notice = reader.IsFlashing
            ? new UpdateNotice(
                Localizer.Instance["Firmware_NoticeChannel"],
                Localizer.Instance["Firmware_NoticeTitle"],
                Localizer.Instance["Firmware_NoticeText"],
                (int)updates.Percent)
            : null;
        if (notice != updateShown)
        {
            updateShown = notice;
            platform.ShowUpdate(notice, () => Dispatcher.UIThread.Post(updates.Unguarded));
        }
    }
}
