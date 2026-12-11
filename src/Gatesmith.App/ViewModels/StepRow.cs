namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.App.Readers;

/// <summary>One step of applying a change, and how it ended.</summary>
public sealed class StepRow(ApplyStep step, StepState state) : LocalizedObject
{
    public StepState State { get; } = state;

    public bool IsDone => State == StepState.Done;

    public bool IsFailed => State == StepState.Failed;

    /// <summary>The change was sent and no answer said whether the reader stored it.</summary>
    public bool IsUnknown => State == StepState.Unknown;

    public bool IsNotReached => State == StepState.NotReached;

    public string Label => Localizer.Instance[step switch
    {
        ApplyStep.Save => "Step_Save",
        ApplyStep.Check => "Step_Check",
        ApplyStep.Send => "Step_Send",
        _ => "Step_Confirm",
    }];

    public string StateText => Localizer.Instance[State switch
    {
        StepState.Done => "StepState_Done",
        StepState.Failed => "StepState_Failed",
        StepState.Unknown => "StepState_Unknown",
        _ => "StepState_NotReached",
    }];
}
