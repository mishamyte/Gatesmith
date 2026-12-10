namespace Gatesmith.Cli.Tests;

using Gatesmith.Protocol;

/// <summary>Readers as their 28 reply data describes them.</summary>
internal static class Devices
{
    /// <summary>Gets a Matrix-III NFC 1.0.1: full write path, lock and open time offered, no Z5000.</summary>
    public static DeviceInfo Matrix3Nfc { get; } = Decode("01 00 01 0F");

    /// <summary>Gets a Matrix-II MF-I 0.0.15: full write path, Z5000 and Wiegand-no-parity offered, no lock.</summary>
    public static DeviceInfo Matrix2 { get; } = Decode("0F 00 00 01");

    /// <summary>Gets a Matrix-VI EH: short write path, no interface choice.</summary>
    public static DeviceInfo Matrix6Eh { get; } = Decode("05 00 01 07");

    public static ParamBlock Block(string hex) => new(Hex.Parse(hex));

    private static DeviceInfo Decode(string hex) =>
        DeviceInfoModule.TryDecode(Hex.Parse(hex))?.Value ?? throw new ArgumentException($"not a 28 reply: {hex}");
}
