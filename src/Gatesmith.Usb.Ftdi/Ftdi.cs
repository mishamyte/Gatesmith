namespace Gatesmith.Usb.Ftdi;

/// <summary>
/// The FTDI vendor protocol, as libftdi and Linux's ftdi_sio drive it: requests, the baud divisor, and the status
/// bytes at the start of each bulk-in packet. Single-port chips (FT232R, FT232BM, FT230X, FT232H) only; their port
/// index is 0.
/// </summary>
public static class Ftdi
{
    /// <summary>
    /// SIO_RESET: value 0 resets the chip; <see cref="PurgeHostToChip"/> and <see cref="PurgeChipToHost"/> purge a
    /// buffer.
    /// </summary>
    public const byte Reset = 0x00;

    /// <summary>SIO_SET_MODEM_CTRL: the high byte masks DTR (0x01) and RTS (0x02), the low byte sets them.</summary>
    public const byte SetModemControl = 0x01;

    /// <summary>SIO_SET_FLOW_CTRL: the index's high byte picks the flow control, 0 for none.</summary>
    public const byte SetFlowControl = 0x02;

    /// <summary>SIO_SET_BAUD_RATE: value and index carry <see cref="Divisor"/>.</summary>
    public const byte SetBaudRate = 0x03;

    /// <summary>SIO_SET_DATA: data bits in the low byte, parity in bits 8–10, stop bits in 11–12.</summary>
    public const byte SetData = 0x04;

    /// <summary>SIO_POLL_MODEM_STATUS: 2 status bytes back, for any chip that is still there.</summary>
    public const byte PollModemStatus = 0x05;

    /// <summary>
    /// The value of <see cref="Reset"/> that purges the bytes the host wrote and the chip has not sent on yet
    /// (libftdi 1.5's SIO_TCOFLUSH; older libftdi and Linux call it "purge RX").
    /// </summary>
    public const ushort PurgeHostToChip = 1;

    /// <summary>
    /// The value of <see cref="Reset"/> that purges the bytes the chip received and the host has not read yet
    /// (SIO_TCIFLUSH; "purge TX" in older names).
    /// </summary>
    public const ushort PurgeChipToHost = 2;

    /// <summary>The value of <see cref="SetData"/> for 8 data bits, no parity, 1 stop bit.</summary>
    public const ushort EightNoneOne = 0x0008;

    /// <summary>The value of <see cref="SetModemControl"/> that sets DTR and RTS both off.</summary>
    public const ushort DtrRtsOff = 0x0300;

    /// <summary>The status bytes at the start of each bulk-in packet, and the size of a status poll's answer.</summary>
    public const int StatusBytes = 2;

    /// <summary>Eighths of the divisor as the chip codes them in bits 14–16 (libftdi's frac_code).</summary>
    private static readonly int[] Eighths = [0, 3, 2, 4, 1, 5, 6, 7];

    /// <summary>
    /// The value and index of <see cref="SetBaudRate"/> for <paramref name="baud"/>, on the 3 MHz clock (libftdi's
    /// ftdi_to_clkbits): 9600 is 0x4138, 115200 is 0x001A. The index holds bit 16 as an FT232R, FT232BM or FT230X
    /// wants it; an FT232H wants it in the index's high byte, which differs only where bit 16 is set (not at 9600).
    /// </summary>
    public static (ushort Value, ushort Index) Divisor(int baud)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(baud);
        const int Clock = 3_000_000;
        int encoded;
        if (baud >= Clock)
        {
            encoded = 0;
        }
        else if (baud >= Clock * 2 / 3)
        {
            encoded = 1;
        }
        else if (baud >= Clock / 2)
        {
            encoded = 2;
        }
        else
        {
            // Sixteenths of the divisor, rounded to eighths.
            var sixteenths = Clock * 16L / baud;
            var eighths = (int)Math.Min((sixteenths + 1) / 2, 0x1FFFF);
            encoded = (eighths >> 3) | (Eighths[eighths & 7] << 14);
        }

        return ((ushort)(encoded & 0xFFFF), (ushort)(encoded >> 16));
    }

    /// <summary>
    /// Copies the data of one bulk-in transfer into <paramref name="target"/>, dropping the status bytes at the start
    /// of each packet of <paramref name="packetSize"/> bytes. A packet of status alone carries no data. A target as
    /// long as the transfer always holds the data.
    /// </summary>
    /// <returns>The data bytes copied.</returns>
    public static int Payload(ReadOnlySpan<byte> transfer, int packetSize, Span<byte> target)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(packetSize, StatusBytes);
        var copied = 0;
        for (var start = 0; start < transfer.Length; start += packetSize)
        {
            var packet = transfer.Slice(start, Math.Min(packetSize, transfer.Length - start));
            if (packet.Length > StatusBytes)
            {
                packet[StatusBytes..].CopyTo(target[copied..]);
                copied += packet.Length - StatusBytes;
            }
        }

        return copied;
    }
}
