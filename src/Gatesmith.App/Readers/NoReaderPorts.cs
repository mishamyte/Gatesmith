namespace Gatesmith.App.Readers;

using Gatesmith.Device;

/// <summary>
/// No converter ports: for the XAML previewer and a head that cannot reach a reader yet. The list is empty, and opening
/// a port fails with <see cref="ErrorCode.PortError"/>.
/// </summary>
public sealed class NoReaderPorts : IReaderPorts
{
    public IReadOnlyList<ReaderPort> List() => [];

    public Task<ILink> OpenAsync(ReaderPort port, CancellationToken ct) =>
        throw new DeviceException(ErrorCode.PortError, "this platform cannot open reader ports");
}
