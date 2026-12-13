namespace Gatesmith.Cli.Tests;

using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>What <c>read</c> and <c>filters</c> say when the filters are refused.</summary>
public class MissingFiltersTests
{
    private const string Protected = "01 00 00 00 A6";

    /// <summary>A CP-Z-2 MF-I that refuses them in protected mode: master mode does not help (TESTPLAN L5).</summary>
    [Fact]
    public void A_CP_Z_2_that_refuses_its_filters_blames_its_firmware()
    {
        var r = Refused(Devices.Cpz2Old, Protected);

        r.FirmwareRefusesFilters.ShouldBeTrue();
        r.FiltersNeedMasterMode.ShouldBeFalse();
        Commands.MissingFilters(r).ShouldStartWith("refused by this firmware");
    }

    /// <summary>In models 1, 2, 15 and 16 in protected mode a refusal asks for master mode, as the original does
    /// (B §1, §2).</summary>
    [Fact]
    public void A_model_the_original_sends_to_master_mode_is_told_to_enter_it()
    {
        var r = Refused(Devices.Matrix2, Protected);

        r.FirmwareRefusesFilters.ShouldBeFalse();
        r.FiltersNeedMasterMode.ShouldBeTrue();
        Commands.MissingFilters(r).ShouldBe("refused: enter master mode and read again");
    }

    /// <summary>A probe refused outside protected mode, where no read asks for the filters (B §2), proves nothing: it
    /// blames neither the firmware nor the lack of master mode.</summary>
    [Theory]
    [InlineData("00 00 00 00 A7")]
    [InlineData("02 00 00 00 A5")]
    public void A_refused_probe_blames_neither_the_firmware_nor_master_mode(string parameters)
    {
        foreach (var device in new[] { Devices.Cpz2Old, Devices.Matrix2 })
        {
            var r = Refused(device, parameters);

            r.FirmwareRefusesFilters.ShouldBeFalse();
            r.FiltersNeedMasterMode.ShouldBeFalse();
            Commands.MissingFilters(r).ShouldBe("refused: this reader may not give them, or not in this mode");
        }
    }

    [Theory]
    [InlineData(true, false, "accepted")]
    [InlineData(true, true, "accepted")]
    [InlineData(false, true, "refused: this firmware refuses automatic setup too")]
    [InlineData(false, false, "refused: it may need master mode")]
    public void Automatic_setup_refused_blames_the_firmware_only_where_it_gives_no_filters(
        bool accepted, bool firmwareRefuses, string says) =>
        FilterCommands.AutoSetReply(accepted, firmwareRefuses).ShouldBe(says);

    /// <summary>A read whose 2B was refused.</summary>
    private static ReadResult Refused(DeviceInfo device, string parameters) => new(
        device,
        CapabilitiesModule.Of(device),
        BlockRead.Read,
        0x55,
        Devices.Block(parameters),
        BlockRead.Refused,
        0x02,
        null);
}
