namespace Gatesmith.App.Readers;

using CommunityToolkit.Mvvm.ComponentModel;
using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader the app works with: the converter ports, the open connection and what was last read from it. Listing,
/// connecting, reading and disconnecting report a device failure as <see cref="Problem"/> instead of throwing; a change
/// reports how it went in the <see cref="ChangeApply{TWrite}"/> it returns, a firmware update in the
/// <see cref="FlashRun"/>. Anything else is a bug and reaches the crash handler, unless the device layer reports it as
/// a device failure because a write went out: then it shows as that failure, and the session's traffic log keeps it
/// whole while the log works. One operation runs at a time. Firmware goes through <paramref name="flasher"/>: with
/// none, the app checks files but installs none.
/// </summary>
public sealed partial class ReaderService(
    SessionStore store, IReaderPorts ports, string tool, IFlasher? flasher = null) : ObservableObject
{
    private readonly List<string> sessions = [];

    /// <summary>The reader read last on each port this run, and when: the port menu names it.</summary>
    private readonly Dictionary<string, (DeviceInfo Device, DateTimeOffset At)> readOn = [];
    private ReaderConnection? connection;

    /// <summary>
    /// The reader an unfinished update last ran on: it may wait in update mode until a read works, on this connection
    /// or the next.
    /// </summary>
    private DeviceInfo? updating;

    /// <summary>The update <see cref="FlashAsync"/> runs and the Stop it links in, while it runs.</summary>
    private Task<FlashRun?>? flashing;

    /// <summary>The port that <see cref="Problem"/> says another program holds; see <see cref="BusyPort"/>.</summary>
    private ReaderPort? busyPort;

    /// <summary>The last <see cref="IsFreeAsync"/>: a connect waits for it, so as not to find its port held.</summary>
    private Task<bool>? probing;
    private CancellationTokenSource? flashStop;

    /// <summary>Set while the idle check's 28 is out (<see cref="CheckAsync"/>), so no second one goes.</summary>
    private bool checking;

    /// <summary>
    /// What a check heard that started a read (another reader than the one read last, or one before any read worked):
    /// not again for the same answer, so a read that fails is not repeated every few seconds.
    /// </summary>
    private byte[]? heardOther;

    /// <summary>Checks in a row the reader read last did not answer: it is not answering from the second one.</summary>
    private int missed;

    /// <summary>The ports a converter may be on, as last listed.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ReaderPort> Ports { get; private set; } = [];

    /// <summary>The connected port, or null.</summary>
    [ObservableProperty]
    public partial ReaderPort? Port { get; private set; }

    /// <summary>The port being connected to, until its first read ends (the pages show a spinner meanwhile).</summary>
    [ObservableProperty]
    public partial ReaderPort? Connecting { get; private set; }

    /// <summary>
    /// The port the last connect found in use by another program, while <see cref="Problem"/> says so: the next
    /// operation or listing clears both, and so does unplugging it. <see cref="AutoConnect"/> connects to it once
    /// <see cref="IsFreeAsync"/> finds it free, so the problem's promise holds.
    /// </summary>
    public ReaderPort? BusyPort => Problem is { Key: "Error_PortBusy" } ? busyPort : null;

    /// <summary>The last read of the connected reader, or null before one worked.</summary>
    [ObservableProperty]
    public partial ReadResult? Last { get; private set; }

    /// <summary>When <see cref="Last"/> was read.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? ReadAt { get; private set; }

    /// <summary>
    /// <see cref="Last"/> may not be what the reader holds or runs now: a change was sent and the read after it failed,
    /// a firmware update started (a finished one reads again), or an update found the reader answering as another one.
    /// Cleared by the next read that works, or when the connection closes (the read goes too). So while there is a
    /// read, it is set from an update's start until the read after it works, and while the reader may wait in update
    /// mode (<see cref="State"/>); an update that ends having sent no write, on the same reader, leaves it as before.
    /// </summary>
    [ObservableProperty]
    public partial bool IsStale { get; private set; }

    /// <summary>
    /// When the reader read last stopped answering the idle check (<see cref="CheckAsync"/>, two in a row); null while
    /// it answers. Cleared by an answer, a read that works, or when the connection closes. Meanwhile no change starts.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State))]
    public partial DateTimeOffset? QuietSince { get; private set; }

    /// <summary>How many reads worked, on any connection: a page can tell whether one worked since.</summary>
    [ObservableProperty]
    public partial int Reads { get; private set; }

    /// <summary>
    /// Why the last listing, connect, read or disconnect failed, or the read after a change or a finished update, or
    /// that the link was lost while no operation ran (Error_LostIdle); null when it worked. A change reports its own
    /// failures in the <see cref="ChangeApply{TWrite}"/> it returns.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BusyPort))]
    public partial Problem? Problem { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>
    /// A firmware update runs (<see cref="FlashAsync"/>): closing the app now would cut it off mid-record.
    /// </summary>
    public bool IsFlashing => flashStop is not null;

    /// <summary>
    /// Gets the sessions this service started (one per connect, failed ones too, but not one whose folder could not be
    /// made), oldest first.
    /// </summary>
    public IReadOnlyList<string> Sessions => sessions;

    /// <summary>Gets the session of the connection open now, or null if none is.</summary>
    public string? OpenSession => connection?.Steps.Id;

    /// <summary>Gets where the sessions are kept.</summary>
    public SessionStore Store => store;

    /// <summary>Gets why no change can be made on this connection (the record or its log stopped), or null.</summary>
    public string? RecordProblem => connection?.WriteBlocker;

    /// <summary>
    /// Gets whether a page may offer a change (a review, automatic setup) now: the record works, nothing runs, and the
    /// reader answers. A change under review is checked again when sent.
    /// </summary>
    public bool MayChange => RecordProblem is null && !IsBusy && State != ReaderState.NotAnswering;

    /// <summary>Gets <see cref="RecordProblem"/> as a problem to show, or null while the record works.</summary>
    public Problem? NoRecord => RecordProblem is { } why ? new Problem("Settings_NoRecord", why) : null;

    /// <summary>Gets a value indicating whether this app can install firmware.</summary>
    public bool CanFlash => flasher is not null;

    /// <summary>
    /// Gets what the reader read last may be doing now: being updated (<see cref="IsFlashing"/>), as read, changed
    /// since (<see cref="IsStale"/>), not answering (<see cref="QuietSince"/>), or waiting in update mode after an
    /// update that did not finish, where it is not expected to answer reads (an update may start again on it while it
    /// is the reader read last and the record works).
    /// </summary>
    public ReaderState State =>
        IsFlashing ? ReaderState.Updating
        : updating is not null
            ? Last is not null && RecordProblem is null ? ReaderState.UpdateMode : ReaderState.UpdateModeStuck
        : QuietSince is not null ? ReaderState.NotAnswering
        : IsStale ? ReaderState.Stale
        : ReaderState.Current;

    /// <summary>
    /// The last read while it is up to date (not <see cref="IsStale"/>); null otherwise, or when none was read. A page
    /// uses it where it must not offer what an out-of-date read shows.
    /// </summary>
    public ReadResult? Fresh => IsStale ? null : Last;

    /// <summary>The reader read last on <paramref name="port"/> this run, and when; null if none was.</summary>
    public (DeviceInfo Device, DateTimeOffset At)? ReadOn(ReaderPort port) =>
        readOn.TryGetValue(port.Name, out var read) ? read : null;

    /// <summary>Lists the converter ports again.</summary>
    public void ListPorts()
    {
        try
        {
            Ports = ports.List();
            Problem = null;
        }
        catch (DeviceException e)
        {
            Ports = [];
            Problem = new Problem("Error_ListPorts", e.Message);
        }
    }

    /// <summary>Opens <paramref name="port"/> and reads the reader on it. Read-only.</summary>
    public Task ConnectAsync(ReaderPort port) => Run(async () =>
    {
        Connecting = port;
        try
        {
            if (probing is { } look)
            {
                await look;
            }

            await CloseAsync(0, null);
            connection =
                await ReaderConnection.OpenAsync(store, ports, port, tool, sessions.Add, CancellationToken.None);
            Port = port;
            WatchLink(connection);
            await ReadCoreAsync();
        }
        catch (DeviceException e) when (e.Code == ErrorCode.PortBusy)
        {
            busyPort = port;
            throw;
        }
        finally
        {
            Connecting = null;
        }
    });

    /// <summary>Reads the connected reader again. Read-only.</summary>
    /// <returns>Why the read failed (as <see cref="Problem"/> says), or null when it worked or another operation was
    /// running and nothing started.</returns>
    public async Task<Problem?> ReadAsync() => await Run(ReadCoreAsync) ? Problem : null;

    /// <summary>Ends the session and closes the port.</summary>
    public Task DisconnectAsync() => Run(() => CloseAsync(0, null));

    /// <summary>
    /// Applies <paramref name="edits"/> to <paramref name="before"/>, the settings they were reviewed against: refuses
    /// unless the last read is still that reader and those settings, then saves them as a backup, sends the change
    /// once (the reader is read again under the same lock and must still hold them) and reads it back. Never repeats
    /// the write. Afterwards the reader is read again so <see cref="Last"/> shows what it holds now; if that read
    /// fails, <see cref="Problem"/> says why, and <see cref="IsStale"/> is set when the change was sent (a lost link
    /// closes the connection instead).
    /// </summary>
    /// <returns>What the change did, or null when another operation was running and nothing started.</returns>
    /// <exception cref="ArgumentException">An edit this reader does not offer or a value it does not take.</exception>
    /// <param name="restore">The edits set back settings saved before an earlier change: recorded as a restore.</param>
    public Task<ChangeApply<ParamWriteResult>?> ApplyParamsAsync(
        DeviceInfo device, ParamBlock before, IReadOnlyList<ParamEdit> edits, bool restore = false)
    {
        var plan = Plan(device, before, edits);
        return ChangeAsync(
            device,
            before,
            _ => true,
            c => c.Steps.RecordWriteAsync(
                restore ? WriteKind.Restore : WriteKind.Params,
                plan.Changes,
                plan.Frame,
                c.Reader.WriteParamsAsync(device, before, plan.Edited, WritePolicy.Compatible, CancellationToken.None)),
            w => (w.Outcome, w.After is not null));
    }

    /// <summary>
    /// Sets the filter switches to <paramref name="edited"/> (after the interlocks), as
    /// <see cref="ApplyParamsAsync"/> does: refuses unless the last read is still <paramref name="device"/> with
    /// <paramref name="settings"/> and <paramref name="before"/>, backs up, sends once, reads back, reads again.
    /// </summary>
    /// <returns>What the change did, or null when another operation was running and nothing started.</returns>
    /// <exception cref="ArgumentException">The reader takes no filter switches (models 15 and 16 do).</exception>
    public Task<ChangeApply<FilterWriteResult>?> ApplyFiltersAsync(
        DeviceInfo device, ParamBlock settings, FilterBlock before, FilterSet edited)
    {
        if (FilterPlan.Decide(new FilterPlanInput(device, false, true)).Path != FilterWritePath.Tlv)
        {
            throw new ArgumentException("this reader takes no filter switches", nameof(device));
        }

        var changes = FilterChanges(device, before, edited);
        var frame = FilterWrite.Tlv(edited.WithInterlocks());
        return ChangeAsync(
            device,
            settings,
            r => before.Equals(r.Filters),
            c => c.Steps.RecordWriteAsync(
                WriteKind.Filters,
                changes,
                frame,
                c.Reader.WriteFiltersAsync(device, before, edited, CancellationToken.None)),
            w => (w.Outcome, w.After is not null));
    }

    /// <summary>
    /// Runs automatic filter setup, as <see cref="ApplyParamsAsync"/> runs a change: refuses unless the last read is
    /// still <paramref name="device"/> with <paramref name="settings"/>, backs up, sends 2C 00 once (the filters are
    /// read before and after where the reader answers), reads again. What it changes is not fully known, and no
    /// backup undoes it on a reader whose filters cannot be written.
    /// </summary>
    /// <returns>What it did, or null when another operation was running and nothing started.</returns>
    /// <exception cref="ArgumentException">
    /// The reader does not set its filters only automatically (models 4, 13 and 14 do; 15 and 16 take switches here).
    /// </exception>
    public Task<ChangeApply<AutoSetResult>?> AutoSetFiltersAsync(DeviceInfo device, ParamBlock settings)
    {
        if (CapabilitiesModule.Of(device).FilterWrite != FilterWriteKind.AutoOnly)
        {
            throw new ArgumentException("this reader sets its filters some other way", nameof(device));
        }

        return ChangeAsync(
            device,
            settings,
            _ => true,
            c => c.Steps.RecordWriteAsync(
                FilterWrite.AutoSet(), c.Reader.AutoSetFiltersAsync(device, CancellationToken.None)),
            a => (a.Outcome, a.After is not null));
    }

    /// <summary>
    /// Sends <paramref name="card"/>'s codes to the Z-2 last read as <paramref name="device"/>, which then writes the
    /// switches on the next key card made with its Object card, or old parameters card, shown to it: a parameters
    /// card (B §5.5). It runs as a change does, without a backup or a read-back, as the Z-2's state cannot be read (it
    /// answers only 28, SPEC §8 row 25): refused (recorded, nothing sent) unless the last read is up to date and still
    /// that reader and the session record works; 28 is sent again first; each code goes once, stopping at the first
    /// the Z-2 refuses; then the Z-2 is read again.
    /// </summary>
    /// <returns>What the codes did, or null when another operation was running and nothing started.</returns>
    /// <exception cref="ArgumentException">
    /// The reader makes no parameters cards (a Z-2 of model 10 or 11 does), or the card sets a switch no card carries.
    /// </exception>
    public Task<ChangeApply<ParametersCardResult>?> MakeCardAsync(DeviceInfo device, FilterSet card)
    {
        if (!CapabilitiesModule.Of(device).MakesCards)
        {
            throw new ArgumentException("this reader makes no parameters cards", nameof(device));
        }

        if (!FilterPlan.IsCard(card))
        {
            throw new ArgumentException("a parameters card carries only its own switches", nameof(card));
        }

        return ChangeAsync(
            device,
            null,
            _ => true,
            c => c.Steps.RecordWriteAsync(c.Reader.ArmParametersCardAsync(device, card, CancellationToken.None), card),
            w => (w.Outcome, false));
    }

    /// <summary>
    /// Records the end of the session as the app exits; while an operation runs it records none, so the session stays
    /// unfinished.
    /// </summary>
    public void EndOnExit() => connection?.EndOnExit(IsBusy);

    /// <summary>
    /// Installs <paramref name="image"/> on the reader last read as <paramref name="device"/>. Refuses (recorded when
    /// connected, nothing sent) as <see cref="WhyNotFlash"/> says, or when the backup of the last read's settings
    /// cannot be saved (the update may set them back); then the flasher runs, reporting through
    /// <paramref name="progress"/> and stopping on <paramref name="stop"/>, told it resumes when an update of this
    /// reader did not finish (it may wait in update mode), and the record gets the update's start and how it ended.
    /// The last read is stale from then on (unless the flasher reported no stage, so sent no write, and found the
    /// same reader), until a read works: a finished update reads at once. One that did not finish after a stage leaves
    /// <see cref="State"/> in update mode. A lost link closes the connection, as for any operation.
    /// </summary>
    /// <returns>How it went, or null when another operation was running and nothing started.</returns>
    public Task<FlashRun?> FlashAsync(
        DeviceInfo device,
        RomImage image,
        IProgress<FlashProgress> progress,
        CancellationToken stop)
    {
        var running = FlashCoreAsync(device, image, progress, stop);
        if (IsFlashing && !running.IsCompleted)
        {
            // This call started and waits (one made while another runs started nothing and has ended): StopFlashAsync
            // waits for this task, which ends once the next operation may run.
            flashing = running;
        }

        return running;
    }

    /// <summary>
    /// Stops the update that runs, if one does, and waits for its end, at most <paramref name="limit"/>: it stops
    /// before its next record, or finishes once every record went out (<see cref="IFlasher"/>), its read after
    /// included. True when it ended or none ran. An error it ended in is a bug and is thrown here too.
    /// </summary>
    public async Task<bool> StopFlashAsync(TimeSpan limit)
    {
        if (flashing is not { } running)
        {
            return true;
        }

        flashStop?.Cancel();
        if (await Task.WhenAny(running, Task.Delay(limit)) != running)
        {
            return false;
        }

        await running;
        return true;
    }

    /// <summary>
    /// Why <see cref="FlashAsync"/> would refuse <paramref name="image"/> for <paramref name="device"/> now, or null
    /// when it would start: no flasher, no reader read, another reader read since, a stale read (unless the reader may
    /// wait in update mode), a file not for the reader (<see cref="Rom.Fit"/> neither Fits nor Unsure: an Unsure file
    /// goes, and the Firmware page warns about it), no settings read to back up, or a stopped session record.
    /// </summary>
    public Problem? WhyNotFlash(DeviceInfo device, RomImage image)
    {
        var fit = Rom.Fit(device, image);
        var (key, why) =
            flasher is null ? ("Firmware_NotAvailable", "this version cannot install firmware")
            : connection is null || Last is null ? ("Firmware_Connect", "no reader was read")
            : !Last.Device.Equals(device)
                ? ("Firmware_ReaderChanged", "another reader was read since the file was checked")
            : IsStale && updating is null ? ("Reader_NoteStale", "the last read may not be what the reader runs")
            : QuietSince is not null ? ("Apply_NotAnswering", "the reader stopped answering")
            : fit is not (RomFit.Fits or RomFit.Unsure)
                ? ("Firmware_NotForReader", $"the file is not for this reader ({fit})")
            : Last.Params is null ? ("Apply_NoBackup", "the last read has no settings to back up")
            : connection.WriteBlocker is { } blocker ? ("Apply_NoRecord", blocker)
            : (null, null);
        return key is null ? null : new Problem(key, why);
    }

    /// <summary>Gets whether the last read is <paramref name="device"/> holding <paramref name="settings"/>.</summary>
    public bool Holds(DeviceInfo device, ParamBlock settings) =>
        Last is { Params: { } p } r && r.Device.Equals(device) && p.Equals(settings);

    /// <summary>
    /// The write the app sends for <paramref name="edits"/>: always the compatible one, so a review shows exactly
    /// what <see cref="ApplyParamsAsync"/> sends.
    /// </summary>
    /// <exception cref="ArgumentException">An edit this reader does not offer or a value it does not take.</exception>
    internal static ParamPlan Plan(DeviceInfo device, ParamBlock before, IEnumerable<ParamEdit> edits) =>
        ParamEdits.Plan(device, before, edits, WritePolicy.Compatible);

    /// <summary>
    /// The switches <see cref="ApplyFiltersAsync"/> changes from <paramref name="before"/> to set
    /// <paramref name="edited"/> (after the interlocks), so a review shows exactly what it sends.
    /// </summary>
    internal static FilterChange[] FilterChanges(DeviceInfo device, FilterBlock before, FilterSet edited) =>
        FilterPlan.Changes(before.Decode(CapabilitiesModule.Of(device).FilterLayout), edited.WithInterlocks());

    /// <summary>The problem to show for a device failure.</summary>
    internal static Problem Describe(DeviceException e) => new(
        e.Code switch
        {
            ErrorCode.NoReply => "Error_NoReply",
            ErrorCode.Incomplete or ErrorCode.BadChecksum => "Error_Garbled",
            ErrorCode.DeviceStatus => "Error_Refused",
            ErrorCode.LinkLost => "Error_LinkLost",
            ErrorCode.PortBusy => "Error_PortBusy",
            ErrorCode.PortDenied => "Error_PortDenied",
            ErrorCode.ReaderChanged => "Error_ReaderChanged",
            ErrorCode.WriteUnconfirmed => "Error_WriteUnconfirmed",
            _ => "Error_PortError",
        },
        e.Message);

    /// <summary>
    /// Lists the converter ports again for a watch (<see cref="AutoConnect"/>), off the UI thread, as listing can
    /// walk the registry: the list changes only when the ports did, and a "cannot list" problem goes once a listing
    /// works. A failure keeps the last list and the problem shown, as it repeats every few seconds; the user's own
    /// listing (<see cref="ListPorts"/>) says why it failed. A connected port no longer listed closes, as lost.
    /// </summary>
    /// <returns>Whether the ports were listed.</returns>
    internal async Task<bool> WatchPortsAsync()
    {
        IReadOnlyList<ReaderPort> now;
        try
        {
            now = await Task.Run(ports.List);
        }
        catch (DeviceException)
        {
            return false;
        }

        if (!now.SequenceEqual(Ports))
        {
            Ports = now;
        }

        if (Problem is { Key: "Error_ListPorts" })
        {
            Problem = null;
        }

        // A busy port unplugged: nothing will free it, so the problem's promise to connect goes with it.
        if (BusyPort is { } busy && !now.Contains(busy))
        {
            Problem = null;
        }

        // A connected port gone from the listing closes now, unless WatchLink closed it already (a link that cannot
        // tell, or one that told while an operation ran).
        if (Port is { } port && !now.Contains(port) && connection is { } c)
        {
            await LoseAsync(c, new DeviceException(ErrorCode.LinkLost, $"{port.Name} was unplugged"));
        }

        return true;
    }

    /// <summary>
    /// Asks the connected reader for its version while nothing runs (<c>PortWatch</c>, every 5 s), so the app sees it
    /// stop answering (its supply, its wiring) and start again without waiting for an operation. The 28 goes once and
    /// is not logged (<see cref="Reader.CheckAsync"/>); the traffic log notes only a change: the reader stopped
    /// answering (no answer, or a broken one, twice in a row), or answers again, which reads it again. An answer unlike
    /// the last read's (another reader, or a refusal) marks the read stale and reads it, once for the same answer.
    /// Before a read worked on this connection (the reader had no power when it connected, say), silence is no news
    /// and an answer reads it, once for the same answer. A lost link closes, as when unplugged. Not while an update
    /// runs or the reader may wait in update mode, where it is not expected to answer. An operation that starts
    /// meanwhile waits for the session, which the 28 holds, and the check then leaves the outcome to it.
    /// </summary>
    internal async Task CheckAsync()
    {
        if (IsBusy || checking || connection is not { } c
            || State is not (ReaderState.Current or ReaderState.Stale or ReaderState.NotAnswering))
        {
            return;
        }

        var last = Last;

        Reply? reply = null;
        DeviceException? error = null;
        checking = true;
        try
        {
            reply = await c.Reader.CheckAsync(CancellationToken.None);
        }
        catch (DeviceException e)
        {
            error = e;
        }
        finally
        {
            checking = false;
        }

        // The connection closed, or an operation started meanwhile (it waited for the session): its own outcome says
        // how the reader is.
        if (connection != c || IsBusy)
        {
            return;
        }

        if (error is { Code: ErrorCode.LinkLost })
        {
            await LoseAsync(c, error);
            return;
        }

        if (last is null)
        {
            await FirstAnswerAsync(c, reply);
            return;
        }

        if (reply is null)
        {
            // One answer missed is no news (a CP-Z-2 once let a 28 go by, SPEC §8): the second in a row is.
            if (++missed == 2)
            {
                c.Reader.Session.Note($"the reader stopped answering the idle check: {error?.Message}");
                QuietSince = DateTimeOffset.Now;
            }

            return;
        }

        missed = 0;
        var again = QuietSince is not null;
        if (again)
        {
            c.Reader.Session.Note("the reader answers the idle check again");
            QuietSince = null;
        }

        if (reply.IsOk && reply.Data.AsSpan().SequenceEqual(last.Device.Raw))
        {
            heardOther = null;
            if (again)
            {
                await Run(ReadCoreAsync);
            }

            return;
        }

        if (!again && reply.Raw.AsSpan().SequenceEqual(heardOther))
        {
            return;
        }

        // Another reader, or a refusal: the last read is not what answers, until a read works.
        heardOther = reply.Raw;
        IsStale = true;
        await Run(ReadCoreAsync);
    }

    /// <summary>
    /// Whether <paramref name="port"/> can be opened now: it is opened and closed again, sending nothing and starting
    /// no session, so a watch may look every few seconds. Only a port in use by another program is not free; any other
    /// failure is left to the connect that follows, which says what it is. It runs beside the one operation at a time,
    /// holding the port for a moment only, and a connect waits for it first.
    /// </summary>
    internal Task<bool> IsFreeAsync(ReaderPort port) => probing = ProbeAsync(port);

    /// <summary>
    /// Runs a change: refuses unless the last read is up to date, still <paramref name="device"/> with
    /// <paramref name="before"/>, and passes <paramref name="holds"/>; then backs <paramref name="before"/> up, writes,
    /// then reads the reader again (marking the last read stale if that fails after a send). <paramref name="before"/>
    /// is null only for a parameters card: there are no settings to back up, and the last read need only be the same
    /// reader.
    /// </summary>
    private async Task<ChangeApply<T>?> ChangeAsync<T>(
        DeviceInfo device,
        ParamBlock? before,
        Func<ReadResult, bool> holds,
        Func<ReaderConnection, Task<T>> send,
        Func<T, (WriteOutcome Outcome, bool ReadBack)> outcome)
        where T : class
    {
        ChangeApply<T>? applied = null;
        await Run(async () =>
        {
            // A stale read may not be what the reader holds: its backup would not be either. A reader not answering
            // would refuse after the backup, a few timeouts later.
            var (key, why) =
                IsStale ? ("Reader_NoteStale", "the last read may not be what the reader holds now")
                : QuietSince is not null ? ("Apply_NotAnswering", "the reader stopped answering")
                : ("Error_ReaderChanged", "the reader was read again since the change was reviewed");
            var same = before is null ? Last?.Device.Equals(device) == true : Holds(device, before);
            if (connection is not { } c || Fresh is not { } r || !same || !holds(r) || QuietSince is not null)
            {
                connection?.Steps.Refused($"nothing sent: {why}");
                applied = ChangeApply<T>.NotSent(device, before, ApplyStep.Save, new Problem(key, why));
                return;
            }

            var result = await WriteAsync(c, r, before, send, outcome);
            applied = result;
            try
            {
                await ReadCoreAsync();
            }
            catch (DeviceException) when (result.WasSent)
            {
                // Until a read works, the last one may not be what the reader holds.
                IsStale = true;
                throw;
            }
        });
        return applied;
    }

    /// <summary>
    /// Saves <paramref name="before"/> (and the filters, when read) as a backup, unless null (a parameters card), then
    /// sends once: every stop before sending is recorded and says where it stopped; any failure after sending is
    /// unconfirmed, never resent.
    /// </summary>
    private async Task<ChangeApply<T>> WriteAsync<T>(
        ReaderConnection c,
        ReadResult r,
        ParamBlock? before,
        Func<ReaderConnection, Task<T>> send,
        Func<T, (WriteOutcome Outcome, bool ReadBack)> outcome)
        where T : class
    {
        var device = r.Device;
        ChangeApply<T> Stopped(ApplyStep step, Problem problem, string why)
        {
            c.Steps.Refused($"nothing sent: {why}");
            return ChangeApply<T>.NotSent(device, before, step, problem);
        }

        if (c.WriteBlocker is { } blocker)
        {
            return Stopped(ApplyStep.Save, new Problem("Apply_NoRecord", blocker), blocker);
        }

        if (before is not null && SaveBackup(c, device, before, r.Filters) is { } unsaved)
        {
            return Stopped(ApplyStep.Save, unsaved, unsaved.Cause ?? string.Empty);
        }

        try
        {
            var w = await send(c);
            var (ended, readBack) = outcome(w);
            return ChangeApply<T>.Sent(device, before, w, ended, readBack, c.WriteBlocker is not null);
        }
        catch (DeviceException e) when (e.Code == ErrorCode.WriteUnconfirmed)
        {
            // Unrecorded: the record or its traffic log stopped meanwhile, so what the write did is not all recorded.
            return ChangeApply<T>.Unconfirmed(device, before, Describe(e), c.WriteBlocker is not null);
        }
        catch (DeviceException e)
        {
            // Any failure after the frame went out is WriteUnconfirmed: this one came before it.
            return Stopped(ApplyStep.Check, Describe(e), e.Message);
        }
        catch (WriteNotRecordedException e)
        {
            // The record or the traffic log failed after the check (during the re-read, or while logging the frame
            // itself): the session did not send it.
            return Stopped(ApplyStep.Check, new Problem("Apply_NoRecord", c.WriteBlocker ?? e.Message), e.Message);
        }
    }

    /// <summary>
    /// Saves a backup of <paramref name="settings"/> and the <paramref name="filters"/> read with them (null when
    /// not read) before a write: null once saved, else why not. When the record stopped while noting the backup, the
    /// backup itself was kept: the record is the problem.
    /// </summary>
    private Problem? SaveBackup(ReaderConnection c, DeviceInfo device, ParamBlock settings, FilterBlock? filters)
    {
        try
        {
            c.Steps.SaveBackup(Backup.Create(device, settings, filters, tool, DateTimeOffset.Now));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Problem(c.Steps.Failure is null ? "Apply_NoBackup" : "Apply_NoRecord", e.Message);
        }
    }

    /// <summary>
    /// The idle check on a connection whose read never worked: reads the reader at its first answer, and again only
    /// for another answer or after it went silent, so a read that fails is not tried every 5 s.
    /// </summary>
    private async Task FirstAnswerAsync(ReaderConnection c, Reply? reply)
    {
        if (reply is null)
        {
            heardOther = null;
        }
        else if (!reply.Raw.AsSpan().SequenceEqual(heardOther))
        {
            heardOther = reply.Raw;
            c.Reader.Session.Note("the reader answers the idle check");
            await Run(ReadCoreAsync);
        }
    }

    private async Task ReadCoreAsync()
    {
        if (connection is not { } c)
        {
            return;
        }

        var r = await c.Reader.ReadAllAsync(false, CancellationToken.None);
        c.Steps.ReaderRead(r);
        var at = DateTimeOffset.Now;
        ReadAt = at;
        IsStale = false;
        QuietSince = null;
        missed = 0;
        updating = null;
        if (Port is { } port)
        {
            readOn[port.Name] = (r.Device, at);
        }

        Last = r;
        Reads++;
    }

    /// <summary>
    /// Closes <paramref name="c"/> as lost once its link says its device went away (unplugged, or its port failed), so
    /// an idle connection does not wait for the next operation, port watch or idle check to find out. A link that
    /// cannot tell is left to those.
    /// </summary>
    private async void WatchLink(ReaderConnection c)
    {
        if (c.Lost is { } lost)
        {
            await LoseAsync(c, await lost);
        }
    }

    /// <summary>
    /// Closes <paramref name="c"/>, whose link was lost while no operation ran (an idle check at most, which changes
    /// nothing), so no change was cut off: the problem says so, and the traffic log keeps the error whole. Does nothing
    /// once <paramref name="c"/> closed, or while an operation runs: that one meets the loss if it uses the link
    /// again, else the next port watch or idle check closes the connection.
    /// </summary>
    private Task LoseAsync(ReaderConnection c, DeviceException e) =>
        connection != c ? Task.CompletedTask : Run(async () =>
        {
            c.Reader.Session.Note(ErrorText.Whole("the link was lost while no operation ran", e));
            await CloseAsync(1, e.Message);
            Problem = new Problem("Error_LostIdle", e.Message);
        });

    private async Task CloseAsync(int exitCode, string? error)
    {
        if (connection is { } c)
        {
            connection = null;
            IsStale = false;
            QuietSince = null;
            (heardOther, missed) = (null, 0);
            ReadAt = null;
            Last = null;
            Port = null;
            await c.CloseAsync(exitCode, error);
        }
    }

    private async Task<FlashRun?> FlashCoreAsync(
        DeviceInfo device,
        RomImage image,
        IProgress<FlashProgress> progress,
        CancellationToken stop)
    {
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(stop);
        FlashRun? run = null;
        await Run(async () =>
        {
            // Refused before IsFlashing is set, so the platform never hears of an update refused before it ran.
            // WhyNotFlash makes sure of the connection, the flasher and the settings; the update may set the settings
            // back, so the backup keeps them.
            if ((WhyNotFlash(device, image)
                    ?? SaveBackup(connection!, device, Last!.Params!, Last.Filters)) is { } no)
            {
                connection?.Steps.Refused($"firmware not installed: {no.Cause}");
                run = FlashRun.Refused(device, no);
                return;
            }

            flashStop = stopping;
            var wasStale = IsStale;
            try
            {
                // Inside the try: whatever the PropertyChanged handlers throw, the update ends as not flashing.
                // Stale first: whoever hears that an update runs finds the read out of date.
                IsStale = true;
                OnPropertyChanged(nameof(IsFlashing));
                OnPropertyChanged(nameof(State));
                await UpdateAsync(wasStale);
            }
            finally
            {
                (flashStop, flashing) = (null, null);
                OnPropertyChanged(nameof(IsFlashing));
                OnPropertyChanged(nameof(State));
            }
        });
        return run;

        async Task UpdateAsync(bool wasStale)
        {
            var (c, f) = (connection!, flasher!);
            var resuming = updating is not null && updating.Equals(device);
            var record = new RecordedFlash(c.Steps, device, image, resuming, progress.Report);
            FlashResult result;
            try
            {
                result = await f.FlashAsync(c.Reader, device, image, resuming, record, stopping.Token);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                result = FlashResult.Stopped;
            }
            catch (WriteNotRecordedException e)
            {
                // The record or the traffic log stopped: the session sent nothing more.
                var stopped = c.WriteBlocker ?? e.Message;
                run = Unfinished(FlashResult.Failed(stopped), new Problem("Apply_NoRecord", stopped));
                return;
            }
            catch (DeviceException e)
            {
                // Before the first stage nothing was sent but a read: the error says what that read found.
                var lost = e.Code == ErrorCode.LinkLost;
                run = Unfinished(
                    FlashResult.Failed(e.Message),
                    lost || record.Last is null ? Describe(e) : new Problem("Firmware_FailedWhy", e.Message));
                if (e.Code == ErrorCode.ReaderChanged)
                {
                    // The reader answered as another one: the last read is not what it holds.
                    IsStale = true;
                }

                if (lost)
                {
                    await CloseAsync(1, e.Message);
                }

                return;
            }

            if (result.End != FlashEnd.Done)
            {
                run = Unfinished(result, result.Problem is { } p ? new Problem("Firmware_FailedWhy", p) : null);
                return;
            }

            record.Ended(result);
            updating = null;
            run = FlashRun.Done(device, null);
            var at = record.Last ?? new FlashProgress(FlashStage.Restart, image.Records, image.Records, TimeSpan.Zero);
            progress.Report(new FlashProgress(FlashStage.ReadAgain, at.Sent, at.Total, at.Elapsed));
            await ReadCoreAsync();
            run = FlashRun.Done(device, Last?.Device);

            // A run that reported no stage sent no write: the reader and its read are as they were (in update mode,
            // and stale, if it waited there already), and the record says why nothing was installed.
            FlashRun Unfinished(FlashResult result, Problem? problem)
            {
                if (record.Last is null)
                {
                    IsStale = wasStale;
                    c.Steps.Refused($"firmware not installed: {result.Problem ?? result.End.ToString()}");
                }
                else
                {
                    updating = device;
                    record.Ended(result);
                }

                return FlashRun.Unfinished(device, result.End, problem);
            }
        }
    }

    private async Task<bool> ProbeAsync(ReaderPort port)
    {
        try
        {
            var link = await ports.OpenAsync(port, CancellationToken.None);
            await link.DisposeAsync();
            return true;
        }
        catch (DeviceException e)
        {
            return e.Code != ErrorCode.PortBusy;
        }
    }

    /// <summary>Runs one operation unless another is running; a device failure becomes <see cref="Problem"/>.</summary>
    /// <returns>Whether it ran: false when another operation was running.</returns>
    private async Task<bool> Run(Func<Task> operation)
    {
        if (IsBusy)
        {
            return false;
        }

        IsBusy = true;
        try
        {
            Problem = null;
            await operation();
        }
        catch (DeviceException e)
        {
            Problem = Describe(e);
            if (e.Code == ErrorCode.LinkLost)
            {
                await CloseAsync(1, e.Message);
            }
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(RecordProblem));
            OnPropertyChanged(nameof(State));
        }

        return true;
    }
}
