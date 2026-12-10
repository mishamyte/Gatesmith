namespace Gatesmith.Transport.Serial;

using System.IO.Ports;
using System.Threading.Channels;
using Gatesmith.Device;

/// <summary>
/// A reader on a serial port, at the original configurator's port settings (00_core §2, C §1): 9600 8N1, no flow
/// control, DTR and RTS off.
/// One background thread reads the port into a queue, so <see cref="ReadAsync"/> keeps its timeout on
/// every OS (SerialStream ignores cancellation on Windows).
/// </summary>
public sealed class SerialLink : ILink
{
    private const int BaudRate = 9600;

    private readonly SerialPort port;
    private readonly Channel<byte[]> received = Channel.CreateUnbounded<byte[]>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

    private readonly Thread readerThread;
    private byte[] pending = [];
    private int pendingOffset;
    private volatile bool disposed;

    private SerialLink(SerialPort port)
    {
        this.port = port;
        readerThread = new Thread(ReadLoop) { IsBackground = true, Name = $"Gatesmith serial {port.PortName}" };
        readerThread.Start();
    }

    public string Name => port.PortName;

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
        catch (UnauthorizedAccessException ex)
        {
            port.Dispose();
            throw new DeviceException(ErrorCode.PortBusy, $"{portName} is in use by another program", ex);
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
        ThrowIfLost();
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

    public async Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct)
    {
        if (buffer.IsEmpty)
        {
            return 0;
        }

        var copied = CopyAvailable(buffer.Span);
        if (copied > 0)
        {
            return copied;
        }

        if (timeout <= TimeSpan.Zero)
        {
            ThrowIfLost();
            return 0;
        }

        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(timeout);
        try
        {
            if (!await received.Reader.WaitToReadAsync(timer.Token).ConfigureAwait(false))
            {
                ThrowIfLost();
                return 0;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return 0;
        }
        catch (DeviceException)
        {
            throw;
        }

        return CopyAvailable(buffer.Span);
    }

    /// <summary>
    /// Closes the port off the caller's thread: closing can stall on an unplugged converter, and the reader thread
    /// takes up to a read timeout to stop.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        await Task.Run(() =>
        {
            TryClose(port);
            readerThread.Join(TimeSpan.FromSeconds(1));
            port.Dispose();
        }).ConfigureAwait(false);
    }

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

    private int CopyAvailable(Span<byte> target)
    {
        var copied = 0;
        while (copied < target.Length)
        {
            if (pendingOffset >= pending.Length)
            {
                if (!received.Reader.TryRead(out var chunk))
                {
                    break;
                }

                pending = chunk;
                pendingOffset = 0;
            }

            var n = Math.Min(target.Length - copied, pending.Length - pendingOffset);
            pending.AsSpan(pendingOffset, n).CopyTo(target[copied..]);
            pendingOffset += n;
            copied += n;
        }

        return copied;
    }

    private void ThrowIfLost()
    {
        if (received.Reader.Completion.IsCompleted)
        {
            throw received.Reader.Completion.Exception?.InnerException as DeviceException
                ?? new DeviceException(ErrorCode.LinkLost, $"{Name} is closed");
        }
    }

    private void ReadLoop()
    {
        var buffer = new byte[256];
        while (!disposed)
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
                // Any failure of the port ends the link; an exception escaping this thread would kill the process.
                received.Writer.TryComplete(disposed
                    ? null
                    : new DeviceException(ErrorCode.LinkLost, $"{port.PortName} was disconnected", ex));
                return;
            }

            if (n > 0)
            {
                received.Writer.TryWrite(buffer.AsSpan(0, n).ToArray());
            }
        }

        received.Writer.TryComplete();
    }
}
