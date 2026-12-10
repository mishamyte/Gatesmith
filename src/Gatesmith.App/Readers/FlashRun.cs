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
    private FlashRun(DeviceInfo device, FlashEnd? end, Problem? problem, DeviceInfo? after)
    {
        Device = device;
        End = end;
        Problem = problem;
        After = after;
    }

    /// <summary>Gets the reader the update was for, as read before it.</summary>
    public DeviceInfo Device { get; }

    /// <summary>Gets how the update ended, or null when it was refused and nothing was sent.</summary>
    public FlashEnd? End { get; }

    /// <summary>Gets why it was refused or failed; null otherwise.</summary>
    public Problem? Problem { get; }

    /// <summary>Gets the reader as read after a finished update, or null when that read failed or none ran.</summary>
    public DeviceInfo? After { get; }

    /// <summary>Refused before anything was sent, as <paramref name="why"/> says.</summary>
    public static FlashRun Refused(DeviceInfo device, Problem why) => new(device, null, why, null);

    /// <summary>Did not finish: stopped or failed, as <paramref name="problem"/> says.</summary>
    public static FlashRun Unfinished(DeviceInfo device, FlashEnd end, Problem? problem) =>
        new(device, end, problem, null);

    /// <summary>Finished; <paramref name="after"/>: the read after it, or null when that failed.</summary>
    public static FlashRun Done(DeviceInfo device, DeviceInfo? after) => new(device, FlashEnd.Done, null, after);
}
