namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader page. Before a connection: the converter to connect on (one is named, several are offered as a choice)
/// and why Gatesmith waits for a click. Once connected: the reader's faceplate (model, status, firmware, mode, port,
/// when it was read, read again, disconnect), what it holds with the page that shows or changes each part, and this
/// run's changes.
/// Connecting only reads.
/// </summary>
public sealed partial class ReaderPageViewModel : PageViewModel
{
    /// <summary>How many of this run's changes the page lists.</summary>
    private const int RecentCount = 4;

    private readonly ReaderService reader;
    private readonly PreferencesViewModel preferences;
    private readonly Action settings;
    private readonly Action filters;
    private readonly Action firmware;
    private readonly Action history;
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
        this.settings = settings;
        this.filters = filters;
        this.firmware = firmware;
        this.history = history;
        reader.PropertyChanged += (_, e) =>
        {
            // A write that ran while the page was shown is listed once it ends (a hidden page lists when shown).
            if (e.PropertyName == nameof(ReaderService.IsBusy) && !reader.IsBusy && IsShown)
            {
                ListRecent();
            }

            // A listing, the user's or a watch's, found the ports; a connect, the user's or a watch's, picks its own.
            if (e.PropertyName is nameof(ReaderService.Ports) or nameof(ReaderService.Connecting))
            {
                ShowPorts();
            }

            Refresh();
        };

