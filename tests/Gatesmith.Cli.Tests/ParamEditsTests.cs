namespace Gatesmith.Cli.Tests;

using Gatesmith.Protocol;

/// <summary>Parameter edits: only what the original offers for the model, and restore through the same checks.</summary>
public class ParamEditsTests
{
    private static readonly ParamBlock Nfc = Devices.Block("01 00 00 00 00 0A 00 00 00");

    [Fact]
    public void Offered_fields_are_set()
    {
        var b = Apply(
            Devices.Matrix3Nfc,
            Nfc,
            new ParamEdit("--protocol", "2"),
            new ParamEdit("--lock", "on"),
            new ParamEdit("--interface", "wiegand"),
            new ParamEdit("--open-time", "1500"));

        Assert.Equal(2, b.Protocol);
        Assert.True(b.Lock);
        Assert.Equal(3, b.Interface);
        Assert.Equal(15, b.OpenTime100ms);
    }

    [Theory]
    [InlineData("--z5000", "on")]
    [InlineData("--wiegand-no-parity", "on")]
    [InlineData("--hid-analysis", "on")]
    public void A_field_the_model_does_not_offer_is_refused(string option, string value)
    {
        var e = Assert.Throws<ArgumentException>(() => Apply(Devices.Matrix3Nfc, Nfc, new ParamEdit(option, value)));
        Assert.Contains("does not offer", e.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--protocol", "6")]
    [InlineData("--protocol", "-1")]
    [InlineData("--open-time", "150")]
    [InlineData("--open-time", "6553600")]
    [InlineData("--lock", "maybe")]
    [InlineData("--interface", "uart")]
    [InlineData("--interface", "avto")]
    public void Values_out_of_range_are_refused(string option, string value)
    {
        Assert.Throws<ArgumentException>(() => Apply(Devices.Matrix3Nfc, Nfc, new ParamEdit(option, value)));
    }

    [Fact]
    public void Matrix6EH_has_no_interface_choice()
    {
        var b = Devices.Block("01 00 00 00 A6");
        Assert.Throws<ArgumentException>(() => Apply(Devices.Matrix6Eh, b, new ParamEdit("--interface", "auto")));
    }

    [Fact]
    public void Between_gives_the_edits_that_turn_one_block_into_the_other()
    {
        var target = Nfc.WithProtocol(4).WithLock(true).WithLockPolarity(true).WithOpenTime100ms(30).WithCodeType(2);

        var edits = ParamEdits.Between(Nfc, target).ToList();
        var restored = Apply(Devices.Matrix3Nfc, Nfc, [.. edits]);

        Assert.Equal(5, edits.Count);
        Assert.Contains(new ParamEdit("--open-time", "3000"), edits);
        Assert.Empty(ParamWrite.Differences(restored, target));
    }

    [Fact]
    public void Between_identical_blocks_is_empty()
    {
        Assert.Empty(ParamEdits.Between(Nfc, Nfc));
    }

    [Fact]
    public void A_backup_with_a_field_the_model_does_not_offer_is_refused()
    {
        var target = Nfc.WithBcc7Uid(true);
        var edits = ParamEdits.Between(Nfc, target).ToArray();

        Assert.Throws<ArgumentException>(() => Apply(Devices.Matrix3Nfc, Nfc, edits));
    }

    [Fact]
    public void Fields_no_option_sets_are_left_to_the_not_restored_report()
    {
        var target = Devices.Block("02 00 00 00 00 0A 00 00 00");

        Assert.Empty(ParamEdits.Between(Nfc, target));
        Assert.Contains(ParamWrite.Differences(Nfc, target), d => d.Field == "Mode");
    }

    private static ParamBlock Apply(DeviceInfo d, ParamBlock b, params ParamEdit[] edits) =>
        ParamEdits.Apply(b, CapabilitiesModule.Of(d), d, edits);
}
