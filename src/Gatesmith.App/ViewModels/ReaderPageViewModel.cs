namespace Gatesmith.App.ViewModels;

using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader dashboard: pick the converter's port and connect, then what the reader is (model, firmware, mode) and the
/// tasks for it. Connecting only reads.
/// </summary>
public sealed partial class ReaderPageViewModel : PageViewModel
{
    /// <summary>How many of this run's changes the page lists.</summary>
    private const int RecentCount = 4;

    private readonly ReaderService reader;
    private readonly PreferencesViewModel preferences;
    private ReaderPort? selected;

    public ReaderPageViewModel(
        ReaderService reader,
        PreferencesViewModel preferences,
        Action settings,
        Action filters,
        Action firmware,
        Action history)
        : base("Nav_Reader")
    {
        this.reader = reader;
        this.preferences = preferences;
        SettingsTask = new TaskCard("Nav_Settings", "Task_Settings", settings);
        FiltersTask = new TaskCard("Nav_Filters", "Task_Filters", filters);
        FirmwareTask = new TaskCard("Task_Firmware", "Task_FirmwareAbout", firmware);
        HistoryTask = new TaskCard("Nav_History", "Task_History", history);
        reader.PropertyChanged += (_, e) =>
        {
            // A write that ran while the page was shown is listed once it ends (a hidden page lists when shown).
            if (e.PropertyName == nameof(ReaderService.IsBusy) && !reader.IsBusy && IsShown)
            {
                ListRecent();
            }

            // A listing, the user's or a watch's, found the ports.
            if (e.PropertyName == nameof(ReaderService.Ports))
            {
                ShowPorts();
            }

            Refresh();
        };

        // Technical details on or off changes what problems and the details line say.
        preferences.PropertyChanged += (_, _) => Refresh();
        reader.ListPorts();
    }

    public TaskCard SettingsTask { get; }

    public TaskCard FiltersTask { get; }

    public TaskCard FirmwareTask { get; }

    public TaskCard HistoryTask { get; }

    /// <summary>This run's last changes (since the app opened, on any connection), newest first.</summary>
    public IReadOnlyList<HistoryRow> Recent { get; private set; } = [];

    public bool HasRecent => Recent.Count > 0;

    public bool IsConnected => reader.Port is not null;

    /// <summary>A connection is opening and reading the reader for the first time.</summary>
    public bool IsConnecting => reader.Connecting is not null;

    /// <summary>What is being connected to, beside a spinner; null when nothing is.</summary>
    public string? ConnectingTo =>
        reader.Connecting is { } p ? Localizer.Instance.Format("Reader_ConnectingTo", Label(p)) : null;

    /// <summary>The reader as read, once a connection has read it.</summary>
    public bool ShowsReader => IsConnected && !IsConnecting;

    public bool IsBusy => reader.IsBusy;

    /// <summary>No reader is connected and no converter was found.</summary>
    public bool NoPorts => Idle && reader.Ports.Count == 0;

    /// <summary>No reader is connected, and there is a port to connect on.</summary>
    public bool CanConnect => Idle && reader.Ports.Count > 0;

    /// <summary>The converter ports to pick from; one is always picked while there are any, a Z-397 first.</summary>
    public IReadOnlyList<Choice> Ports { get; private set; } = [];

    /// <summary>The reader's product name, or that the model is unknown.</summary>
    public string? Model => Device is { } d ? ModelText(d) : null;

    public string? Firmware => Device is { } d ? FirmwareText(d) : null;

    /// <summary>The mode the parameters report, or null when they were not read.</summary>
    public string? Mode => reader.Last?.Params is { } p ? ParamTexts.Mode(p.Mode) : null;

    /// <summary>What the mode means for the cards the reader lets through.</summary>
    public string? ModeHelp => reader.Last?.Params is { } p ? ParamTexts.ModeHelp(p.Mode) : null;

    /// <summary>Where the reader is connected and when it was read.</summary>
    public string? Connection => reader.Port is { } p && reader.ReadAt is { } at
        ? Localizer.Instance.Format("Reader_ConnectedOn", Label(p), at.ToString("t", Localizer.Instance.Culture))
        : null;

    /// <summary>What to know about this read: out of date, settings not read, or what Gatesmith cannot do.</summary>
    public string? Note => (reader.Last, reader.State) switch
    {
        (null, _) => null,
        (_, ReaderState.UpdateModeStuck) => Localizer.Instance["Firmware_BootModeStuck"],
        (_, ReaderState.UpdateMode) => Localizer.Instance["Reader_NoteUpdateMode"],
        (_, ReaderState.Stale) => Localizer.Instance["Reader_NoteStale"],
        ({ Device.Model: null }, _) => Localizer.Instance["Reader_NoteUnknown"],
        ({ Capabilities.ReadsParams: false }, _) => Localizer.Instance["Reader_NoteDesktop"],
        ({ } r, _) => ParamsNote(r),
    };

