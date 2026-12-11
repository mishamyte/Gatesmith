namespace Gatesmith.App.Tests;

using Gatesmith.App.ViewModels;
using Gatesmith.Protocol;

public sealed class ParamTextsTests
{
    /// <summary>
    /// A switch is a setting that takes off and on, and only such a setting: one added to the settings later fails
    /// here instead of showing as a switch.
    /// </summary>
    [Fact]
    public void A_switch_is_a_setting_that_takes_0_and_1()
    {
        var device = DeviceInfo.TryDecode(Hex.Parse(SimReader.Nfc))!;

        foreach (var field in Enum.GetValues<ParamField>())
        {
            Assert.True(
                ParamEdits.Choices(device, field) is [0, 1] == ParamTexts.IsSwitch(field),
                $"{field}: choices {string.Join(", ", ParamEdits.Choices(device, field))}");
        }
    }
}
