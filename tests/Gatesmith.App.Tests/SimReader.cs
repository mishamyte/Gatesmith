namespace Gatesmith.App.Tests;

using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// A reader on a link that answers at once: 28 with its identity, 2A with its parameters, 1C by storing them (a
/// 5-byte block keeps d0..d4 summing to A7, as the Matrix-II does) and anything else with a refusal. By default a
/// Matrix-II MF-I 0.0.15 in protected mode, as captured on hardware. Nothing waits unless <see cref="Gate"/> is set,
/// so a test on the UI thread sees an operation finish.
/// </summary>
public sealed class SimReader(string identity = "0F 00 00 01", string parameters = "01 00 00 00 A6") : ILink
{
    private const byte Ok = 0x55;
    private const byte Refused = 0x02;
    private readonly Queue<byte[]> incoming = new();
    private byte[] data = Hex.Parse(parameters);

    public string Name => "sim";

    /// <summary>Gets every frame sent, as hex.</summary>
    public List<string> Written { get; } = [];

    /// <summary>Gets the command bytes sent, in order.</summary>
    public IEnumerable<byte> Commands => Written.Select(f => Hex.Parse(f)[3]);

    /// <summary>Gets or sets the 28 identity, as hex: changing it swaps the reader on the converter.</summary>
    public string Identity { get; set; } = identity;

    /// <summary>Gets or sets a value indicating whether reads throw LinkLost, as when unplugged.</summary>
    public bool Unplugged { get; set; }

    /// <summary>Gets or sets a value indicating whether the reply to 1C comes with a bad checksum.</summary>
    public bool GarbleWrites { get; set; }

    /// <summary>Gets or sets a value indicating whether 2A replies come with a bad checksum.</summary>
    public bool GarbleReads { get; set; }

    /// <summary>Gets or sets the status 2A answers with (55 sends the parameters, anything else only itself).</summary>
    public byte ReadStatus { get; set; } = Ok;

    /// <summary>Gets or sets the status 1C answers with (55 accepts).</summary>
    public byte WriteStatus { get; set; } = Ok;

    /// <summary>Gets or sets a value indicating whether 1C stores what it gets, whatever its status.</summary>
    public bool StoresWrites { get; set; } = true;

    /// <summary>Gets or sets what 1C stores in place of what it gets, as hex; null stores what it gets.</summary>
    public string? StoresInstead { get; set; }

    /// <summary>
    /// Gets or sets what happens once the 1C reply is queued, before it is read: <see cref="Unplugged"/> loses the
    /// reply, and the read settings shape the read-back.
    /// </summary>
    public Action<SimReader>? AfterWrite { get; set; }

    /// <summary>Gets or sets a task every read waits for: it holds an operation open until it completes.</summary>
    public Task? Gate { get; set; }

    /// <summary>Gets or sets a value indicating whether the link was closed.</summary>
    public bool Closed { get; set; }

    /// <summary>Changes the parameters behind the app's back, as another program would.</summary>
    public void Store(string hex) => data = Hex.Parse(hex);

    public Task WriteAsync(ReadOnlyMemory<byte> frame, CancellationToken ct)
    {
        var request = frame.ToArray();
        Written.Add(Hex.Format(request));
        incoming.Enqueue(Reply(request));
        if (request[3] == Command.WriteParams)
        {
            AfterWrite?.Invoke(this);
        }

        return Task.CompletedTask;
    }

    public async Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct)
    {
        if (Gate is { } gate)
        {
            await gate;
        }

        if (Unplugged)
        {
            throw new DeviceException(ErrorCode.LinkLost, "sim was unplugged");
        }

        if (!incoming.TryDequeue(out var chunk))
        {
            return 0;
        }

        chunk.CopyTo(buffer);
        return chunk.Length;
    }

    public ValueTask DisposeAsync()
    {
        Closed = true;
        return ValueTask.CompletedTask;
    }

    private static byte[] Garbled(byte[] frame)
    {
        frame[^1] ^= 0xFF;
        return frame;
    }

    private byte[] Reply(byte[] request)
    {
        var command = request[3];
        switch (command)
        {
            case Command.Version:
                return Frame.Build(FrameType.Normal, command, [Ok, .. Hex.Parse(Identity)]);
            case Command.ReadParams:
                var read = ReadStatus == Ok
                    ? Frame.Build(FrameType.Normal, command, [Ok, .. data])
                    : Frame.Build(FrameType.Normal, command, [ReadStatus]);
                return GarbleReads ? Garbled(read) : read;
            case Command.WriteParams:
                if (StoresWrites)
                {
                    data = StoresInstead is { } instead ? Hex.Parse(instead) : Stored(request[4..^2]);
                }

                var reply = Frame.Build(FrameType.WriteParams, command, [WriteStatus]);
                return GarbleWrites ? Garbled(reply) : reply;
            default:
                return Frame.Build(FrameType.Normal, command, [Refused]);
        }
    }

    /// <summary>The block after 1C: its payload over d1.., with the check byte of a 5-byte block.</summary>
    private byte[] Stored(byte[] payload)
    {
        var next = data.ToArray();
        payload.AsSpan(0, Math.Min(payload.Length, next.Length - 1)).CopyTo(next.AsSpan(1));
        if (next.Length == 5)
        {
            next[4] = (byte)(0xA7 - next[0] - next[1] - next[2] - next[3]);
        }

        return next;
    }
}
