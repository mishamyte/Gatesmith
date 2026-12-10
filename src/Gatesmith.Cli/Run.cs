namespace Gatesmith.Cli;

using Gatesmith.Device;
using Gatesmith.Transport.Serial;

/// <summary>One CLI run: the chosen port, its session and the traffic log.</summary>
public sealed class Run : IAsyncDisposable
{
    private readonly SerialLink link;
    private readonly JsonlTrafficLog? log;

    private Run(SerialLink link, JsonlTrafficLog? log)
    {
        this.link = link;
        this.log = log;
        Session = new Session(link, log is null ? new NullTrafficLog() : log);
    }

    public Session Session { get; }

    /// <summary>Gets why the traffic log stopped, or null while it works (or when there is none).</summary>
    public string? LogProblem => log?.Failure?.Message;

    public static Run Start(CliOptions options, CancellationToken ct)
    {
        var port = PickPort(SerialPorts.List(), options.Port, options.AnyPort);
        Console.WriteLine($"{"Port",-9} {port.Name}  {port.Description} {port.UsbId}".TrimEnd());

        JsonlTrafficLog? log = null;
        if (!options.NoLog)
        {
            var path = options.LogPath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Gatesmith",
                "logs",
                $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{options.Command}.jsonl");

            // The USB serial number stays out of the log: logs get shared, fixtures get published.
            log = new JsonlTrafficLog(path, new Dictionary<string, string>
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
            return new Run(link, log);
        }
        catch
        {
            (log as IDisposable)?.Dispose();
            throw;
        }
    }

    /// <summary>Prints where the log went.</summary>
    public void Finish()
    {
        if (log is not null)
        {
            Console.WriteLine($"{"Log",-9} {log.Path}");
        }

        if (LogProblem is { } why)
        {
            Console.Error.WriteLine($"The traffic log stopped early ({why}): it may be missing frames of this run.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        var reported = LogProblem;
        try
        {
            await link.DisposeAsync();
        }
        finally
        {
            (log as IDisposable)?.Dispose();

            // Finish ran before this: a failure that only closing the log found is reported here.
            if (reported is null && LogProblem is { } why)
            {
                Console.Error.WriteLine($"The traffic log could not be closed cleanly: {why}");
            }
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
