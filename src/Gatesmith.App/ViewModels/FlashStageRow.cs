namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.Device;

/// <summary>One stage of a firmware update; the page holds where the update is, and the row asks it.</summary>
public sealed class FlashStageRow(FirmwarePageViewModel owner, FlashStage stage) : LocalizedObject
{
    public string Label => Localizer.Instance[stage switch
    {
        FlashStage.EnterUpdateMode => "Firmware_StageEnter",
        FlashStage.Send => "Firmware_StageSend",
        FlashStage.Restart => "Firmware_StageRestart",
        _ => "Firmware_StageReadAgain",
    }];

    /// <summary>Where the update is: Active at this stage now, Failed when it ended here without finishing.</summary>
    public StepState State => owner.StageOf(stage);

    public void Refresh() => OnPropertyChanged(string.Empty);
}
