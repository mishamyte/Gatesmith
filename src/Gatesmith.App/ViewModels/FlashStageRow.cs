namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.Device;

/// <summary>One stage of a firmware update; the page holds where the update is, and the row asks it.</summary>
public sealed class FlashStageRow(FirmwarePageViewModel owner, FlashStage stage) : LocalizedObject
{
    public FlashStage Stage => stage;

    public string Label => Localizer.Instance[stage switch
    {
        FlashStage.EnterUpdateMode => "Firmware_StageEnter",
        FlashStage.Send => "Firmware_StageSend",
        FlashStage.Restart => "Firmware_StageRestart",
        _ => "Firmware_StageReadAgain",
    }];

    public bool IsDone => owner.StageOf(stage) == StepState.Done;

    /// <summary>The update is at this stage now.</summary>
    public bool IsActive => owner.StageOf(stage) is null;

    /// <summary>The update ended here without finishing.</summary>
    public bool IsFailed => owner.StageOf(stage) == StepState.Failed;

    public bool IsNotReached => owner.StageOf(stage) == StepState.NotReached;

    public void Refresh() => OnPropertyChanged(string.Empty);
}
