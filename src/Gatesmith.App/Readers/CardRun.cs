namespace Gatesmith.App.Readers;

using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// What sending a parameters card's codes to a Z-2 did (B §5.5): stopped before sending (with a
/// <see cref="Problem"/>), sent and answered (<see cref="Write"/>), or sent without a confirmed answer
/// (<see cref="WriteOutcome.Unconfirmed"/>, with a problem). Nothing is backed up or read back: the Z-2 holds nothing
/// of the card, and the reader that takes it shows the switches.
/// </summary>
/// <param name="Device">The Z-2 the codes were for.</param>
/// <param name="Write">The codes' result, or null when they were not sent or no answer confirmed them.</param>
/// <param name="Outcome">How it ended, or null when nothing was sent.</param>
/// <param name="Problem">Why nothing was sent, or why the send is unconfirmed; null otherwise.</param>
/// <param name="Unrecorded">The codes went out but the session record stopped meanwhile.</param>
public sealed record CardRun(
    DeviceInfo Device, ParametersCardResult? Write, WriteOutcome? Outcome, Problem? Problem, bool Unrecorded)
{
    /// <summary>Gets a value indicating whether a code went out, so the Z-2 may wait for a card.</summary>
    public bool WasSent => Outcome is not null;
}
