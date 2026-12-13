namespace Gatesmith.Cli.Tests;

using Gatesmith.Device;

/// <summary>What <c>read</c> says when the filters are missing.</summary>
public class MissingFiltersTests
{
    /// <summary>A refusal is the firmware's: master mode does not help (TESTPLAN L5), so it is not suggested.</summary>
    [Fact]
    public void A_refusal_blames_the_firmware_and_does_not_suggest_master_mode()
    {
        var text = Commands.MissingFilters(BlockRead.Refused);
        text.ShouldStartWith("refused: this firmware does not give them");
        text.ShouldNotContain("enter master mode");
    }

    [Fact]
    public void A_reply_that_cannot_be_used_asks_to_read_again() =>
        Commands.MissingFilters(BlockRead.Unanswered).ShouldBe("no usable reply: read again to see them");
}
