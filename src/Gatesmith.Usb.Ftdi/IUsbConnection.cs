namespace Gatesmith.Usb.Ftdi;

/// <summary>
/// An open USB connection to a single-port FTDI chip, its interface claimed: what <see cref="FtdiLink"/> needs from a
/// platform's USB stack (Android's UsbDeviceConnection, or a test fake). Calls block for at most their timeout; a
/// negative result means the transfer failed or timed out, as Android reports both. Two threads call it at once: the
/// link's reader thread (bulk-in, status polls) and a writer (bulk-out); <see cref="IDisposable.Dispose"/> comes once
/// the reader thread stopped, or had a second to.
/// </summary>
public interface IUsbConnection : IDisposable
{
    /// <summary>The device's name on this platform, shown to the user and in logs.</summary>
    string Name { get; }

    /// <summary>
    /// The bulk-in endpoint's packet size (64 at full speed): the chip starts every packet with 2 status bytes.
    /// </summary>
    int PacketSize { get; }

    /// <summary>A vendor request to the device (bmRequestType 0x40) with no data.</summary>
    /// <returns>0 or more when the device took it; negative when it failed.</returns>
    int ControlOut(byte request, ushort value, ushort index, int timeoutMs);

    /// <summary>A vendor request from the device (bmRequestType 0xC0) into <paramref name="buffer"/>.</summary>
    /// <returns>The bytes the device gave; negative when it failed.</returns>
    int ControlIn(byte request, ushort value, ushort index, byte[] buffer, int timeoutMs);

    /// <summary>Reads one bulk-in transfer into <paramref name="buffer"/>: packets, each with its status.</summary>
    /// <returns>The bytes read; negative when nothing came in time or the device failed.</returns>
    int BulkIn(byte[] buffer, int timeoutMs);

    /// <summary>Writes bytes to the bulk-out endpoint.</summary>
    /// <returns>The bytes the device took; negative when it failed.</returns>
    int BulkOut(byte[] buffer, int offset, int length, int timeoutMs);
}
