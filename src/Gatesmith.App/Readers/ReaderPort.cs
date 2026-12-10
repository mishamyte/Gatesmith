namespace Gatesmith.App.Readers;

/// <summary>A port a reader's converter may be on.</summary>
/// <param name="Name">COM11, /dev/ttyUSB0.</param>
/// <param name="IsZ397">The converter is an Iron Logic Z-397 Guard (USB 0403:1237).</param>
/// <param name="UsbId">USB VID:PID for technical details, or an empty string.</param>
public sealed record ReaderPort(string Name, bool IsZ397, string UsbId);
