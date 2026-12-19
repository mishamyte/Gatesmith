namespace Gatesmith.Usb.Ftdi;

using Gatesmith.Device;

/// <summary>
/// A reader behind an FTDI converter reached over USB directly (Android's USB host), at the original configurator's
/// port settings (00_core §2, C §1): 9600 8N1, no flow control, DTR and RTS off. One background thread reads the chip
/// into a <see cref="ReceiveQueue"/>. The chip sends its status every few milliseconds even with nothing to say, so a
/// read that times out asks the chip whether it is still there: a chip that does not answer was unplugged.
/// </summary>
public sealed class FtdiLink : IWatchedLink
{
    /// <summary>The original configurator's speed.</summary>
    public const int BaudRate = 9600;

    private const int ControlTimeoutMs = 500;
    private const int ReadTimeoutMs = 200;
    private const int WriteTimeoutMs = 1000;

    private readonly IUsbConnection usb;
    private readonly int packetSize;
    private readonly ReceiveQueue received;
    private readonly Thread readerThread;
    private int disposed;

    private FtdiLink(IUsbConnection usb, int packetSize)
    {
        this.usb = usb;
        this.packetSize = packetSize;
        received = new ReceiveQueue(usb.Name);
        readerThread = new Thread(ReadLoop) { IsBackground = true, Name = $"Gatesmith USB {usb.Name}" };
        readerThread.Start();
    }

    public string Name => usb.Name;

    /// <summary>Gets a task that completes when the chip fails while open: the converter was unplugged.</summary>
    public Task<DeviceException> Lost => received.Lost;

    private bool Disposed => Volatile.Read(ref disposed) != 0;

    /// <summary>
    /// Sets the chip up and starts reading it: reset, speed, 8N1, no flow control, DTR and RTS off, then both buffers
    /// purged, as opening a serial port does. Owns <paramref name="usb"/> from here, also when it throws.
    /// </summary>
    /// <exception cref="DeviceException">
    /// PortError when the chip refuses a request or its packets cannot hold data; LinkLost when it goes away.
    /// </exception>
    public static FtdiLink Open(IUsbConnection usb)
    {
        ArgumentNullException.ThrowIfNull(usb);
        var (baudValue, baudIndex) = Ftdi.Divisor(BaudRate);
        (string What, byte Request, ushort Value, ushort Index)[] setup =
        [
            ("reset", Ftdi.Reset, 0, 0),
            ("set the speed", Ftdi.SetBaudRate, baudValue, baudIndex),
            ("set 8N1", Ftdi.SetData, Ftdi.EightNoneOne, 0),
            ("turn flow control off", Ftdi.SetFlowControl, 0, 0),
            ("turn DTR and RTS off", Ftdi.SetModemControl, Ftdi.DtrRtsOff, 0),
            ("drop what it was to send", Ftdi.Reset, Ftdi.PurgeHostToChip, 0),
            ("drop what it received", Ftdi.Reset, Ftdi.PurgeChipToHost, 0),
        ];
        try
        {
            var packetSize = usb.PacketSize;
            if (packetSize <= Ftdi.StatusBytes)
            {
                throw new DeviceException(ErrorCode.PortError, $"{usb.Name}: {packetSize}-byte packets hold no data");
            }

            foreach (var (what, request, value, index) in setup)
            {
                if (Transfer(usb.Name, () => usb.ControlOut(request, value, index, ControlTimeoutMs)) < 0)
                {
                    throw new DeviceException(ErrorCode.PortError, $"{usb.Name}: the converter did not {what}");
                }
            }

            return new FtdiLink(usb, packetSize);
        }
        catch
        {
            usb.Dispose();
            throw;
        }
    }

    /// <summary>Sends the bytes off the caller's thread: a USB transfer blocks.</summary>
    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        received.ThrowIfLost();
        var bytes = data.ToArray();
        await Task.Run(
            () =>
            {
                for (var sent = 0; sent < bytes.Length;)
                {
                    var n = Transfer(Name, () => usb.BulkOut(bytes, sent, bytes.Length - sent, WriteTimeoutMs));
                    if (n <= 0)
                    {
                        throw new DeviceException(ErrorCode.LinkLost, $"{Name}: write failed");
                    }

                    sent += n;
                }
            },
            CancellationToken.None).ConfigureAwait(false);
    }

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct) =>
        received.ReadAsync(buffer, timeout, ct);

    /// <summary>
    /// Stops the reader thread, then closes the connection off the caller's thread: the thread takes up to a read
    /// timeout to stop, and the connection must not close under a transfer.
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
            readerThread.Join(TimeSpan.FromSeconds(1));
            usb.Dispose();
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Runs one transfer: a platform's exception means the device is gone. A negative result is the caller's to judge
    /// (a read that timed out, or a request the chip refused).
    /// </summary>
    private static int Transfer(string name, Func<int> transfer)
    {
        try
        {
            return transfer();
        }
        catch (Exception e) when (e is not DeviceException)
        {
            throw new DeviceException(ErrorCode.LinkLost, $"{name} was disconnected: {ErrorText.Short(e)}", e);
        }
    }

    /// <summary>Whether the chip still answers a status poll.</summary>
    private bool Answers() =>
        Transfer(Name, () => usb.ControlIn(Ftdi.PollModemStatus, 0, 0, new byte[Ftdi.StatusBytes], ControlTimeoutMs))
        >= 0;

    private void ReadLoop()
    {
        var transfer = new byte[packetSize * 16];
        var data = new byte[transfer.Length];
        var bulkIn = () => usb.BulkIn(transfer, ReadTimeoutMs);
        try
        {
            while (!Disposed)
            {
                var n = Transfer(Name, bulkIn);
                if (n > transfer.Length)
                {
                    throw new DeviceException(ErrorCode.LinkLost, $"{Name} read {n} bytes into {transfer.Length}");
                }

                if (n >= 0)
                {
                    received.Post(data.AsSpan(0, Ftdi.Payload(transfer.AsSpan(0, n), packetSize, data)));
                }
                else if (!Disposed && !Answers())
                {
                    throw new DeviceException(ErrorCode.LinkLost, $"{Name} was unplugged");
                }
            }

            received.Complete();
        }
        catch (Exception e)
        {
            // Any failure ends the link (unless it was closing): an exception escaping this thread would kill the
            // process.
            received.Fail(e as DeviceException
                ?? new DeviceException(ErrorCode.LinkLost, $"{Name} failed: {ErrorText.Short(e)}", e));
        }
    }
}
