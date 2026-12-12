namespace Gatesmith.Cli.Tests;

using Gatesmith.Device;

/// <summary>How the archive words a session's result and length, and the exit code of each write outcome.</summary>
public class ArchiveTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    public static TheoryData<WriteOutcome?, int?, int, bool, string> Results => new()
    {
        { WriteOutcome.Verified, 0, 1, false, "verified" },
        { WriteOutcome.Applied, 0, 1, false, "accepted; nothing to compare it with" },
        { WriteOutcome.NotVerified, 3, 2, false, "written, NOT verified (the last of 2 writes)" },
        { WriteOutcome.Refused, 1, 1, false, "refused: nothing written" },
        { WriteOutcome.RefusedButChanged, 3, 1, false, "refused, but the reader changed" },
        { WriteOutcome.RefusedUnchecked, 3, 1, false, "refused; not read back, so it may have changed" },
        { WriteOutcome.Unconfirmed, 3, 1, false, "sent, not confirmed: read the reader again" },
        { null, 0, 0, false, "done" },
        { null, 1, 0, false, "refused or reader error: nothing written" },
        { null, 2, 0, false, "stopped: usage, a bad file or no converter" },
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

    [Fact]
    public void Only_a_restore_that_exits_3_after_a_verified_write_is_incomplete()
    {
        Assert.Equal(
            "verified, restore incomplete",
            ArchiveCommands.ResultText(Summary(WriteOutcome.Verified, 3, 1, false, lastWrite: WriteKind.Restore)));
        Assert.Equal(
            "verified",
            ArchiveCommands.ResultText(Summary(WriteOutcome.Verified, 3, 1, false, lastWrite: WriteKind.Params)));
    }

    [Fact]
    public void A_session_that_stopped_during_a_write_says_to_read_the_reader()
    {
        Assert.Equal(
            "did not finish during a write: read the reader again",
            ArchiveCommands.ResultText(Summary(null, null, 0, false, inFlight: true)));
        Assert.Equal("done", ArchiveCommands.ResultText(Summary(null, 0, 0, false, inFlight: true)));

        // An earlier write's outcome does not speak for the one that may have gone out last.
        Assert.Equal(
            "did not finish during a write: read the reader again",
            ArchiveCommands.ResultText(Summary(WriteOutcome.Verified, null, 2, false, inFlight: true)));
    }

    [Fact]
    public void A_session_whose_record_cannot_be_read_says_so()
    {
        Assert.Equal("record not readable", ArchiveCommands.ResultText(Summary(null, null, 0, false, problem: "in use")));
    }

    [Theory]
    [InlineData(WriteOutcome.Verified, 0)]
    [InlineData(WriteOutcome.Applied, 0)]
    [InlineData(WriteOutcome.Refused, 1)]
    [InlineData(WriteOutcome.NotVerified, 3)]
    [InlineData(WriteOutcome.RefusedButChanged, 3)]
    [InlineData(WriteOutcome.RefusedUnchecked, 3)]
    [InlineData(WriteOutcome.Unconfirmed, 3)]
    public void Each_outcome_has_one_exit_code(WriteOutcome outcome, int code)
    {
        Assert.Equal(code, Commands.ExitCode(outcome));
    }

    [Fact]
    public void Every_outcome_and_write_kind_has_words()
    {
        foreach (var o in Enum.GetValues<WriteOutcome>())
        {
            Assert.NotEqual(o.ToString(), ArchiveCommands.OutcomeText(o));
        }

        var kinds = Enum.GetValues<WriteKind>().Select(k => ArchiveCommands.WriteText(k)).ToList();
        Assert.Equal(kinds.Count, kinds.Distinct().Count());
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
        WriteOutcome? outcome,
        int? exit,
        int writes,
        bool imported,
        int seconds = 0,
        string problem = "",
        bool inFlight = false,
        WriteKind? lastWrite = null) =>
        new(
            "20261210-120000-000-write",
            "sessions/20261210-120000-000-write",
            Start,
            Start.AddSeconds(seconds),
            "write",
            [],
            writes,
            lastWrite,
            outcome,
            inFlight,
            exit,
            imported,
            0,
            problem);
}
