namespace Gatesmith.Cli.Tests;

using Gatesmith.Device;

/// <summary>How an exception ends a command: 3 for maybe-written, 1 for refusals, 2 for usage, 130 for Ctrl+C.</summary>
public class ExitCodesTests
{
    public static TheoryData<Exception, int> Cases => new()
    {
        { new DeviceException(ErrorCode.WriteUnconfirmed, "sent, no reply"), 3 },
        { new DeviceException(ErrorCode.NoReply, "no reply"), 1 },
        { new DeviceException(ErrorCode.ReaderChanged, "changed"), 1 },
        { new ArgumentException("bad option"), 2 },
        { new FormatException("bad backup"), 2 },
        { new FileNotFoundException("no file"), 2 },
        { new UnauthorizedAccessException("denied"), 2 },
        { new InvalidOperationException("not on this model"), 1 },
        { new OperationCanceledException(), 130 },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Each_expected_exception_has_its_exit_code(Exception ex, int code)
    {
        Assert.Equal(code, ExitCodes.Describe(ex)?.Code);
    }

    [Fact]
    public void A_maybe_written_write_says_to_read_again()
    {
        var lines = ExitCodes.Describe(new DeviceException(ErrorCode.WriteUnconfirmed, "x"))!.Value.Lines;

        Assert.Contains(lines, l => l.Contains("gatesmith read", StringComparison.Ordinal));
    }

    [Fact]
    public void An_unexpected_exception_is_left_to_crash()
    {
        Assert.Null(ExitCodes.Describe(new NullReferenceException()));
    }
}
