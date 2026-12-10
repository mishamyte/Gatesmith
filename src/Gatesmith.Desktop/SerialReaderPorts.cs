namespace Gatesmith.Desktop;

using System.ComponentModel;
using System.Security;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Transport.Serial;

/// <summary>Readers on the desktop: FTDI converters on serial ports. Other ports are never offered.</summary>
internal sealed class SerialReaderPorts : IReaderPorts
{
    /// <exception cref="DeviceException">The system would not list its ports (registry or sysfs).</exception>
    public IReadOnlyList<ReaderPort> List()
    {
        try
        {
            return
            [
                .. SerialPorts.List()
                    .Where(p => p.IsCandidate)
                    .Select(p => new ReaderPort(p.Name, p is { VendorId: 0x0403, ProductId: 0x1237 }, p.UsbId)),
            ];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException
            or Win32Exception)
        {
            throw new DeviceException(ErrorCode.PortError, $"cannot list the serial ports: {e.Message}", e);
        }
    }

    /// <summary>Opens the port off the UI thread: opening can take a moment.</summary>
    public async Task<ILink> OpenAsync(ReaderPort port, CancellationToken ct) =>
        await Task.Run(() => SerialLink.Open(port.Name), ct);
}
