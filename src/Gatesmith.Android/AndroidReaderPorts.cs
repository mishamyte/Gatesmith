namespace Gatesmith.Android;

using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Transport.Android;

/// <summary>Readers on Android: FTDI converters on the USB host. Other devices are never offered.</summary>
internal sealed class AndroidReaderPorts(UsbConverters converters) : IReaderPorts
{
    /// <exception cref="DeviceException">Android would not list its USB devices.</exception>
    public IReadOnlyList<ReaderPort> List()
    {
        try
        {
            return
            [
                .. converters.List().Select(c => new ReaderPort(
                    c.Name,
                    ReaderPort.KindOf(UsbConverters.FtdiVendor, c.ProductId),
                    $"{UsbConverters.FtdiVendor:X4}:{c.ProductId:X4}")),
            ];
        }
        catch (Java.Lang.Exception e)
        {
            throw new DeviceException(ErrorCode.PortError, $"cannot list the USB devices: {e.Message}", e);
        }
    }

    public Task<ILink> OpenAsync(ReaderPort port, CancellationToken ct) => converters.OpenAsync(port.Name, ct);
}
