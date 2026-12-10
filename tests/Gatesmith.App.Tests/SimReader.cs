namespace Gatesmith.App.Tests;

using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// A reader on a link that answers at once: 28 with its identity, 2A with its parameters, 1C by storing them (a
/// 5-byte block keeps d0..d4 summing to A7, as the Matrix-II does) and anything else with a refusal. By default a
/// Matrix-II MF-I 0.0.15 in protected mode, as captured on hardware. Nothing waits, so a test on the UI thread sees an
/// operation finish.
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

    /// <summary>Gets or sets a value indicating whether reads throw LinkLost, as when unplugged.</summary>
    public bool Unplugged { get; set; }

    /// <summary>Gets or sets a value indicating whether the reply to 1C comes with a bad checksum.</summary>
    public bool GarbleWrites { get; set; }

    /// <summary>Gets or sets a value indicating whether the link was closed.</summary>
    public bool Closed { get; set; }

    /// <summary>Changes the parameters behind the app's back, as another program would.</summary>
    public void Store(string hex) => data = Hex.Parse(hex);

    public Task WriteAsync(ReadOnlyMemory<byte> frame, CancellationToken ct)
    {
        var request = frame.ToArray();
        Written.Add(Hex.Format(request));
        incoming.Enqueue(Reply(request));
        return Task.CompletedTask;
    }

    public Task<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct)
    {
        if (Unplugged)
        {
            throw new DeviceException(ErrorCode.LinkLost, "sim was unplugged");
        }

        if (!incoming.TryDequeue(out var chunk))
        {
            return Task.FromResult(0);
        }

        chunk.CopyTo(buffer);
        return Task.FromResult(chunk.Length);
    }

    public ValueTask DisposeAsync()
    {
        Closed = true;
        return ValueTask.CompletedTask;
    }

    private byte[] Reply(byte[] request)
    {
        var command = request[3];
        switch (command)
        {
            case Command.Version:
                return Frame.Build(FrameType.Normal, command, [Ok, .. Hex.Parse(identity)]);
            case Command.ReadParams:
                return Frame.Build(FrameType.Normal, command, [Ok, .. data]);
            case Command.WriteParams:
                var payload = request[4..^2];
                var next = data.ToArray();
                payload.AsSpan(0, Math.Min(payload.Length, next.Length - 1)).CopyTo(next.AsSpan(1));
                if (next.Length == 5)
                {
                    next[4] = (byte)(0xA7 - next[0] - next[1] - next[2] - next[3]);
                }

                data = next;
                var reply = Frame.Build(FrameType.WriteParams, command, [Ok]);
                if (GarbleWrites)
                {
                    reply[^1] ^= 0xFF;
                }

                return reply;
            default:
                return Frame.Build(FrameType.Normal, command, [Refused]);
        }
    }
}
