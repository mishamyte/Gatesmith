namespace Gatesmith.App.ViewModels;

/// <summary>
/// Where a step of a change or an update is: running, or how it ended. The default, <see cref="NotReached"/>, makes no
/// claim.
/// </summary>
public enum StepState
{
    /// <summary>
    /// Not reached: an update has not got there, or did not, or an earlier step went wrong or had no answer, so this
    /// one did not run or tells nothing.
    /// </summary>
    NotReached,

    /// <summary>It finished.</summary>
    Done,

    /// <summary>
    /// It went wrong: before the send, the change stopped there; at the send, the reader refused it; at the read-back,
    /// the reader holds something else or could not be read. For an update: the stage where it ended unfinished,
    /// stopped too, or the read after a finished update when that failed.
    /// </summary>
    Failed,

    /// <summary>The change was sent but no answer said whether the reader stored it.</summary>
    Unknown,

    /// <summary>It runs now: an update's stage (a change's steps show only once it ended).</summary>
    Active,
}
