namespace Gatesmith.App.Readers;

using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// What applying a parameter change did: stopped before sending (at <see cref="ApplyStep.Save"/> or
/// <see cref="ApplyStep.Check"/>, with a <see cref="Problem"/>), sent and answered (an <see cref="Outcome"/> from the
/// write), or sent without a confirmed answer (<see cref="WriteOutcome.Unconfirmed"/>, with a problem).
/// </summary>
public sealed class ParamApply
{
    private ParamApply(
        DeviceInfo device,
        ParamBlock before,
        ApplyStep? stoppedAt,
        WriteOutcome? outcome,
        ParamWriteResult? write,
        Problem? problem,
        bool unrecorded)
    {
        Device = device;
        Before = before;
        StoppedAt = stoppedAt;
        Outcome = outcome;
        Write = write;
        Problem = problem;
        Unrecorded = unrecorded;
    }

    /// <summary>Gets the reader the change was for.</summary>
    public DeviceInfo Device { get; }

    /// <summary>Gets the settings the change started from: the backup holds them, unless it stopped at Save.</summary>
    public ParamBlock Before { get; }

    /// <summary>Gets the step that failed, or null when every step worked.</summary>
    public ApplyStep? StoppedAt { get; }

    /// <summary>Gets how the write ended, or null when nothing was sent.</summary>
    public WriteOutcome? Outcome { get; }

    /// <summary>Gets the write's result, or null when it did not return (nothing sent, or unconfirmed).</summary>
    public ParamWriteResult? Write { get; }

    /// <summary>Gets why it stopped before sending, or why the write is unconfirmed; null otherwise.</summary>
    public Problem? Problem { get; }

    /// <summary>Gets a value indicating whether the change went out but the session record stopped meanwhile.</summary>
    public bool Unrecorded { get; }

    /// <summary>Gets a value indicating whether the change went out, so the reader may hold it.</summary>
    public bool WasSent => Outcome is not null;

    /// <summary>Nothing was sent: the change stopped at <paramref name="at"/> (Save or Check).</summary>
    internal static ParamApply NotSent(DeviceInfo device, ParamBlock before, ApplyStep at, Problem why) =>
        at is ApplyStep.Save or ApplyStep.Check
            ? new(device, before, at, null, null, why, false)
            : throw new ArgumentOutOfRangeException(nameof(at), at, "a change stops before sending at Save or Check");

    /// <summary>The write went out and the reader answered.</summary>
    internal static ParamApply Sent(DeviceInfo device, ParamBlock before, ParamWriteResult write, bool unrecorded)
    {
        ApplyStep? at = write.Outcome switch
        {
            WriteOutcome.Verified => null,
            WriteOutcome.NotVerified => ApplyStep.Confirm,
            _ => ApplyStep.Send,
        };
        return new(device, before, at, write.Outcome, write, null, unrecorded);
    }

    /// <summary>The write went out and no answer confirmed it.</summary>
    internal static ParamApply Unconfirmed(DeviceInfo device, ParamBlock before, Problem why, bool unrecorded) =>
        new(device, before, ApplyStep.Send, WriteOutcome.Unconfirmed, null, why, unrecorded);
}
