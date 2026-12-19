namespace Gatesmith.App.ViewModels;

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
    private bool noticeDismissed;

    /// <summary>
    /// The page shown before Preferences, however it was opened, for the phone's close button and the back button.
    /// </summary>
    private NavItem? openedFrom;

    public MainViewModel(PreferencesViewModel preferences, ReaderService reader, IPlatform platform)
    {
        this.reader = reader;
        Preferences = preferences;
        AutoConnect = new AutoConnect(reader, () => preferences.Current.AutoConnect);
        FirmwareNav = Nav(new FirmwarePageViewModel(reader, preferences, platform, ShowReaderPage));
        var settingsPage = new SettingsPageViewModel(reader, preferences, ShowReaderPage, ShowFirmwarePage);
        SettingsNav = Nav(settingsPage);
        FiltersPage = new FiltersPageViewModel(reader, preferences, ShowReaderPage, ShowFirmwarePage);
        FiltersNav = Nav(FiltersPage);
        HistoryNav = Nav(new HistoryPageViewModel(reader, preferences, settingsPage, () => Show(SettingsNav)));
        PreferencesNav = Nav(preferences);
        ReaderNav = Nav(new ReaderPageViewModel(
            reader,
            preferences,
            platform,
            () => Show(SettingsNav),
            () => Show(FiltersNav),
            ShowFirmwarePage,
            () => Show(HistoryNav)));
        Items = [ReaderNav, SettingsNav, FiltersNav, FirmwareNav, HistoryNav, PreferencesNav];
        Current = ReaderNav.Page;
        ListPorts();
        reader.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ReaderService.Ports))
            {
                ListPorts();
            }

            if (e.PropertyName is nameof(ReaderService.Port) or nameof(ReaderService.Last))
            {
                foreach (var port in PortChoices)
                {
                    port.Refresh();
                }
            }

            if (e.PropertyName is nameof(ReaderService.IsBusy))
            {
                OnPropertyChanged(nameof(CanSwitchNow));
            }

            if (e.PropertyName is nameof(ReaderService.Port) or nameof(ReaderService.Connecting)
                or nameof(ReaderService.BusyPort) or nameof(ReaderService.State))
            {
                OnPropertyChanged(nameof(IsConnected));
                OnPropertyChanged(nameof(IsConnecting));
                OnPropertyChanged(nameof(IsQuiet));
                OnPropertyChanged(nameof(Status));
                OnPropertyChanged(nameof(ShowsPortChip));
                OnPropertyChanged(nameof(PortName));
            }

            // An update that ended while the question showed leaves nothing to stop: its result shows instead.
            if (e.PropertyName is nameof(ReaderService.IsFlashing) && !reader.IsFlashing && !IsClosing)
            {
                AsksToClose = false;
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

    /// <summary>
    /// The converters plugged in, to switch between when there are two or more (the sidebar's status, the phone's port
    /// chip): the one connected is picked, and picking another connects to it, which ends this session first and reads
    /// the reader there. Refused while an operation runs, as every connect is.
    /// </summary>
    public IReadOnlyList<Choice> PortChoices { get; private set; } = [];

    /// <summary>Two or more converters are plugged in: the status opens the port menu.</summary>
    public bool CanSwitchPorts => reader.Ports.Count > 1;

    /// <summary>The port menu's items can be picked: nothing runs.</summary>
    public bool CanSwitchNow => !reader.IsBusy;

    /// <summary>How many converters the port menu lists.</summary>
    public string PortsHeading => Localizer.Instance.Format("Ports_Heading", reader.Ports.Count);

    /// <summary>
    /// The phone's top bar shows the connected port, which opens the port menu, with two or more converters plugged in.
    /// </summary>
    public bool ShowsPortChip => CanSwitchPorts && reader.Port is not null;

    /// <summary>The connected port's name, for the phone's port chip.</summary>
    public string? PortName => reader.Port?.Name;

    /// <summary>Connected, but the reader stopped answering: the status light is a hollow ring.</summary>
    public bool IsQuiet => reader.State == ReaderState.NotAnswering;

    /// <summary>A connection is opening and reading the reader for the first time (the status spins).</summary>
    public bool IsConnecting => reader.Connecting is not null;

    /// <summary>
    /// That the saved preferences could not be read, on every page but Preferences (which says so itself) until
    /// dismissed; null otherwise.
    /// </summary>
    public string? Notice => noticeDismissed || ShowsPreferences ? null : Preferences.ReadProblem;

    /// <summary>Preferences is shown: the phone's top bar offers to close it instead of opening it.</summary>
    public bool ShowsPreferences => Current == PreferencesNav.Page;

    /// <summary>
    /// The connection, as the sidebar shows it: a port another program holds is named too, and a reader that stopped
    /// answering says so.
    /// </summary>
    public string Status => IsConnecting ? Localizer.Instance["Status_Connecting"]
        : reader.Port is { } p
            ? IsQuiet ? Localizer.Instance.Format("Status_NotAnswering", ReaderPageViewModel.Label(p))
            : ReaderPageViewModel.Label(p)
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

    /// <summary>The Filters page, whose wait for master mode the app's timer moves on.</summary>
    internal FiltersPageViewModel FiltersPage { get; }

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
            FromView.Apply(ShowFirmwarePage);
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

    /// <summary>Lists the converters for the port menu again: one choice per port plugged in.</summary>
    private void ListPorts()
    {
        PortChoices = [.. reader.Ports.Select(PortChoice)];
        OnPropertyChanged(nameof(PortChoices));
        OnPropertyChanged(nameof(CanSwitchPorts));
        OnPropertyChanged(nameof(PortsHeading));
        OnPropertyChanged(nameof(ShowsPortChip));
    }

    /// <summary>
    /// A port in the port menu: its name, and the reader connected or read on it this run. Picking it connects, which
    /// <see cref="ReaderService.ConnectAsync"/> refuses while an operation runs.
    /// </summary>
    private Choice PortChoice(ReaderPort port) => new(
        () => ReaderPageViewModel.Label(port),
        () => reader.Port == port,
        () => FromView.Apply(async () => await reader.ConnectAsync(port)),
        () => PortDetail(port));

    private string PortDetail(ReaderPort port)
    {
        var l = Localizer.Instance;
        return reader.Port == port
            ? reader.Last is { } r
                ? l.Format("Ports_ConnectedNow", ReaderPageViewModel.ModelText(r.Device))
                : l["Ports_ConnectedNotRead"]
            : reader.ReadOn(port) is { } read
                ? l.Format("Ports_ReadAt", ReaderPageViewModel.ModelText(read.Device), read.At.ToString("t", l.Culture))
                : l["Ports_NotRead"];
    }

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

    private void ShowFirmwarePage() => Show(FirmwareNav);
}
