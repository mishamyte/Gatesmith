namespace Gatesmith.App.ViewModels;

/// <summary>Where a step of a change or an update is: running, or how it ended.</summary>
public enum StepState
{
    /// <summary>It runs now.</summary>
    Active,

    /// <summary>It finished.</summary>
    Done,

    /// <summary>
    /// It went wrong: before the send, the change stopped there; at the send, the reader refused it; at the read-back,
    /// the reader holds something else or could not be read.
    /// </summary>
    Failed,

    /// <summary>The change was sent but no answer said whether the reader stored it.</summary>
    Unknown,

    /// <summary>An earlier step went wrong or had no answer, so this one did not run or tells nothing.</summary>
    NotReached,
}
