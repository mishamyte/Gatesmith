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
        reader.PropertyChanged += (_, _) => Refresh();

        // Technical details on or off changes what problems and the details line say.
        preferences.PropertyChanged += (_, _) => Refresh();
        ListPorts();
    }

    public TaskCard SettingsTask { get; }

    public TaskCard FiltersTask { get; }

    public TaskCard FirmwareTask { get; }

    public TaskCard HistoryTask { get; }

    public bool IsConnected => reader.Port is not null;

    public bool IsBusy => reader.IsBusy;

    /// <summary>No reader is connected and no converter was found.</summary>
    public bool NoPorts => !IsConnected && reader.Ports.Count == 0;

    /// <summary>No reader is connected, and there is a port to connect on.</summary>
    public bool CanConnect => !IsConnected && reader.Ports.Count > 0;

    /// <summary>The converter ports to pick from; one is always picked while there are any, a Z-397 first.</summary>
    public IReadOnlyList<Choice> Ports { get; private set; } = [];

    /// <summary>The reader's product name, or that the model is unknown.</summary>
    public string? Model => Device switch
    {
        null => null,
        { Model: { } m } => ModelName.Display(m),
        _ => Localizer.Instance["Reader_Unknown"],
    };

    public string? Firmware => Device is { } d ? Localizer.Instance.Format("Reader_Firmware", d.Firmware) : null;

    /// <summary>The mode the parameters report, or null when they were not read.</summary>
    public string? Mode => reader.Last?.Params?.Mode switch
    {
        null => null,
        0 => Localizer.Instance["Mode_Reader"],
        1 => Localizer.Instance["Mode_Protected"],
        2 => Localizer.Instance["Mode_OwnKey"],
        var m => Localizer.Instance.Format("Mode_Other", m),
    };

    /// <summary>Where the reader is connected and when it was read.</summary>
    public string? Connection => reader.Port is { } p && reader.ReadAt is { } at
        ? Localizer.Instance.Format("Reader_ConnectedOn", Label(p), at.ToString("t", Localizer.Instance.Culture))
        : null;

    /// <summary>What Gatesmith cannot do with this reader, if anything.</summary>
    public string? Note => reader.Last switch
    {
        null => null,
        { Device.Model: null } => Localizer.Instance["Reader_NoteUnknown"],
        { Capabilities.ReadsParams: false } => Localizer.Instance["Reader_NoteDesktop"],
        { Params: null } => Localizer.Instance["Reader_NoteNoParams"],
        _ => null,
    };

    /// <summary>The raw identity and replies, with technical details on.</summary>
    public string? Technical => preferences.Current.ShowTechnical && reader.Last is { } r
        ? Localizer.Instance.Format("Reader_Technical", Describe(r, reader.Port))
        : null;

    public string? Problem => reader.Problem?.Text(preferences.Current.ShowTechnical);

    private DeviceInfo? Device => reader.Last?.Device;

    /// <summary>The port as the user knows it: its name and what the converter is.</summary>
    internal static string Label(ReaderPort p) =>
        Localizer.Instance.Format(p.IsZ397 ? "Reader_PortZ397" : "Reader_PortOther", p.Name);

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

    private void ListPorts()
    {
        reader.ListPorts();
        if (selected is null || !reader.Ports.Contains(selected))
        {
            selected = reader.Ports.FirstOrDefault(p => p.IsZ397) ?? reader.Ports.FirstOrDefault();
        }

        Ports = [.. reader.Ports.Select(p => new Choice(() => Label(p), () => p == selected, () => Pick(p)))];
        Refresh();
    }

    private void Pick(ReaderPort p)
    {
        selected = p;
        foreach (var c in Ports)
        {
            c.Refresh();
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private Task LookAgainAsync()
    {
        ListPorts();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ConnectAsync() => selected is { } p ? reader.ConnectAsync(p) : Task.CompletedTask;

    [RelayCommand]
    private Task ReadAgainAsync() => reader.ReadAsync();

    [RelayCommand]
    private Task DisconnectAsync() => reader.DisconnectAsync();
}
