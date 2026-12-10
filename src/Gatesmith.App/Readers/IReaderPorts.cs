namespace Gatesmith.App.Readers;

using Gatesmith.Device;

/// <summary>The ports a platform can reach readers on. Each head provides it; tests use a fake.</summary>
public interface IReaderPorts
{
    /// <summary>
    /// The ports a reader converter may be on, and only those: frames sent to another device can confuse it.
    /// </summary>
    /// <exception cref="DeviceException">The ports could not be listed.</exception>
    IReadOnlyList<ReaderPort> List();

    /// <summary>Opens a link to the reader on <paramref name="port"/>.</summary>
    /// <exception cref="DeviceException">The port is busy, gone, or could not be opened.</exception>
    Task<ILink> OpenAsync(ReaderPort port, CancellationToken ct);
}
