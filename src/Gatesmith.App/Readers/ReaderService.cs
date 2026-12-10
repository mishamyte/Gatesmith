namespace Gatesmith.App.Readers;

using CommunityToolkit.Mvvm.ComponentModel;
using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader the app works with: the converter ports, the open connection and what was last read from it. Listing,
/// connecting, reading and disconnecting report a device failure as <see cref="Problem"/> instead of throwing; a
/// change reports how it went in the <see cref="ParamApply"/> it returns. Anything else is a bug and reaches the crash
/// handler. One operation runs at a time.
/// </summary>
public sealed partial class ReaderService(SessionStore store, IReaderPorts ports, string tool) : ObservableObject
{
    private ReaderConnection? connection;

    /// <summary>The ports a converter may be on, as last listed.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ReaderPort> Ports { get; private set; } = [];

    /// <summary>The connected port, or null.</summary>
    [ObservableProperty]
    public partial ReaderPort? Port { get; private set; }

    /// <summary>The last read of the connected reader, or null before one worked.</summary>
    [ObservableProperty]
    public partial ReadResult? Last { get; private set; }

    /// <summary>When <see cref="Last"/> was read.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? ReadAt { get; private set; }

    /// <summary>
    /// <see cref="Last"/> is from before a change that was sent, because the read after it failed: the reader may hold
    /// something else now. Cleared by the next read that works, or when the connection closes.
    /// </summary>
    [ObservableProperty]
    public partial bool IsStale { get; private set; }

    /// <summary>
    /// Why the last listing, connect, read or disconnect failed, or the read after a change; null when it worked.
    /// A change reports its own failures in the <see cref="ParamApply"/> it returns.
    /// </summary>
    [ObservableProperty]
    public partial Problem? Problem { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Gets why no change can be made on this connection (the record or its log stopped), or null.</summary>
    public string? RecordProblem => connection?.WriteBlocker;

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
        await CloseAsync(0, null);
        connection = await ReaderConnection.OpenAsync(store, ports, port, tool, CancellationToken.None);
        Port = port;
        await ReadCoreAsync();
    });

    /// <summary>Reads the connected reader again. Read-only.</summary>
    public Task ReadAsync() => Run(ReadCoreAsync);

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
    public async Task<ParamApply?> ApplyParamsAsync(
        DeviceInfo device, ParamBlock before, IReadOnlyList<ParamEdit> edits)
    {
        var plan = Plan(device, before, edits);
        ParamApply? applied = null;
        await Run(async () =>
        {
            if (connection is not { } c || !Holds(device, before))
            {
                const string why = "the reader was read again since the change was reviewed";
                connection?.Steps.Refused($"nothing sent: {why}");
                applied = ParamApply.NotSent(device, before, ApplyStep.Save, new Problem("Error_ReaderChanged", why));
                return;
            }

            var result = await WriteAsync(c, Last!, plan);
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
    /// Records the end of the session as the app exits; while an operation runs it records none, so the session stays
    /// unfinished.
    /// </summary>
    public void EndOnExit() => connection?.EndOnExit(IsBusy);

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

    /// <summary>The problem to show for a device failure.</summary>
    internal static Problem Describe(DeviceException e) => new(
        e.Code switch
        {
            ErrorCode.NoReply => "Error_NoReply",
            ErrorCode.Incomplete or ErrorCode.BadChecksum => "Error_Garbled",
            ErrorCode.DeviceStatus => "Error_Refused",
            ErrorCode.LinkLost => "Error_LinkLost",
            ErrorCode.PortBusy => "Error_PortBusy",
            ErrorCode.ReaderChanged => "Error_ReaderChanged",
            ErrorCode.WriteUnconfirmed => "Error_WriteUnconfirmed",
            _ => "Error_PortError",
        },
        e.Message);

    private async Task<ParamApply> WriteAsync(ReaderConnection c, ReadResult r, ParamPlan plan)
    {
        var (device, before) = (r.Device, plan.Before);

        // Every stop before sending is recorded (when the record itself still works) and says where it stopped.
        ParamApply Stopped(ApplyStep step, Problem problem, string why)
        {
            c.Steps.Refused($"nothing sent: {why}");
            return ParamApply.NotSent(device, before, step, problem);
        }

        if (c.WriteBlocker is { } blocker)
        {
            return Stopped(ApplyStep.Save, new Problem("Apply_NoRecord", blocker), blocker);
        }

        try
        {
            var now = DateTimeOffset.Now;
            c.Steps.SaveBackup(r.Filters is { } f
                ? Backup.Create(device, before, f, tool, now)
                : Backup.Create(device, before, tool, now));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // When the record stopped while noting the backup, the backup itself was kept: the record is the problem.
            var key = c.Steps.Failure is null ? "Apply_NoBackup" : "Apply_NoRecord";
            return Stopped(ApplyStep.Save, new Problem(key, e.Message), e.Message);
        }

        try
        {
            var write = c.Reader.WriteParamsAsync(
                device, before, plan.Edited, WritePolicy.Compatible, CancellationToken.None);
            var w = await c.Steps.RecordWriteAsync(WriteKind.Params, plan.Changes, plan.Frame, write);
            return ParamApply.Sent(device, w, c.Steps.Failure is not null);
        }
        catch (DeviceException e) when (e.Code == ErrorCode.WriteUnconfirmed)
        {
            return ParamApply.Unconfirmed(device, before, Describe(e), c.Steps.Failure is not null);
        }
        catch (DeviceException e)
        {
            // Any failure after the frame went out is WriteUnconfirmed: this one came before it.
            return Stopped(ApplyStep.Check, Describe(e), e.Message);
        }
        catch (InvalidOperationException e) when (c.WriteBlocker is { } stopped)
        {
            // The traffic log failed after the check (during the re-read, or while logging the frame itself): the
            // session did not send it.
            return Stopped(ApplyStep.Check, new Problem("Apply_NoRecord", stopped), e.Message);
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
        ReadAt = DateTimeOffset.Now;
        IsStale = false;
        Last = r;
    }

    private async Task CloseAsync(int exitCode, string? error)
    {
        if (connection is { } c)
        {
            connection = null;
            IsStale = false;
            ReadAt = null;
            Last = null;
            Port = null;
            await c.CloseAsync(exitCode, error);
        }
    }

    /// <summary>Runs one operation unless another is running; a device failure becomes <see cref="Problem"/>.</summary>
    private async Task Run(Func<Task> operation)
    {
        if (IsBusy)
        {
            return;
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
        }
    }
}
