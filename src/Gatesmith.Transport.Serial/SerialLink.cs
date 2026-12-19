namespace Gatesmith.Transport.Serial;

using System.IO.Ports;
using Gatesmith.Device;

/// <summary>
/// A reader on a serial port, at the original configurator's port settings (00_core §2, C §1): 9600 8N1, no flow
/// control, DTR and RTS off.
/// One background thread reads the port into a queue, so <see cref="ReadAsync"/> keeps its timeout on
/// every OS (SerialStream ignores cancellation on Windows).
/// </summary>
public sealed class SerialLink : IWatchedLink
{
    private const int BaudRate = 9600;

    /// <summary>The errno for a device in use, on Linux and macOS alike.</summary>
    private const int Ebusy = 16;

    private readonly SerialPort port;
    private readonly ReceiveQueue received;
    private readonly Thread readerThread;
    private int disposed;

    private SerialLink(SerialPort port)
    {
        this.port = port;
        received = new ReceiveQueue(port.PortName);
        readerThread = new Thread(ReadLoop) { IsBackground = true, Name = $"Gatesmith serial {port.PortName}" };
        readerThread.Start();
    }

    public string Name => port.PortName;

    /// <summary>Gets a task that completes when the port fails while open: the converter was unplugged.</summary>
    public Task<DeviceException> Lost => received.Lost;

    private bool Disposed => Volatile.Read(ref disposed) != 0;

    /// <summary>
    /// Opens a port. Throws <see cref="DeviceException"/> with PortBusy or PortError, or LinkLost when the converter
    /// goes away right after opening.
    /// </summary>
    public static SerialLink Open(string portName)
    {
        var port = new SerialPort(portName, BaudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            DtrEnable = false,
            RtsEnable = false,
            ReadTimeout = 100,
            WriteTimeout = 1000,
        };

        try
        {
            port.Open();
        }
        catch (UnauthorizedAccessException ex) when (HeldByAnother(ex))
        {
            port.Dispose();
            throw new DeviceException(ErrorCode.PortBusy, $"{portName} is in use by another program", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            // Linux or macOS: not another program, so waiting for the port would not help (a permission, most likely).
            port.Dispose();
            var why = ex.InnerException?.Message ?? ex.Message;
            throw new DeviceException(ErrorCode.PortError, $"cannot open {portName}: {why}", ex);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException)
        {
            port.Dispose();
            throw new DeviceException(ErrorCode.PortError, $"cannot open {portName}: {ex.Message}", ex);
        }

        try
        {
            port.DiscardInBuffer();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The converter went away just after the open (an unplugged FTDI port throws UnauthorizedAccessException
            // here too): the port must not stay open behind the error.
            TryClose(port);
            port.Dispose();
            throw new DeviceException(ErrorCode.LinkLost, $"{portName}: the converter went away: {ex.Message}", ex);
        }

        return new SerialLink(port);
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        received.ThrowIfLost();
        try
        {
            await port.BaseStream.WriteAsync(data, ct).ConfigureAwait(false);
            await port.BaseStream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException
                                       or UnauthorizedAccessException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            // An unplugged FTDI port can throw UnauthorizedAccessException, and aborted I/O a cancellation nobody asked for.
            throw new DeviceException(ErrorCode.LinkLost, $"{Name}: write failed: {ex.Message}", ex);
        }
    }

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct) =>
        received.ReadAsync(buffer, timeout, ct);

    /// <summary>
    /// Closes the port off the caller's thread: closing can stall on an unplugged converter, and the reader thread
    /// takes up to a read timeout to stop.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
        {
            return;
        }

        received.Complete();
        await Task.Run(() =>
        {
            TryClose(port);
            readerThread.Join(TimeSpan.FromSeconds(1));
            port.Dispose();
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether a failed open means another program holds the port. Windows says so with this exception alone. On Linux
    /// and macOS .NET wraps every failed open in it, with the errno's exception inside (an <see cref="IOException"/>
    /// whose HResult is the errno, when no exception type fits it): only EBUSY means another program.
    /// </summary>
    private static bool HeldByAnother(UnauthorizedAccessException ex) =>
        OperatingSystem.IsWindows() || ex.InnerException is IOException { HResult: Ebusy };

    /// <summary>Closes the port, best effort: the device may be gone, and that must not replace the error.</summary>
    private static void TryClose(SerialPort port)
    {
        try
        {
            port.Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Nothing to do: the caller's own error, or none, is what counts.
        }
    }

    private void ReadLoop()
    {
        var buffer = new byte[256];
        while (!Disposed)
        {
            int n;
            try
            {
                n = port.BaseStream.Read(buffer, 0, buffer.Length);
            }
            catch (TimeoutException)
            {
                continue;
            }
            catch (Exception ex)
            {
                // Any failure of the port ends the link (unless it was closing); an exception escaping this thread
                // would kill the process.
                received.Fail(new DeviceException(ErrorCode.LinkLost, $"{port.PortName} was disconnected", ex));
                return;
            }

            received.Post(buffer.AsSpan(0, n));
        }

        received.Complete();
    }
}
