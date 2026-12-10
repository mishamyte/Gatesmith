namespace Gatesmith.App.Readers;

using CommunityToolkit.Mvvm.ComponentModel;
using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader the app works with: the converter ports, the open connection and what was last read from it. Every
/// operation reports a device or disk failure as <see cref="Problem"/> instead of throwing; anything else is a bug and
/// reaches the crash handler. One operation runs at a time.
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

    /// <summary>Why the last operation failed, or null when it worked.</summary>
    [ObservableProperty]
    public partial Problem? Problem { get; private set; }

    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Lists the converter ports again.</summary>
    public void ListPorts() => Ports = ports.List();

    /// <summary>Opens <paramref name="port"/> and reads the reader on it. Read-only.</summary>
    public Task ConnectAsync(ReaderPort port) => Run(async () =>
    {
        await CloseAsync();
        connection = await ReaderConnection.OpenAsync(store, ports, port, tool, CancellationToken.None);
        Port = port;
        await ReadCoreAsync();
    });

    /// <summary>Reads the connected reader again. Read-only.</summary>
    public Task ReadAsync() => Run(ReadCoreAsync);

    /// <summary>Ends the session and closes the port.</summary>
    public Task DisconnectAsync() => Run(CloseAsync);

    /// <summary>
    /// Applies <paramref name="edited"/>, an edit of the last read's parameters: saves them as a backup, then sends the
    /// change once (the reader is read again under the same lock and must still hold what the edit was based on) and
    /// reads it back. Never repeats the write. Afterwards the reader is read again, so <see cref="Last"/> shows what
    /// it holds whatever happened (a failure of that read is <see cref="Problem"/>).
    /// </summary>
    /// <returns>What the change did, or null when another operation was running and nothing started.</returns>
    public async Task<ParamApply?> ApplyParamsAsync(ParamBlock edited)
    {
        var c = connection ?? throw new InvalidOperationException("no reader is connected");
        var r = Last ?? throw new InvalidOperationException("the reader was not read");
        var before = r.Params ?? throw new InvalidOperationException("the reader's parameters were not read");
        ParamApply? applied = null;
        await Run(async () =>
        {
            applied = await WriteAsync(c, r, before, edited);
            await ReadCoreAsync();
        });
        return applied;
    }

    /// <summary>
    /// Records the end of the session as the app exits. The port and the log are left to the system to close: the log
    /// writes every line through, and waiting for the port here could hang the exit.
    /// </summary>
    public void EndOnExit() => connection?.Steps.Closed(0, null);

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

    private async Task<ParamApply> WriteAsync(ReaderConnection c, ReadResult r, ParamBlock before, ParamBlock edited)
    {
        ParamApply Stopped(ApplyStep step, Problem problem) => new(before, step, null, null, problem);

        if (c.WriteBlocker is { } why)
        {
            return Stopped(ApplyStep.Save, new Problem("Apply_NoRecord", why));
        }

        try
        {
            var now = DateTimeOffset.Now;
            c.Steps.SaveBackup(r.Filters is { } f
                ? Backup.Create(r.Device, before, f, tool, now)
                : Backup.Create(r.Device, before, tool, now));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Stopped(ApplyStep.Save, new Problem("Apply_NoBackup", e.Message));
        }

        var frame = edited.ToWriteFrame(r.Capabilities, WritePolicy.Compatible);
        var changes = ParamWrite.Changes(before, frame);
        try
        {
            var write = c.Reader.WriteParamsAsync(
                r.Device, before, edited, WritePolicy.Compatible, CancellationToken.None);
            var w = await c.Steps.RecordWriteAsync(WriteKind.Params, changes, frame, write);
            ApplyStep? stoppedAt = w.Outcome switch
            {
                WriteOutcome.Verified => null,
                WriteOutcome.NotVerified => ApplyStep.Confirm,
                _ => ApplyStep.Send,
            };
            return new ParamApply(before, stoppedAt, w.Outcome, w, null);
        }
        catch (DeviceException e) when (e.Code == ErrorCode.WriteUnconfirmed)
        {
            return new ParamApply(before, ApplyStep.Send, WriteOutcome.Unconfirmed, null, Describe(e));
        }
        catch (DeviceException e)
        {
            // Any failure after the frame went out is WriteUnconfirmed: this one came before it.
            return Stopped(ApplyStep.Check, Describe(e));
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
        Last = r;
        ReadAt = DateTimeOffset.Now;
    }

    private async Task CloseAsync()
    {
        if (connection is { } c)
        {
            connection = null;
            Port = null;
            Last = null;
            ReadAt = null;
            await c.DisposeAsync();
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
                await CloseAsync();
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
