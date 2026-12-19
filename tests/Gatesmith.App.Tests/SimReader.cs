namespace Gatesmith.App.Tests;

using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// A reader on a link that answers at once: 28 with its identity, 2A with its parameters, 1C by storing them (a
/// 5-byte block keeps d0..d4 summing to A7, as the Matrix-II does), 2B with <see cref="Filters"/> when set, 2C by
/// storing the switches (TLV, as models 15/16 do) or with <see cref="AutoSetsTo"/> (2C 00), and anything else with a
/// refusal. By default a Matrix-II MF-I 0.0.15 in protected mode, as captured on hardware, which refuses 2B here
/// unless <see cref="Filters"/> is set. Nothing
/// waits unless <see cref="Gate"/> is set, so a test on the UI thread sees an operation finish.
/// </summary>
public sealed class SimReader(string identity = "0F 00 00 01", string parameters = SimReader.Matrix2Params)
    : IWatchedLink
{
    /// <summary>A Matrix-II's parameters in protected mode (d0 = 1), so its filters are read.</summary>
    public const string Matrix2Params = "01 00 00 00 A6";

    /// <summary><see cref="Matrix2Params"/> out of protected mode (d0 = 0), so its filters are not asked for.</summary>
    public const string Matrix2ParamsUnprotected = "00 00 00 00 A7";

    /// <summary>A Matrix3-NFC (model 15): the reader that takes filter switches.</summary>
    public const string Nfc = "01 00 01 0F";

    /// <summary>Its parameters in protected mode, so its filters are read.</summary>
    public const string NfcParams = "01 00 00 00 00 05 00 00 00";

    /// <summary><see cref="NfcParams"/> out of protected mode (d0 = 0), so its filters are not asked for.</summary>
    public const string NfcParamsUnprotected = "00 00 00 00 00 05 00 00 00";

    /// <summary>A CP-Z-2 NFC (model 13): it sets its filters only automatically and is never asked for them.</summary>
    public const string Cpz2Nfc = "01 00 01 0D";

    /// <summary>A Matrix-II MF-K (model 14): as <see cref="Cpz2Nfc"/>.</summary>
    public const string Matrix2Mfk = "01 00 01 0E";

    /// <summary>A CP-Z-2 MF-I 1.7.28, as captured: it sets its filters only automatically.</summary>
    public const string Cpz2 = "1C 07 01 04";

    /// <summary>
    /// A CP-Z-2 MF-I 1.6.5, which refuses 2B and 2C 00 (SPEC §8 row 23). Only the identity: the sim refuses 2B while
    /// <see cref="Filters"/> is null and 2C 00 only when <see cref="FilterWriteStatus"/> says so.
    /// </summary>
    public const string Cpz2Old = "05 06 01 04";

    /// <summary>A Z-2 USB MF desktop reader, firmware 0.6.5: it reads no settings and makes parameters cards.</summary>
    public const string Z2 = "05 06 00 0A";

    /// <summary>The default switches as a 2B block, Zero not inverted (B §5.2).</summary>
    public const string DefaultFilters = "AA 55 " + DefaultFiltersBody;

    /// <summary><see cref="DefaultFilters"/> after its AA 55 header.</summary>
    public const string DefaultFiltersBody =
        "00 00 10 00 00 00 02 00 00 00 00 00 00 00 30 35 00 00 00 00 00 00 00 00 00 00 00 00 00 00";

    /// <summary>
    /// <see cref="DefaultFilters"/> with bit 0x11.6 set, the switch automatic setup set on the CP-Z-2 captured in
    /// master mode (SPEC §8 row 19); the rest of that reader's block differs.
    /// </summary>
    public const string AutoSetFilters =
        "AA 55 00 00 10 00 00 00 02 00 00 00 00 00 00 00 30 75 00 00 00 00 00 00 00 00 00 00 00 00 00 00";

    private const byte Ok = 0x55;
    private const byte Refused = 0x02;

    /// <summary>Where each TLV tag's switch lives in the 2B block (B §2.1, §3.1), Zero not inverted.</summary>
    private static readonly Dictionary<byte, (int Index, byte Mask)> Tags = new()
    {
        [0x83] = (0x08, 0x02), [0x88] = (0x12, 0x01), [0x82] = (0x10, 0x10), [0x84] = (0x11, 0x10),
        [0x89] = (0x11, 0x20), [0x85] = (0x10, 0x40), [0x86] = (0x10, 0x80), [0x87] = (0x10, 0x20),
        [0x90] = (0x11, 0x04), [0x91] = (0x11, 0x04), [0x92] = (0x11, 0x01), [0x93] = (0x10, 0x01),
        [0x95] = (0x10, 0x08), [0x94] = (0x10, 0x04), [0x8A] = (0x12, 0x02), [0x8B] = (0x12, 0x40),
        [0x8C] = (0x12, 0x80),
    };

    private readonly Queue<byte[]> incoming = new();
    private readonly TaskCompletionSource<DeviceException> lost =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private byte[] data = Hex.Parse(parameters);
    private int codesRead;

    public string Name => "sim";

    /// <summary>Gets every frame sent, as hex.</summary>
    public List<string> Written { get; } = [];

    /// <summary>Gets the command bytes sent, in order.</summary>
    public IEnumerable<byte> Commands => Written.Select(f => Hex.Parse(f)[3]);

    /// <summary>Gets the parameters card codes (1F) sent, in order, as hex.</summary>
    public string Codes => string.Join(
        ' ', Written.Select(Hex.Parse).Where(f => f[3] == Command.Z2FilterCode).Select(f => $"{f[4]:X2}"));

    /// <summary>Gets or sets the 28 identity, as hex: changing it swaps the reader on the converter.</summary>
    public string Identity { get; set; } = identity;

    /// <summary>Gets or sets a value indicating whether reads throw LinkLost, as when unplugged.</summary>
    public bool Unplugged { get; set; }

    /// <summary>
    /// Gets or sets how many 1F replies are read before the link is lost, as a converter unplugged between two codes;
    /// null never.
    /// </summary>
    public int? UnplugAfterCodes { get; set; }

    /// <summary>Gets or sets a value indicating whether nothing is answered, as from a reader that stopped.</summary>
    public bool Silent { get; set; }

    /// <summary>Gets or sets a value indicating whether the reply to 1C comes with a bad checksum.</summary>
    public bool GarbleWrites { get; set; }

    /// <summary>Gets or sets a value indicating whether the reply to 2C comes with a bad checksum.</summary>
    public bool GarbleFilterWrites { get; set; }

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
    /// Gets or sets what happens once a write's reply is queued, before it is read (each 1F code's: once a code):
    /// <see cref="Unplugged"/> loses the reply, and the read settings shape the read-back.
    /// </summary>
    public Action<SimReader>? AfterWrite { get; set; }

    /// <summary>Gets or sets the 32-byte filter block 2B answers with, as hex; null refuses 2B.</summary>
    public string? Filters { get; set; }

    /// <summary>Gets or sets the status 2C answers with (55 accepts and stores).</summary>
    public byte FilterWriteStatus { get; set; } = Ok;

    /// <summary>Gets or sets the status a Z-2 answers each parameters card code (1F) with.</summary>
    public byte CardStatus { get; set; } = Ok;

    /// <summary>Gets or sets the block an accepted 2C 00 leaves, as hex; null leaves the block as it was.</summary>
    public string? AutoSetsTo { get; set; }

    /// <summary>Gets or sets a task every read waits for: it holds an operation open until it completes.</summary>
    public Task? Gate { get; set; }

    /// <summary>Gets or sets a value indicating whether the link was closed.</summary>
    public bool Closed { get; set; }

    /// <summary>Gets a task that completes when <see cref="Unplug"/> is called, as a converter's link says.</summary>
    public Task<DeviceException> Lost => lost.Task;

    /// <summary>A Matrix3-NFC in protected mode with the default switches: it reads and takes switches.</summary>
    public static SimReader NfcWithFilters() => new(Nfc, NfcParams) { Filters = DefaultFilters };

    /// <summary>A CP-Z-2 with the default switches; automatic setup leaves the block <paramref name="after"/>.
    /// </summary>
    public static SimReader Cpz2AutoSetting(string after) =>
        new(Cpz2) { Filters = DefaultFilters, AutoSetsTo = after };

    /// <summary>Changes the parameters behind the app's back, as another program would.</summary>
    public void Store(string hex) => data = Hex.Parse(hex);

    /// <summary>Unplugs the converter while idle: reads throw LinkLost, and <see cref="Lost"/> says so.</summary>
    public void Unplug()
    {
        Unplugged = true;
        lost.TrySetResult(new DeviceException(ErrorCode.LinkLost, "sim was unplugged"));
    }

    public Task WriteAsync(ReadOnlyMemory<byte> frame, CancellationToken ct)
    {
        var request = frame.ToArray();
        Written.Add(Hex.Format(request));
        if (!Silent)
        {
            incoming.Enqueue(Reply(request));
        }

        if (Requests.RiskOf(request[3]) == Risk.ConfigWrite)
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

        if (chunk[3] == Command.Z2FilterCode && ++codesRead == UnplugAfterCodes)
        {
            Unplugged = true;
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
            case Command.ReadFilters:
                return Filters is { } f
                    ? Frame.Build(FrameType.Normal, command, [Ok, .. Hex.Parse(f)])
                    : Frame.Build(FrameType.Normal, command, [Refused]);
            case Command.WriteFilters:
                if (FilterWriteStatus == Ok)
                {
                    Filters = request is [_, _, _, _, 0x00, _, _] ? AutoSetsTo ?? Filters : SetSwitches(request);
                }

                var written = Frame.Build(FrameType.Normal, command, [FilterWriteStatus]);
                return GarbleFilterWrites ? Garbled(written) : written;
            case Command.Z2FilterCode:
                return Frame.Build(FrameType.Normal, command, [CardStatus]);
            default:
                return Frame.Build(FrameType.Normal, command, [Refused]);
        }
    }

    /// <summary>The filter block after a TLV write: each tag's switch as sent, and Filter 1 as not Filter 2.</summary>
    private string? SetSwitches(byte[] request)
    {
        if (Filters is not { } f)
        {
            return null;
        }

        var block = Hex.Parse(f);
        var items = request[7..^2];
        for (var i = 0; i + 2 < items.Length; i += 3)
        {
            var (index, mask) = Tags[items[i]];
            block[index] = (byte)(items[i + 2] == 1 ? block[index] | mask : block[index] & ~mask);
        }

        var filter2 = (block[0x10] & 0x40) != 0;
        block[4] = (byte)(filter2 ? block[4] & ~0x10 : block[4] | 0x10);
        return Hex.Format(block);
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
