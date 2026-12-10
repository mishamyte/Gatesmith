namespace Gatesmith.App.Readers;

using Gatesmith.App.ViewModels;
using Gatesmith.Device;

/// <summary>How installing firmware went: refused before anything was sent, or how the update ended.</summary>
/// <param name="End">How the update ended, or null when it was refused and nothing was sent.</param>
/// <param name="Problem">Why it was refused or failed; null otherwise.</param>
public sealed record FlashRun(FlashEnd? End, Problem? Problem)
{
    public FlashEnd? End { get; } = End;

    public Problem? Problem { get; } = Problem;
}
