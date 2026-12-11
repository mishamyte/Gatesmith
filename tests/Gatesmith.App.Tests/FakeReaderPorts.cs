namespace Gatesmith.App.Tests;

using Gatesmith.App.Readers;
using Gatesmith.Device;

/// <summary>Ports the test lists; opening one gives the test's reader, or the test's failure.</summary>
public sealed class FakeReaderPorts(params ReaderPort[] ports) : IReaderPorts
{
    public static ReaderPort Z397 { get; } = new("COM11", true, "0403:1237");

    public static ReaderPort Other { get; } = new("COM7", false, "0403:6001");

    public List<ReaderPort> Ports { get; } = [.. ports];

    public SimReader Reader { get; set; } = new();

    /// <summary>Gets or sets what opening a port throws instead of giving <see cref="Reader"/>.</summary>
    public DeviceException? OpenFailure { get; set; }

    /// <summary>Gets the ports another program holds: opening one of them throws PortBusy.</summary>
    public HashSet<string> Held { get; } = [];

    /// <summary>Gets or sets what listing the ports throws instead.</summary>
    public DeviceException? ListFailure { get; set; }

    public List<string> Opened { get; } = [];

    public IReadOnlyList<ReaderPort> List() => ListFailure is { } e ? throw e : [.. Ports];

    public Task<ILink> OpenAsync(ReaderPort port, CancellationToken ct)
    {
        Opened.Add(port.Name);
        if (Held.Contains(port.Name))
        {
            return Task.FromException<ILink>(new DeviceException(ErrorCode.PortBusy, $"{port.Name} is in use"));
        }

        return OpenFailure is { } e ? Task.FromException<ILink>(e) : Task.FromResult<ILink>(Reader);
    }
}
