namespace Gatesmith.App.Readers;

using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// What applying a change did: stopped before sending (at <see cref="ApplyStep.Save"/> or
/// <see cref="ApplyStep.Check"/>, with a <see cref="Problem"/>), sent and answered (an <see cref="Outcome"/> from the
/// write), or sent without a confirmed answer (<see cref="WriteOutcome.Unconfirmed"/>, with a problem).
/// </summary>
/// <typeparam name="TWrite">
/// What the write returns: <see cref="ParamWriteResult"/>, <see cref="FilterWriteResult"/>,
/// <see cref="AutoSetResult"/> or <see cref="ParametersCardResult"/>.
/// </typeparam>
public sealed class ChangeApply<TWrite>
    where TWrite : class
{
    private ChangeApply(
        DeviceInfo device,
        ParamBlock? before,
        ApplyStep? stoppedAt,
        WriteOutcome? outcome,
        TWrite? write,
        Problem? problem,
        bool readBack,
        bool unrecorded)
    {
        Device = device;
        Before = before;
        StoppedAt = stoppedAt;
        Outcome = outcome;
        Write = write;
        Problem = problem;
        ReadBack = readBack;
        Unrecorded = unrecorded;
    }

    /// <summary>Gets the reader the change was for.</summary>
    public DeviceInfo Device { get; }

    /// <summary>
    /// Gets the settings (2A) the change started from, for a filter change too: the backup holds them once Save is
    /// done. Null for a parameters card: a Z-2 has no settings to read or back up.
    /// </summary>
    public ParamBlock? Before { get; }

    /// <summary>Gets the step that failed, or null when every step worked.</summary>
    public ApplyStep? StoppedAt { get; }

    /// <summary>Gets how the write ended, or null when nothing was sent.</summary>
    public WriteOutcome? Outcome { get; }

    /// <summary>Gets the write's result, or null when it did not return (nothing sent, or unconfirmed).</summary>
    public TWrite? Write { get; }

    /// <summary>Gets why it stopped before sending, or why the write is unconfirmed; null otherwise.</summary>
    public Problem? Problem { get; }

    /// <summary>Gets a value indicating whether the reader was read back after the write.</summary>
    public bool ReadBack { get; }

    /// <summary>
    /// Gets a value indicating whether the change went out but the session record or its log stopped meanwhile: the
    /// record of it is incomplete, and no later write goes out on this connection.
    /// </summary>
    public bool Unrecorded { get; }

    /// <summary>Gets a value indicating whether the change went out, so the reader may hold it.</summary>
    public bool WasSent => Outcome is not null;

    /// <summary>Nothing was sent: the change stopped at <paramref name="at"/> (Save or Check).</summary>
    internal static ChangeApply<TWrite> NotSent(DeviceInfo device, ParamBlock? before, ApplyStep at, Problem why) =>
        at is ApplyStep.Save or ApplyStep.Check
            ? new(device, before, at, null, null, why, false, false)
            : throw new ArgumentOutOfRangeException(nameof(at), at, "a change stops before sending at Save or Check");

    /// <summary>
    /// The write went out and the reader answered: a check that failed stops at Confirm, a refusal at Send. Automatic
    /// filter setup and a parameters card have nothing to check, so <see cref="WriteOutcome.Applied"/> finishes every
    /// step.
    /// </summary>
    internal static ChangeApply<TWrite> Sent(
        DeviceInfo device, ParamBlock? before, TWrite write, WriteOutcome outcome, bool readBack, bool unrecorded)
    {
        ApplyStep? at = outcome switch
        {
            WriteOutcome.Verified or WriteOutcome.Applied => null,
            WriteOutcome.NotVerified => ApplyStep.Confirm,
            _ => ApplyStep.Send,
        };
        return new(device, before, at, outcome, write, null, readBack, unrecorded);
    }

    /// <summary>The write went out and no answer confirmed it.</summary>
    internal static ChangeApply<TWrite> Unconfirmed(
        DeviceInfo device, ParamBlock? before, Problem why, bool unrecorded) =>
        new(device, before, ApplyStep.Send, WriteOutcome.Unconfirmed, null, why, false, unrecorded);
}
