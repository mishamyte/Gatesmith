namespace Gatesmith.App.Readers;

using Gatesmith.Device;

/// <summary>
/// Passes each report on at once, on the flasher's thread, so the last is known when the flasher returns (a
/// <see cref="Progress{T}"/> posts it later).
/// </summary>
internal sealed class Relay(Action<FlashProgress> report) : IProgress<FlashProgress>
{
    public void Report(FlashProgress value) => report(value);
}
