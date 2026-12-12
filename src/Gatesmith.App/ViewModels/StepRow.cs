namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.App.Readers;

/// <summary>One step of applying a change, and how it ended.</summary>
public sealed class StepRow(ApplyStep step, StepState state) : LocalizedObject
{
    public StepState State { get; } = state;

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
        StepState.Active => "StepState_Active",
        _ => "StepState_NotReached",
    }];
}
