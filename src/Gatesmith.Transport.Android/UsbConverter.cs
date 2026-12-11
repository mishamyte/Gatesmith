namespace Gatesmith.Transport.Android;

/// <summary>An FTDI converter plugged into the Android device.</summary>
/// <param name="Name">"USB 001/004": the bus and device number, new each time it is plugged in.</param>
/// <param name="ProductId">The converter's USB product ID: 0x1237 for a Z-397 Guard.</param>
public sealed record UsbConverter(string Name, int ProductId);
