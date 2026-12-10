namespace Gatesmith.Desktop;

using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Transport.Serial;

/// <summary>Readers on the desktop: FTDI converters on serial ports. Other ports are never offered.</summary>
internal sealed class SerialReaderPorts : IReaderPorts
{
    public IReadOnlyList<ReaderPort> List() =>
    [
        .. SerialPorts.List()
            .Where(p => p.IsCandidate)
            .Select(p => new ReaderPort(p.Name, p is { VendorId: 0x0403, ProductId: 0x1237 }, p.UsbId)),
    ];

    /// <summary>Opens the port off the UI thread: opening can take a moment.</summary>
    public async Task<ILink> OpenAsync(ReaderPort port, CancellationToken ct) =>
        await Task.Run(() => SerialLink.Open(port.Name), ct);
}
