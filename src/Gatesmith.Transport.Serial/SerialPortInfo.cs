namespace Gatesmith.Transport.Serial;

/// <summary>A serial port, with its USB identity where the OS tells us.</summary>
/// <param name="Name">COM11, /dev/ttyUSB0.</param>
/// <param name="VendorId">USB VID, or null when unknown.</param>
/// <param name="ProductId">USB PID, or null when unknown.</param>
public sealed record SerialPortInfo(string Name, int? VendorId, int? ProductId)
{
    /// <summary>Gets a short label for the USB device.</summary>
    public string Description => (VendorId, ProductId) switch
    {
        (0x0403, 0x1237) => "Iron Logic Z-397 Guard",
        (0x0403, _) => "FTDI USB serial",
        (null, _) => "unknown",
        _ => "not an FTDI converter",
    };

    /// <summary>Gets a value indicating whether a reader converter may sit here (FTDI vendor ID).</summary>
    public bool IsCandidate => VendorId == 0x0403;

    /// <summary>Gets VID:PID as hex, or an empty string.</summary>
    public string UsbId => VendorId is { } v && ProductId is { } p ? $"{v:X4}:{p:X4}" : string.Empty;
}
