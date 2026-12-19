namespace Gatesmith.App.Readers;

/// <summary>A port a reader's converter may be on.</summary>
/// <param name="Name">COM11, /dev/ttyUSB0.</param>
/// <param name="Kind">What is on it: a Z-397, a Z-2 USB reader, or another converter.</param>
/// <param name="UsbId">USB VID:PID for technical details, or an empty string.</param>
public sealed record ReaderPort(string Name, PortKind Kind, string UsbId)
{
    /// <summary>A Z-397 or a Z-2 USB reader: <see cref="AutoConnect"/> connects to the only one.</summary>
    public bool IsIronLogic => Kind != PortKind.Other;

    /// <summary>What a USB vendor and product ID say is on the port.</summary>
    public static PortKind KindOf(int? vendorId, int? productId) => (vendorId, productId) switch
    {
        (0x0403, 0x1237) => PortKind.Z397,
        (0x0403, 0x1234) => PortKind.Z2Usb,
        _ => PortKind.Other,
    };
}
