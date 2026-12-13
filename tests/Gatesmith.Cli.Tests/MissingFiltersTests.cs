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
        var r = Read("05 06 01 04", Protected, byDefault: false);

        r.FirmwareRefusesFilters.ShouldBeTrue();
        Commands.MissingFilters(r).ShouldStartWith("refused by this firmware");
        FilterCommands.AutoSetReply(accepted: false, r.FirmwareRefusesFilters).ShouldContain("this firmware");
    }

    /// <summary>Models 1, 2, 15 and 16 give their filters in master mode, as the original says (B §1).</summary>
    [Fact]
    public void A_model_that_gives_them_in_master_mode_is_told_to_enter_it()
    {
        var r = Read("0F 00 00 01", Protected, byDefault: true);

        r.FirmwareRefusesFilters.ShouldBeFalse();
        Commands.MissingFilters(r).ShouldBe("refused: enter master mode and read again");
    }

    /// <summary>A probe outside protected mode proves nothing about the firmware.</summary>
    [Fact]
    public void A_refused_probe_blames_neither_the_firmware_nor_master_mode()
    {
        var r = Read("05 06 01 04", "00 00 00 00 A6", byDefault: false);

        r.FirmwareRefusesFilters.ShouldBeFalse();
        Commands.MissingFilters(r).ShouldBe("refused: this reader may not give them in this mode");
        FilterCommands.AutoSetReply(accepted: false, r.FirmwareRefusesFilters).ShouldBe(
            "refused: it may need master mode");
    }

    private static ReadResult Read(string identity, string parameters, bool byDefault)
    {
        var device = DeviceInfo.TryDecode(Hex.Parse(identity)).ShouldNotBeNull();
        return new ReadResult(
            device,
            CapabilitiesModule.Of(device),
            BlockRead.Read,
            0x55,
            new ParamBlock(Hex.Parse(parameters)),
            byDefault,
            BlockRead.Refused,
            0x02,
            null);
    }
}
