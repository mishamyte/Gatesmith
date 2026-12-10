namespace Gatesmith.Cli.Tests;

using Gatesmith.Device;

/// <summary>How the archive words a session's result and length.</summary>
public class ArchiveTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    public static TheoryData<WriteOutcome?, int?, int, bool, string> Results => new()
    {
        { WriteOutcome.Verified, 0, 1, false, "verified" },
        { WriteOutcome.Verified, 3, 1, false, "verified, restore incomplete" },
        { WriteOutcome.NotVerified, 3, 2, false, "written, NOT verified (the last of 2 writes)" },
        { WriteOutcome.Unconfirmed, 3, 1, false, "sent, not confirmed: read the reader again" },
        { null, 0, 0, false, "done" },
        { null, 1, 0, false, "refused or reader error: nothing written" },
        { null, 130, 0, false, "cancelled: nothing sent" },
        { null, null, 0, false, "did not finish: stopped or crashed" },
        { null, null, 1, true, "copied in; 1 write(s) sent" },
    };

    [Theory]
    [MemberData(nameof(Results))]
    public void A_session_result_reads_as_its_outcome_or_exit_code(
        WriteOutcome? outcome, int? exit, int writes, bool imported, string expected)
    {
        Assert.Equal(expected, ArchiveCommands.ResultText(Summary(outcome, exit, writes, imported)));
    }

    [Theory]
    [InlineData(2, "2 s")]
    [InlineData(150, "2 min")]
    [InlineData(7300, "2 h")]
    public void The_length_is_rounded_down_to_one_unit(int seconds, string expected)
    {
        Assert.Equal(expected, ArchiveCommands.Took(Summary(null, 0, 0, false, seconds)));
    }

    private static SessionSummary Summary(
        WriteOutcome? outcome, int? exit, int writes, bool imported, int seconds = 0) =>
        new(
            "20261210-120000-000-write",
            "sessions/20261210-120000-000-write",
            Start,
            Start.AddSeconds(seconds),
            "write",
            [],
            writes,
            outcome,
            exit,
            imported,
            0);
}
