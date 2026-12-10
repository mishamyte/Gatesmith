namespace Gatesmith.App.ViewModels;

/// <summary>How a step of applying a change ended.</summary>
public enum StepState
{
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
