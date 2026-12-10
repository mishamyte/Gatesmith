namespace Gatesmith.App.ViewModels;

/// <summary>How a step of applying a change ended.</summary>
public enum StepState
{
    /// <summary>It finished.</summary>
    Done,

    /// <summary>It stopped the change.</summary>
    Failed,

    /// <summary>The change was sent but no answer said whether the reader stored it.</summary>
    Unknown,

    /// <summary>An earlier step stopped the change.</summary>
    NotReached,
}
