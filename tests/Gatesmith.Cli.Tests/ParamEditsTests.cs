namespace Gatesmith.Cli.Tests;

using Gatesmith.Protocol;

/// <summary>Parameter edits: only what the original offers for the model; restore through the same checks.</summary>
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

        var edits = Between(Nfc, target).ToList();
        var restored = Apply(Devices.Matrix3Nfc, Nfc, [.. edits]);

        Assert.Equal(5, edits.Count);
        Assert.Contains(new ParamEdit("--open-time", "3000"), edits);
        Assert.Empty(ParamWrite.Differences(restored, target));
    }

    [Fact]
    public void Between_identical_blocks_is_empty()
    {
        Assert.Empty(Between(Nfc, Nfc));
    }

    [Theory]
    [InlineData("HID analysis")]
    [InlineData("Convert for Z5000")]
    public void A_field_the_model_does_not_offer_is_left_out_and_listed_as_not_restored(string field)
    {
        // A backup made before a write that cleared a hidden bit: restore must still put the open time back.
        var hidden = field == "HID analysis" ? Nfc.WithHidAnalysis(true) : Nfc.WithBcc7Uid(true);
        var target = hidden.WithOpenTime100ms(30);
        var caps = CapabilitiesModule.Of(Devices.Matrix3Nfc);

        var edits = Between(Nfc, target).ToArray();
        var frame = Apply(Devices.Matrix3Nfc, Nfc, edits).ToWriteFrame(caps, WritePolicy.Compatible);

        Assert.Equal([new ParamEdit("--open-time", "3000")], edits);
        Assert.Equal([field], Commands.NotRestorable(Nfc, frame, target).Select(x => x.Field));
    }

    [Fact]
    public void A_restore_whose_frame_only_moves_away_from_the_backup_is_not_sent()
    {
        // Open time 0 is sent as 100 ms: with nothing else to set, that write would only move away from the backup.
        var zero = Devices.Block("01 00 00 00 00 00 00 00 00");
        var caps = CapabilitiesModule.Of(Devices.Matrix3Nfc);
        var edited = Apply(Devices.Matrix3Nfc, zero, [.. Between(zero, zero)]);
        var frame = edited.ToWriteFrame(caps, WritePolicy.Compatible);

        var changes = ParamWrite.Changes(zero, frame).ToList();
        var left = Commands.NotRestorable(zero, frame, zero);

        Assert.Equal(["Open time"], changes.Select(c => c.Field));
        Assert.False(Commands.BringsCloser(changes, left));
        Assert.Equal(0, Commands.NothingToRestore(zero, zero, changes, left));
    }

    [Fact]
    public void A_reader_that_differs_only_where_the_write_cannot_help_is_left_alone()
    {
        var zero = Devices.Block("01 00 00 00 00 00 00 00 00");
        var target = Devices.Block("02 00 00 00 00 00 00 00 00");
        var frame = zero.ToWriteFrame(CapabilitiesModule.Of(Devices.Matrix3Nfc), WritePolicy.Compatible);

        var changes = ParamWrite.Changes(zero, frame).ToList();
        var left = Commands.NotRestorable(zero, frame, target);

        Assert.Equal(1, Commands.NothingToRestore(zero, target, changes, left));
    }

    [Fact]
    public void A_restore_that_sets_something_is_sent()
    {
        var target = Nfc.WithOpenTime100ms(30);
        var caps = CapabilitiesModule.Of(Devices.Matrix3Nfc);
        var frame = Apply(Devices.Matrix3Nfc, Nfc, [.. Between(Nfc, target)]).ToWriteFrame(caps, WritePolicy.Compatible);

        var changes = ParamWrite.Changes(Nfc, frame).ToList();

        Assert.Null(Commands.NothingToRestore(Nfc, target, changes, Commands.NotRestorable(Nfc, frame, target)));
    }

    [Fact]
    public void Fields_no_option_sets_are_left_to_the_not_restored_report()
    {
        var target = Devices.Block("02 00 00 00 00 0A 00 00 00");

        Assert.Empty(Between(Nfc, target));
        Assert.Contains(ParamWrite.Differences(Nfc, target), d => d.Field == "Mode");
    }

    [Fact]
    public void A_derived_check_byte_is_not_reported_as_a_difference()
    {
        var a = Devices.Block("01 00 00 00 A6");
        var b = Devices.Block("01 01 00 00 A5");

        Assert.Equal(["Protocol"], ParamWrite.Differences(a, b).Select(x => x.Field));
    }

    private static IEnumerable<ParamEdit> Between(ParamBlock before, ParamBlock target) =>
        ParamEdits.Between(before, target, CapabilitiesModule.Of(Devices.Matrix3Nfc), Devices.Matrix3Nfc);

    private static ParamBlock Apply(DeviceInfo d, ParamBlock b, params ParamEdit[] edits) =>
        ParamEdits.Apply(b, CapabilitiesModule.Of(d), d, edits);
}
