namespace Gatesmith.App.Readers;

using Gatesmith.Device;

/// <summary>A platform with no way to reach a reader (the XAML previewer, a head that has none yet).</summary>
public sealed class NoReaderPorts : IReaderPorts
{
    public IReadOnlyList<ReaderPort> List() => [];

    public Task<ILink> OpenAsync(ReaderPort port, CancellationToken ct) =>
        throw new DeviceException(ErrorCode.PortError, "this platform cannot open reader ports");
}
