namespace Gatesmith.Cli;

using Gatesmith.Device;
using Gatesmith.Transport.Serial;

/// <summary>One CLI run that opens a port: the port's protocol session, the session record and the traffic log.</summary>
public sealed class Run : IAsyncDisposable
{
    private readonly SerialLink link;
    private readonly JsonlTrafficLog? log;

    private Run(SerialLink link, JsonlTrafficLog? log, SessionRecorder steps)
    {
        this.link = link;
        this.log = log;
        Steps = steps;
        Session = new Session(link, log is null ? new NullTrafficLog() : log);
    }

    /// <summary>Gets the per-user data folder: the sessions, and the folders an older Gatesmith used.</summary>
    public static string DataRoot { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gatesmith");

    public Session Session { get; }

    /// <summary>
    /// Gets this run's session record: its folder holds the steps, the backups and (unless <c>--log</c> names another
    /// file) the traffic log.
    /// </summary>
    public SessionRecorder Steps { get; }

    /// <summary>Gets why the traffic log stopped, or null while it works (or when there is none).</summary>
    public string? LogProblem => log?.Failure?.Message;

    public static Run Start(CliOptions options, CancellationToken ct)
    {
        var port = PickPort(SerialPorts.List(), options.Port, options.AnyPort);
        Console.WriteLine($"{"Port",-9} {port.Name}  {port.Description} {port.UsbId}".TrimEnd());

        var store = new SessionStore(DataRoot);
        ImportOld(store);

        // One session per run that opens a port. The USB serial number stays out of the record and the log: both
        // get shared, and fixtures get published.
        var steps = store.Start(options.Command, $"{port.Name} {port.UsbId}".TrimEnd());
        Commands.Journal = steps;

        JsonlTrafficLog? log = null;
        if (!options.NoLog)
        {
            log = new JsonlTrafficLog(options.LogPath ?? steps.TrafficLogPath, new Dictionary<string, string>
            {
                ["tool"] = "gatesmith",
                ["command"] = options.Command,
                ["port"] = port.Name,
                ["usb"] = port.UsbId,
                ["os"] = Environment.OSVersion.Platform.ToString(),
            });
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            var link = SerialLink.Open(port.Name);
            return new Run(link, log, steps);
        }
        catch
        {
            (log as IDisposable)?.Dispose();
            throw;
        }
    }

    /// <summary>Prints where the session went and whether its log is complete, then closes the port and the log.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Directory.Exists(Steps.Folder))
        {
            Console.WriteLine($"{"Session",-9} {Steps.Folder}");
        }

        if (log is not null && log.Path != Steps.TrafficLogPath)
        {
            Console.WriteLine($"{"Log",-9} {log.Path}");
        }

        var reported = LogProblem;
        if (reported is not null)
        {
            Console.Error.WriteLine($"The traffic log stopped early ({reported}): it may be missing frames of this run.");
        }

        try
        {
            await link.DisposeAsync();
        }
        finally
        {
            (log as IDisposable)?.Dispose();

            // A failure that only closing the log found.
            if (reported is null && LogProblem is { } why)
            {
                Console.Error.WriteLine($"The traffic log could not be closed cleanly: {why}");
            }
        }
    }

    /// <summary>
    /// Copies the logs and backups an older Gatesmith kept into the archive, once, and says so. Any failure leaves them
    /// where they are, is reported, and does not stop the command; the next run tries again.
    /// </summary>
    internal static void ImportOld(SessionStore store)
    {
        try
        {
            var imported = store.ImportLegacy();
            if (imported.Sessions > 0)
            {
                Console.WriteLine(
                    $"{"Archive",-9} {imported.Sessions} earlier run(s) and {imported.Backups} backup(s) copied in from "
                    + "the old logs and backups folders, which were left as they were");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine($"The old logs and backups could not be copied into the archive ({ex.Message}).");
        }
    }

    /// <summary>The port to use: the only FTDI converter, or the one named, which must be FTDI unless anyPort.</summary>
    internal static SerialPortInfo PickPort(IReadOnlyList<SerialPortInfo> ports, string? port, bool anyPort)
    {
        if (port is null)
        {
            return SerialPorts.SingleCandidate(ports) ?? throw new ArgumentException(
                ports.Count(p => p.IsCandidate) == 0
                    ? "no FTDI converter found: plug in the Z-397 or pass --port"
                    : "more than one FTDI converter: pass --port (see 'gatesmith ports')");
        }

        var chosen = ports.FirstOrDefault(p => string.Equals(p.Name, port, StringComparison.OrdinalIgnoreCase))
            ?? new SerialPortInfo(port, null, null);

        if (!chosen.IsCandidate && !anyPort)
        {
            throw new ArgumentException(
                $"{chosen.Name} is not an FTDI converter{(chosen.UsbId.Length > 0 ? $" (USB {chosen.UsbId})" : string.Empty)}. "
                + "Frames sent to another device can confuse it; pass --any-port if you are sure.");
        }

        return chosen;
    }
}
