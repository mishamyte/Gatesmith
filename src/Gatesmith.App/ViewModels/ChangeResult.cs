namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;

/// <summary>
/// How a change went, as a result card shows it: one sentence, each step of applying it, why it stopped or is
/// unconfirmed, and whether its record is incomplete.
/// </summary>
public sealed class ChangeResult : LocalizedObject
{
    private readonly string headline;
    private readonly Problem? problem;
    private readonly bool unrecorded;
    private readonly Func<bool> technical;

    private ChangeResult(
        string headline,
        ApplyStep? stoppedAt,
        WriteOutcome? outcome,
        Problem? problem,
        bool unrecorded,
        Func<bool> technical)
    {
        this.headline = headline;
        this.problem = problem;
        this.unrecorded = unrecorded;
        this.technical = technical;
        StepState State(ApplyStep s) => s switch
        {
            _ when stoppedAt is null || s < stoppedAt => StepState.Done,
            _ when s == stoppedAt && outcome == WriteOutcome.Unconfirmed => StepState.Unknown,
            _ when s == stoppedAt => StepState.Failed,
            _ => StepState.NotReached,
        };

        Steps = [.. Enum.GetValues<ApplyStep>().Select(s => new StepRow(s, State(s)))];
    }

    /// <summary>What the change did, in one sentence.</summary>
    public string Headline => Localizer.Instance[headline];

    /// <summary>How each step of the change went.</summary>
    public IReadOnlyList<StepRow> Steps { get; }

    /// <summary>Why the change stopped, or why it is unconfirmed.</summary>
    public string? Problem => problem?.Text(technical());

    /// <summary>Says when the session record stopped during the change, so it is not fully recorded.</summary>
    public string? Note => unrecorded ? Localizer.Instance["Result_Unrecorded"] : null;

    /// <summary>
    /// The result of <paramref name="applied"/>. <paramref name="headline"/> is the key of what it did, or null for the
    /// usual sentence for its outcome; <paramref name="readBack"/> says whether the reader was read back after it.
    /// </summary>
    internal static ChangeResult Of<T>(
        ChangeApply<T> applied, bool readBack, Func<bool> technical, string? headline = null)
        where T : class =>
        new(
            headline ?? UsualHeadline(applied.Outcome, readBack),
            applied.StoppedAt,
            applied.Outcome,
            applied.Problem,
            applied.Unrecorded,
            technical);

    /// <summary>Raises every property again: technical details were turned on or off.</summary>
    internal void Refresh() => OnPropertyChanged(string.Empty);

    private static string UsualHeadline(WriteOutcome? outcome, bool readBack) => outcome switch
    {
        null => "Result_NotSent",
        WriteOutcome.NotVerified when !readBack => "Result_NotReadBack",
        WriteOutcome.Verified or WriteOutcome.Applied => "Result_Verified",
        WriteOutcome.NotVerified => "Result_NotVerified",
        WriteOutcome.Refused => "Result_Refused",
        WriteOutcome.RefusedButChanged => "Result_RefusedButChanged",
        WriteOutcome.RefusedUnchecked => "Result_RefusedUnchecked",
        _ => "Result_Unconfirmed",
    };
}
