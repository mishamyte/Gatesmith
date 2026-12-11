namespace Gatesmith.Usb.Ftdi.Tests;

using System.Collections.Concurrent;

/// <summary>
/// An FTDI chip on a fake USB connection: records the requests and what was written, and hands out the bulk-in
/// transfers a test queues. With none queued a read times out, as on Android, after a short wait.
/// </summary>
internal sealed class FakeUsb : IUsbConnection
{
    private readonly BlockingCollection<Func<byte[], int>> transfers = [];
    private int polls;
    private int bulkOuts;

    public string Name => "usb-test";

    public int PacketSize { get; init; } = 64;

    public ConcurrentQueue<(byte Request, ushort Value, ushort Index)> Requests { get; } = [];

    public ConcurrentQueue<byte> Written { get; } = [];

    /// <summary>A request with this code fails.</summary>
    public byte? Refuses { get; set; }

    /// <summary>The chip is unplugged: every transfer fails.</summary>
    public bool Unplugged { get; set; }

    /// <summary>Bulk-out takes at most this many bytes a transfer.</summary>
    public int WriteChunk { get; set; } = int.MaxValue;

    /// <summary>Gets or sets how many bytes the chip takes before its writes fail (pulled mid-write).</summary>
    public int WriteLimit { get; set; } = int.MaxValue;

    /// <summary>Gets the bulk-out transfers tried, failed ones too.</summary>
    public int BulkOuts => Volatile.Read(ref bulkOuts);

    public bool Disposed { get; private set; }

    /// <summary>Gets or sets what every request throws, as a platform's USB call may when the device goes.</summary>
    public Exception? RequestThrows { get; set; }

    /// <summary>How many status polls the link sent.</summary>
    public int Polls => Volatile.Read(ref polls);

    /// <summary>
    /// Queues one bulk-in transfer: the packets given, each started with the chip's 2 status bytes. A short packet ends
    /// a transfer, so every packet but the last is full.
    /// </summary>
    public void Send(params byte[][] packets)
    {
        if (packets.Length == 0 || packets[..^1].Any(p => p.Length != PacketSize - 2))
        {
            throw new ArgumentException("only the last packet of a transfer may be short", nameof(packets));
        }

        transfers.Add(buffer =>
        {
            var n = 0;
            foreach (var p in packets)
            {
                buffer[n] = 0x01;
                buffer[n + 1] = 0x60;
                p.CopyTo(buffer, n + 2);
                n += 2 + p.Length;
            }

            return n;
        });
    }

    /// <summary>Queues a bulk-in transfer that throws, as a platform's USB call may when the device goes.</summary>
    public void Throw() => transfers.Add(_ => throw new InvalidOperationException("device gone"));

    public int ControlOut(byte request, ushort value, ushort index, int timeoutMs)
    {
        if (RequestThrows is { } e)
        {
            throw e;
        }

        Requests.Enqueue((request, value, index));
        return Unplugged || request == Refuses ? -1 : 0;
    }

    public int ControlIn(byte request, ushort value, ushort index, byte[] buffer, int timeoutMs)
    {
        Interlocked.Increment(ref polls);
        return Unplugged ? -1 : 2;
    }

    public int BulkIn(byte[] buffer, int timeoutMs)
    {
        if (Unplugged)
        {
            return -1;
        }

        return transfers.TryTake(out var transfer, Math.Min(timeoutMs, 20)) ? transfer(buffer) : -1;
    }

    public int BulkOut(byte[] buffer, int offset, int length, int timeoutMs)
    {
        Interlocked.Increment(ref bulkOuts);
        if (Unplugged || Written.Count >= WriteLimit)
        {
            return -1;
        }

        var n = Math.Min(Math.Min(length, WriteChunk), WriteLimit - Written.Count);
        foreach (var b in buffer.AsSpan(offset, n))
        {
            Written.Enqueue(b);
        }

        return n;
    }

    public void Dispose() => Disposed = true;
}
