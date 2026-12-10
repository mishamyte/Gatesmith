namespace Gatesmith.App.Readers;

using Gatesmith.App.ViewModels;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>What applying a parameter change did.</summary>
/// <param name="Before">The settings the change was based on: the backup holds them.</param>
/// <param name="StoppedAt">The step that did not finish, or null when the change was verified.</param>
/// <param name="Outcome">How the write ended, or null when nothing was sent.</param>
/// <param name="Write">The write's result, or null when it did not return (nothing sent, or unconfirmed).</param>
/// <param name="Problem">Why it stopped before sending, or why the write is unconfirmed; null otherwise.</param>
public sealed record ParamApply(
    ParamBlock Before, ApplyStep? StoppedAt, WriteOutcome? Outcome, ParamWriteResult? Write, Problem? Problem);