    /// <summary>The raw identity and replies, with technical details on.</summary>
    public string? Technical => preferences.Current.ShowTechnical && reader.Last is { } r
        ? Localizer.Instance.Format("Reader_Technical", Describe(r, reader.Port))
        : null;

    /// <summary>What went wrong, above the page; while the ports are offered it shows beside them instead.</summary>
    public string? Problem => CanConnect ? null : ProblemText;

    /// <summary>
    /// What went wrong, beside the ports while they are offered: there it is about connecting (a port in use, a
    /// reader that did not answer). Null otherwise.
    /// </summary>
    public string? ConnectProblem => CanConnect ? ProblemText : null;

    private DeviceInfo? Device => reader.Last?.Device;

    private string? ProblemText => reader.Problem?.Text(preferences.Current.ShowTechnical);

    /// <summary>Neither connected nor connecting: the page offers the ports.</summary>
    private bool Idle => !IsConnected && !IsConnecting;

    /// <summary>The reader's product name and firmware: "Matrix-II MF-I · Firmware 0.0.15".</summary>
    internal static string Identity(DeviceInfo d) => $"{ModelText(d)} · {FirmwareText(d)}";

    /// <summary>The reader's product name, or that the model is unknown.</summary>
    internal static string ModelText(DeviceInfo d) =>
        d.Model is { } m ? ModelName.Display(m) : Localizer.Instance["Reader_Unknown"];

    internal static string FirmwareText(DeviceInfo d) => Localizer.Instance.Format("Reader_Firmware", d.Firmware);

    /// <summary>Why a read that asked for the parameters has none: refused, or too short. Null otherwise.</summary>
    internal static string? ParamsNote(ReadResult r) => r switch
    {
        { Params: not null } => null,
        { ParamsRead: BlockRead.Refused } => Localizer.Instance["Reader_NoteRefused"],
        { ParamsRead: BlockRead.TooShort } => Localizer.Instance["Reader_NoteTooShort"],
        _ => null,
    };

    /// <summary>The port as the user knows it: its name and what the converter is.</summary>
    internal static string Label(ReaderPort p) =>
        Localizer.Instance.Format(p.IsZ397 ? "Reader_PortZ397" : "Reader_PortOther", p.Name);

    /// <summary>Lists this run's last changes again: one may have been made on another page.</summary>
    internal override void OnShown()
    {
        ListRecent();
        Refresh();
    }

    private static string Describe(ReadResult r, ReaderPort? port)
    {
        var parts = new List<string>
        {
            $"model {r.Device.ModelByte}, version {r.Device.VersionText}",
            $"28 {Hex.Format(r.Device.Raw)}",
        };
        if (r.ParamsStatus is { } s)
        {
            parts.Add($"2A status {s:X2}" + (r.Params is { } p ? $" {Hex.Format(p.Raw)}" : string.Empty));
        }

        if (port is { UsbId.Length: > 0 })
        {
            parts.Add($"USB {port.UsbId}");
        }

        return string.Join("; ", parts);
    }

    /// <summary>Lists the ports as the service has them, keeping the one picked while it is there.</summary>
    private void ShowPorts()
    {
        if (selected is null || !reader.Ports.Contains(selected))
        {
            selected = reader.Ports.FirstOrDefault(p => p.IsZ397) ?? reader.Ports.FirstOrDefault();
        }

        Ports = [.. reader.Ports.Select(p => new Choice(() => Label(p), () => p == selected, () => Pick(p)))];
    }

    private void Pick(ReaderPort p)
    {
        selected = p;
        foreach (var c in Ports)
        {
            c.Refresh();
        }
    }

    /// <summary>Lists this run's last changes; History says what kept any from being read.</summary>
    private void ListRecent() =>
        Recent = [.. HistoryRow.ThisRun(reader, () => preferences.Current.ShowTechnical).Rows.Take(RecentCount)];

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private Task LookAgainAsync()
    {
        reader.ListPorts();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ConnectAsync() => selected is { } p ? reader.ConnectAsync(p) : Task.CompletedTask;

    [RelayCommand]
    private Task ReadAgainAsync() => reader.ReadAsync();

    [RelayCommand]
    private Task DisconnectAsync() => reader.DisconnectAsync();
}
