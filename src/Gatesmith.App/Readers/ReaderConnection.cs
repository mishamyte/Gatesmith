namespace Gatesmith.App.Readers;

using Gatesmith.Device;

/// <summary>
/// One opened port: the protocol session over it, the session record and the record's traffic log. Reads go on when
/// the record or its log could not start or stopped; writes are then refused (the session refuses them once its log
/// failed, and a backup cannot be saved in a record that stopped).
/// </summary>
internal sealed class ReaderConnection : IAsyncDisposable
{
    private readonly ILink link;
    private readonly JsonlTrafficLog? log;
    private readonly ITrafficLog traffic;

    private ReaderConnection(
        ReaderPort port, ILink link, JsonlTrafficLog? log, ITrafficLog traffic, SessionRecorder steps)
    {
        Port = port;
        this.link = link;
        this.log = log;
        this.traffic = traffic;
        Steps = steps;
        Reader = new Reader(new Session(link, traffic));
    }

    public ReaderPort Port { get; }

    public Reader Reader { get; }

    public SessionRecorder Steps { get; }

    /// <summary>Gets why no write may start: the record or its traffic log stopped. Null while both work.</summary>
    public string? WriteBlocker => Steps.Failure?.Message ?? traffic.Failure?.Message;

    /// <summary>
    /// Starts a session in <paramref name="store"/> and opens the port. The USB serial number stays out of the record
    /// and the log: both get shared.
    /// </summary>
    public static async Task<ReaderConnection> OpenAsync(
        SessionStore store, IReaderPorts ports, ReaderPort port, string tool, CancellationToken ct)
    {
        var steps = store.Start("app", $"{port.Name} {port.UsbId}".TrimEnd());
        JsonlTrafficLog? log = null;
        ITrafficLog traffic;
        if (steps.Failure is { } failure)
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
            return new ReaderConnection(port, link, log, traffic, steps);
        }
        catch (Exception e)
        {
            (log as IDisposable)?.Dispose();
            steps.Closed(1, e.Message);
            throw;
        }
    }

    /// <summary>Records the end of the session, then closes the port and the log.</summary>
    public async ValueTask DisposeAsync()
    {
        Steps.Closed(0, null);
        try
        {
            await link.DisposeAsync();
        }
        finally
        {
            (log as IDisposable)?.Dispose();
        }
    }
}
