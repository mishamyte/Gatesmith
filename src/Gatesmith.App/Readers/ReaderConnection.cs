namespace Gatesmith.App.Readers;

using Gatesmith.Device;

/// <summary>
/// One opened port: the protocol session over it, the session record and the record's traffic log. Reads go on when
/// the record or its log could not start or stopped; writes are then refused (the session refuses them once either
/// failed, and a backup cannot be saved in a record that stopped).
/// </summary>
internal sealed class ReaderConnection
{
    private readonly ILink link;
    private readonly JsonlTrafficLog? log;
    private bool closed;

    private ReaderConnection(ILink link, JsonlTrafficLog? log, ITrafficLog traffic, SessionRecorder steps)
    {
        this.link = link;
        this.log = log;
        Steps = steps;
        Reader = new Reader(new Session(link, new RecordedTrafficLog(traffic, steps)));
    }

    public Reader Reader { get; }

    public SessionRecorder Steps { get; }

    /// <summary>
    /// Gets a task that completes when the link's device went away (<see cref="IWatchedLink"/>), or null for a link
    /// that tells only at the next exchange.
    /// </summary>
    public Task<DeviceException>? Lost => (link as IWatchedLink)?.Lost;

    /// <summary>
    /// Gets why no write may start: the record or its traffic log stopped, as the session sees it. Null while both
    /// work.
    /// </summary>
    public string? WriteBlocker => Reader.Session.LogFailure is { } e ? ErrorText.Short(e) : null;

    /// <summary>
    /// Starts a session in <paramref name="store"/>, tells <paramref name="started"/> its id once its folder exists,
    /// and opens the port. The USB serial number stays out of the record and the log: both get shared.
    /// </summary>
    public static async Task<ReaderConnection> OpenAsync(
        SessionStore store,
        IReaderPorts ports,
        ReaderPort port,
        string tool,
        Action<string> started,
        CancellationToken ct)
    {
        var steps = store.Start("app", $"{port.Name} {port.UsbId}".TrimEnd());
        var made = Directory.Exists(steps.Folder);
        if (made)
        {
            started(steps.Id);
        }

        // With no folder, no log either. A record that stopped in a folder that exists gets its log, where it notes
        // why it stopped; its Failure still refuses writes.
        JsonlTrafficLog? log = null;
        ITrafficLog traffic;
        if (!made && steps.Failure is { } failure)
        {
            traffic = new FailedTrafficLog(failure);
        }
        else
        {
            try
            {
                log = new JsonlTrafficLog(steps.TrafficLogPath, new Dictionary<string, string>
                {
                    ["tool"] = tool,
                    ["port"] = port.Name,
                    ["usb"] = port.UsbId,
                    ["os"] = Environment.OSVersion.Platform.ToString(),
                });
                traffic = log;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                traffic = new FailedTrafficLog(e);
            }
        }

        try
        {
            var link = await ports.OpenAsync(port, ct);
            return new ReaderConnection(link, log, traffic, steps);
        }
        catch (Exception e)
        {
            (log as IDisposable)?.Dispose();
            steps.Closed(1, ErrorText.Short(e));
            throw;
        }
    }

    /// <summary>
    /// Records the end of the session as the app exits, unless an operation is still running: then no end is recorded,
    /// so the session stays unfinished (a write may be going out). The port and the log are left to the system to
    /// close: the log writes every line through, and waiting for the port here could hang the exit.
    /// </summary>
    public void EndOnExit(bool busy)
    {
        if (busy)
        {
            closed = true;
        }
        else
        {
            End(0, null);
        }
    }

    /// <summary>
    /// Records the end of the session (0 and no error when it ended well), closes the port and log: the port once the
    /// exchange in progress, an idle check's, has ended (it holds the session).
    /// </summary>
    public async ValueTask CloseAsync(int exitCode, string? error)
    {
        End(exitCode, error);
        try
        {
            using (await Reader.Session.LockAsync(CancellationToken.None))
            {
                await link.DisposeAsync();
            }
        }
        finally
        {
            (log as IDisposable)?.Dispose();
        }
    }

    /// <summary>Records the end of the session, once.</summary>
    private void End(int exitCode, string? error)
    {
        if (!closed)
        {
            closed = true;
            Steps.Closed(exitCode, error);
        }
    }
}
