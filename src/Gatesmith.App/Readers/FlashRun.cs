namespace Gatesmith.App.Readers;

using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// How installing firmware on a reader went: refused before anything was sent (no <see cref="End"/>, with a
/// <see cref="Problem"/>), or how the update ended.
/// </summary>
public sealed class FlashRun
{
    private FlashRun(DeviceInfo device, FlashEnd? end, Problem? problem, bool mayWait, DeviceInfo? after)
    {
        Device = device;
        End = end;
        Problem = problem;
        MayWait = mayWait;
        After = after;
    }

    /// <summary>Gets the reader the update was for, as read before it.</summary>
    public DeviceInfo Device { get; }

    /// <summary>Gets how the update ended, or null when it was refused and nothing was sent.</summary>
    public FlashEnd? End { get; }

    /// <summary>Gets why it was refused or failed; null otherwise.</summary>
    public Problem? Problem { get; }

    /// <summary>
    /// Gets a value indicating whether the reader may wait in update mode after an update that did not finish: the
    /// flasher reported a stage (one that reported none sent nothing), or the reader waited there already.
    /// </summary>
    public bool MayWait { get; }

    /// <summary>Gets the reader as read after a finished update, or null when that read failed or none ran.</summary>
    public DeviceInfo? After { get; }

    /// <summary>Gets the reader as it was last known by this run: read after the update, or before it.</summary>
    public DeviceInfo Reader => After ?? Device;

    /// <summary>Refused before anything was sent, as <paramref name="why"/> says.</summary>
    public static FlashRun Refused(DeviceInfo device, Problem why) => new(device, null, why, false, null);

    /// <summary>Ended as <paramref name="end"/>; <paramref name="after"/>: the read after a finished update.</summary>
    public static FlashRun Ended(
        DeviceInfo device, FlashEnd end, Problem? problem, bool mayWait, DeviceInfo? after = null) =>
        new(device, end, problem, mayWait, after);
}