        // Technical details on or off changes what problems and the details line say; automatic connection, why the
        // page waits.
        preferences.PropertyChanged += (_, _) => Refresh();
        reader.ListPorts();
    }

    /// <summary>One line under the title before a reader is read: what connecting does, or where to plug in.</summary>
    public string? Subheading => ShowsReader ? null : L[NoPorts ? "Reader_NoPortsSub" : "Reader_ConnectHelp"];

    /// <summary>What to do with no converter plugged in.</summary>
    public IReadOnlyList<HelpStep> PlugSteps { get; } = [new(1, "Reader_PlugStep"), new(2, "Reader_WireStep")];

    /// <summary>This run's last changes (since the app opened, on any connection), newest first.</summary>
    public IReadOnlyList<HistoryRow> Recent { get; private set; } = [];

    public bool HasRecent => Recent.Count > 0;

    public bool IsConnected => reader.Port is not null;

    /// <summary>A connection is opening and reading the reader for the first time.</summary>
    public bool IsConnecting => reader.Connecting is not null;

    /// <summary>Connected and done connecting: the faceplate shows, read or not (<see cref="ShowsHolds"/>).</summary>
    public bool ShowsReader => IsConnected && !IsConnecting;

    public bool IsBusy => reader.IsBusy;

    /// <summary>No reader is connected and no converter was found.</summary>
    public bool NoPorts => Idle && reader.Ports.Count == 0;

    /// <summary>No reader is connected and there is a port to connect on, or a connection is starting on one.</summary>
    public bool CanConnect => !ShowsReader && reader.Ports.Count > 0;

    /// <summary>The only converter plugged in: named, with no choice to make.</summary>
    public bool OnePort => CanConnect && reader.Ports.Count == 1;

    /// <summary>More than one converter: the user picks the one the reader is wired to.</summary>
    public bool ManyPorts => CanConnect && reader.Ports.Count > 1;

    /// <summary>The converter ports to pick from; one is always picked while there are any, a Z-397 first.</summary>
    public IReadOnlyList<Choice> Ports { get; private set; } = [];

    /// <summary>The only converter's name: a Z-397, or another USB serial converter.</summary>
    public string? PortName => OnePort ? L[reader.Ports[0].IsZ397 ? "Reader_Z397" : "Reader_OtherConverter"] : null;

    /// <summary>Where the only converter is.</summary>
    public string? PortWhere => OnePort ? L.Format("Reader_PortWhere", reader.Ports[0].Name) : null;

    /// <summary>
    /// What Connect says when it is not reading: to try a port in use now (it connects by itself once free), to
    /// connect again after a problem, or to connect.
    /// </summary>
    public string ConnectText => L[reader.BusyPort is not null ? "Reader_TryNow"
        : reader.Problem is not null ? "Reader_ConnectAgain"
        : "Reader_Connect"];

    /// <summary>A port in use, which clears by itself, is a warning; any other problem beside Connect, a fault.
    /// </summary>
    public Tone ProblemTone => reader.BusyPort is not null ? Tone.Warn : Tone.Bad;

    /// <summary>
    /// Why Gatesmith waits for a click instead of connecting by itself; null while connecting or after a problem,
    /// which says what to do.
    /// </summary>
    public string? WaitReason => !CanConnect || IsConnecting || ConnectProblem is not null ? null
        : !preferences.Current.AutoConnect ? L["Reader_AutoOff"]
        : reader.Ports.Count(p => p.IsZ397) switch
        {
            0 => L["Reader_AutoNoZ397"],
            1 => L["Reader_AutoWaits"],
            _ => L["Reader_AutoMany"],
        };

    /// <summary>Automatic connection is off: the page offers to turn it on.</summary>
    public bool OffersAutoConnect => WaitReason is not null && !preferences.Current.AutoConnect;

    /// <summary>The reader's product name, or that the model is unknown.</summary>
    public string? Model => Device is { } d ? ModelText(d) : null;

    public string? Firmware => Device is { } d ? FirmwareText(d) : null;

    /// <summary>The firmware version alone, for the list of what the reader holds.</summary>
    public string? FirmwareVersion => Device?.Firmware.ToString();

    /// <summary>
    /// The reader's status light: on once read, unless it waits in update mode or an update runs. A port that opened
    /// on a reader that did not answer keeps it off.
    /// </summary>
    public bool StatusOk => HasRead && reader.State is ReaderState.Current or ReaderState.Stale && !reader.IsFlashing;

    /// <summary>What the status light says.</summary>
    public string Status => L[reader.IsFlashing ? "Reader_StatusUpdating"
        : reader.State is ReaderState.UpdateMode or ReaderState.UpdateModeStuck ? "Reader_StatusUpdateMode"
        : HasRead ? "Reader_StatusConnected"
        : "Reader_StatusNotRead"];

    /// <summary>The reader answered a read on this connection.</summary>
    public bool HasRead => reader.Last is not null;

    /// <summary>What the reader holds, and this run's last changes: once a connection read the reader.</summary>
    public bool ShowsHolds => ShowsReader && HasRead;

    /// <summary>The port the reader is on, as the user knows it.</summary>
    public string? Port => reader.Port is { } p ? Label(p) : null;

    /// <summary>When the reader was last read.</summary>
    public string? ReadAt => reader.ReadAt is { } at ? L.Format("Reader_ReadAt", at.ToString("t", L.Culture)) : null;

    /// <summary>The mode the parameters report, or null when they were not read.</summary>
    public string? Mode => reader.Last?.Params is { } p ? ParamTexts.Mode(p.Mode) : null;

    /// <summary>What the mode means for the cards the reader lets through.</summary>
    public string? ModeHelp => reader.Last?.Params is { } p ? ParamTexts.ModeHelp(p.Mode) : null;

    /// <summary>The output to the controller: its protocol, or null when the settings were not read.</summary>
    public string? Output => reader.Last?.Params is { } p ? ParamTexts.Held(p, ParamField.Protocol) : null;

    /// <summary>
    /// The rest of the settings the Settings page offers, in one line: the lists with their values, then the switches
    /// that are on.
    /// </summary>
    public string? OutputDetail => reader.Last is { Params: { } p } r && Offered(r) is { Length: > 0 } offered
        ? Summary(p, offered)
        : null;

    /// <summary>The Settings page can change this reader's settings.</summary>
    public bool CanChangeSettings => reader.Last is { } r && Offered(r).Length > 0;

    /// <summary>How many filters are on and off, that none show, or that a Z-2 makes parameters cards.</summary>
    public string? FiltersSummary => reader.Last is null ? null
        : MakesCards ? L["Reader_FiltersCard"]
        : FilterSet is { } s && FilterFields.All.Count(s.Get) is var on
            ? L.Format("Reader_FiltersOnOff", on, FilterFields.All.Length - on)
            : L["Reader_FiltersNotShown"];

    /// <summary>How the filters change on this model, or where to see why none show.</summary>
    public string? FiltersDetail => reader.Last is not { } r ? null
        : MakesCards ? L["Reader_FiltersCardDetail"]
        : FilterSet is null ? L["Reader_FiltersWhy"]
        : r.Capabilities.FilterWrite switch
        {
            FilterWriteKind.Tlv => null,
            FilterWriteKind.AutoOnly => L["Reader_FiltersAuto"],
            _ => L["Reader_FiltersReadOnly"],
        };

    /// <summary>
    /// A Z-2 desktop reader, up to date: it sets no filters of its own, and the Filters page makes parameters cards
    /// with it for other readers.
    /// </summary>
    public bool MakesCards =>
        reader.Last is { } r && r.Capabilities.MakesCards && reader.State == ReaderState.Current;

    /// <summary>Gatesmith knows the model and changes it: the list of what it holds leads to the pages.</summary>
    public bool CanChange => reader.Last is { Device.Model: not null, Capabilities.ReadsParams: true };

    /// <summary>What to know about this read: out of date, settings not read, or what Gatesmith cannot do.</summary>
    public string? Note => UpdateNoteOf(reader, "Reader_NoteUpdateMode") ?? (reader.Last, reader.State) switch
    {
        // An update comes first (above): a reader left in update mode may not answer a read at all.
        (null, _) => null,
        (_, ReaderState.Stale) => L["Reader_NoteStale"],
        ({ Device.Model: null }, _) => L["Reader_NoteUnknown"],
        ({ Capabilities.MakesCards: true }, _) => L["Reader_NoteCard"],
        ({ Capabilities.ReadsParams: false }, _) => L["Reader_NoteDesktop"],
        ({ } r, _) => ParamsNote(r),
    };

    /// <summary>
    /// The note warns while what is shown may be out of date or the reader may wait in update mode; otherwise it only
    /// informs.
    /// </summary>
    public Tone NoteTone => reader.State is not ReaderState.Current ? Tone.Warn : Tone.None;

    /// <summary>Reading again mends what the note says: a stale read, or settings refused or cut short.</summary>
    public bool NoteOffersRead =>
        Note is not null && !reader.IsFlashing && (reader.State == ReaderState.Stale
            || (reader.State == ReaderState.Current
                && reader.Last is { Params: null, ParamsRead: BlockRead.Refused or BlockRead.TooShort }));

    /// <summary>The note leads to the Firmware page: <see cref="MayFinishUpdate"/>.</summary>
    public bool NoteOffersUpdate => MayFinishUpdate(reader);

    /// <summary>The raw identity and replies, with technical details on.</summary>
    public string? Technical => preferences.Current.ShowTechnical && reader.Last is { } r
        ? L.Format("Reader_Technical", Describe(r, reader.Port))
        : null;

    /// <summary>What went wrong, above the page; while the ports are offered it shows beside them instead.</summary>
    public string? Problem => CanConnect ? null : ConnectProblem;

    /// <summary>
    /// What went wrong, shown beside the ports while they are offered, where Connect can try again: a failed connect
    /// (a port in use, a reader that did not answer) or a lost connection.
    /// </summary>
    public string? ConnectProblem => IsConnecting ? null : reader.Problem?.Text(preferences.Current.ShowTechnical);

    private static Localizer L => Localizer.Instance;

    private DeviceInfo? Device => reader.Last?.Device;

    private FilterSet? FilterSet => FilterTexts.AsRead(reader.Last);

    /// <summary>Neither connected nor connecting.</summary>
    private bool Idle => !IsConnected && !IsConnecting;

    /// <summary>The reader's product name and firmware: "Matrix-II MF-I · Firmware 0.0.15".</summary>
    internal static string Identity(DeviceInfo d) => $"{ModelText(d)} · {FirmwareText(d)}";

    /// <summary>The reader's product name, or that the model is unknown.</summary>
    internal static string ModelText(DeviceInfo d) => d.Model is { } m ? ModelName.Display(m) : L["Reader_Unknown"];

    internal static string FirmwareText(DeviceInfo d) => L.Format("Reader_Firmware", d.Firmware);

    /// <summary>
    /// What a firmware update means for the reader now: one runs; or one did not finish, so the reader may wait in
    /// update mode (<paramref name="waitingKey"/>: the page's words), and maybe none can start here. Null when neither.
    /// </summary>
    internal static string? UpdateNoteOf(ReaderService reader, string waitingKey) =>
        reader.IsFlashing ? L["Reader_NoteUpdating"]
        : reader.State switch
        {
            ReaderState.UpdateMode => L[waitingKey],
            ReaderState.UpdateModeStuck => L["Firmware_BootModeStuck"],
            _ => null,
        };

    /// <summary>
    /// An update did not finish and may start again here (not while one runs): a page may lead to the Firmware page.
    /// Not when it cannot start here (<see cref="ReaderState.UpdateModeStuck"/>), which the note says.
    /// </summary>
    internal static bool MayFinishUpdate(ReaderService reader) =>
        reader.State == ReaderState.UpdateMode && !reader.IsFlashing;

    /// <summary>Why a read that asked for the parameters has none: refused, or too short. Null otherwise.</summary>
    internal static string? ParamsNote(ReadResult r) => r switch
    {
        { Params: not null } => null,
        { ParamsRead: BlockRead.Refused } => L["Reader_NoteRefused"],
        { ParamsRead: BlockRead.TooShort } => L["Reader_NoteTooShort"],
        _ => null,
    };

    /// <summary>The port as the user knows it: its name and what the converter is.</summary>
    internal static string Label(ReaderPort p) => L.Format(p.IsZ397 ? "Reader_PortZ397" : "Reader_PortOther", p.Name);

    /// <summary>Lists this run's last changes again: one may have been made on another page.</summary>
    internal override void OnShown()
    {
        ListRecent();
        Refresh();
    }

    /// <summary>The settings the Settings page offers for this read.</summary>
    private static ParamField[] Offered(ReadResult r) =>
        r.Params is { } p ? ParamEdits.Offered(r.Device, p) : [];

    /// <summary>"Interface: Auto, Code type: Direct transmission. On: Restrict TM."</summary>
    private static string Summary(ParamBlock p, ParamField[] offered)
    {
        var lists = offered
            .Where(f => f != ParamField.Protocol && !ParamTexts.IsSwitch(f))
            .Select(f => $"{ParamTexts.Caption(f)}: {ParamTexts.Held(p, f)}");
        var on = offered
            .Where(f => ParamTexts.IsSwitch(f) && ParamFields.Value(p, f) == 1)
            .Select(ParamTexts.Caption)
            .ToList();
        var switches = on.Count > 0 ? L.Format("Reader_SwitchesOn", string.Join(", ", on)) : L["Reader_SwitchesOff"];
        return string.Join(", ", lists) is { Length: > 0 } listed ? $"{listed}. {switches}" : switches;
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

    /// <summary>
    /// Lists the ports as the service has them, keeping the one picked while it is there; a connection that starts
    /// picks its port, so the list shows the one being read.
    /// </summary>
    private void ShowPorts()
    {
        if (reader.Connecting is { } connecting)
        {
            selected = connecting;
        }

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
    private Task ConnectAsync() => selected is { } p && !IsConnecting ? reader.ConnectAsync(p) : Task.CompletedTask;

    [RelayCommand]
    private Task ReadAgainAsync() => reader.ReadAsync();

    [RelayCommand]
    private Task DisconnectAsync() => reader.DisconnectAsync();

    /// <summary>
    /// Turns automatic connection on. The next watch connects only if one Z-397 is plugged in and was not connected or
    /// tried since it was plugged in.
    /// </summary>
    [RelayCommand]
    private Task ConnectByItselfAsync()
    {
        preferences.AutoConnect = true;
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenSettingsAsync()
    {
        settings();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenFiltersAsync()
    {
        filters();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenFirmwareAsync()
    {
        firmware();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task OpenHistoryAsync()
    {
        history();
        return Task.CompletedTask;
    }
}
