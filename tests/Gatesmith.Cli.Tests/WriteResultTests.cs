namespace Gatesmith.Cli.Tests;

using Gatesmith.Protocol;
using DeviceAutoSet = Gatesmith.Device.AutoSetResult;
using DeviceCard = Gatesmith.Device.ParametersCardResult;
using DeviceFilterWrite = Gatesmith.Device.FilterWriteResult;
using DeviceParamWrite = Gatesmith.Device.ParamWriteResult;

/// <summary>Exit codes after a write: 0 verified, 1 refused and unchanged, 3 anything that may have written.</summary>
public class WriteResultTests
{
    private const byte Ok = 0x55;
    private const byte Refused = 0x02;
    private static readonly ParamBlock Before = Devices.Block("01 00 00 00 A6");
    private static readonly ParamBlock Changed = Devices.Block("01 02 00 00 A4");
    private static readonly ParamChange[] None = [];
    private static readonly FilterSet Other = FilterSet.Default.With(FilterField.Zero, !FilterSet.Default.Zero);
    private static readonly ParamChange[] One = [new ParamChange(ParamField.Protocol, 0, 2)];

    [Theory]
    [InlineData(Ok, true, false, false, 0)]
    [InlineData(Ok, false, false, false, 3)]
    [InlineData(Ok, true, true, false, 3)]
    [InlineData(Ok, true, false, true, 3)]
    [InlineData(Refused, false, false, false, 3)]
    public void Parameter_write(byte status, bool readBack, bool mismatch, bool elsewhere, int code)
    {
        var w = Param(status, readBack ? Changed : null, mismatch ? One : None, elsewhere ? One : None);

        Assert.Equal(code, Commands.PrintWriteResult(w));
    }

    [Fact]
    public void A_refused_parameter_write_whose_read_back_changed_wrote_something()
    {
        Assert.Equal(3, Commands.PrintWriteResult(Param(Refused, Changed, None, None)));
        Assert.Equal(1, Commands.PrintWriteResult(Param(Refused, Before, None, None)));
    }

    [Theory]
    [InlineData(Ok, "same", 0)]
    [InlineData(Ok, "none", 3)]
    [InlineData(Ok, "mismatch", 3)]
    [InlineData(Refused, "same", 1)]
    [InlineData(Refused, "changed", 3)]
    [InlineData(Refused, "none", 3)]
    public void Filter_write(byte status, string after, int code)
    {
        var start = Filters(FilterSet.Default);
        var readBack = after switch
        {
            "none" => null,
            "changed" => Filters(Other),
            _ => start,
        };
        var w = new DeviceFilterWrite(
            FilterWrite.Tlv(FilterSet.Default),
            status,
            start,
            FilterSet.Default,
            readBack,
            after == "mismatch" ? [new FilterChange(FilterField.Zero, true, false)] : [],
            after == "none" ? "no reply" : null);

        Assert.Equal(code, FilterCommands.PrintFilterWriteResult(w));
    }

    [Theory]
    [InlineData(Ok, true, true, false, 0)]
    [InlineData(Ok, false, true, false, 0)]
    [InlineData(Ok, true, false, false, 3)]
    [InlineData(Refused, true, true, false, 1)]
    [InlineData(Refused, true, true, true, 3)]
    [InlineData(Refused, false, false, false, 1)]
    [InlineData(Refused, true, false, false, 3)]
    public void Automatic_setup(byte status, bool before, bool after, bool changed, int code)
    {
        var block = Filters(FilterSet.Default);
        var later = changed ? Filters(Other) : block;
        var a = new DeviceAutoSet(
            Requests.FilterAutoSet(),
            status,
            before ? block : null,
            after ? later : null,
            after ? null : "no reply");

        Assert.Equal(code, FilterCommands.PrintAutoSetResult(a, FilterLayout.Standard));
    }

    [Theory]
    [InlineData(6, Ok, 0)]
    [InlineData(0, 0x20, 1)]
    [InlineData(0, Refused, 1)]
    [InlineData(2, Refused, 3)]
    public void Parameters_card(int accepted, byte status, int code)
    {
        var c = new DeviceCard(FilterSet.Default, accepted, status);

        Assert.Equal(code, FilterCommands.PrintCardResult(c));
    }

    [Theory]
    [InlineData("--auto")]
    [InlineData("--from", "backup.json")]
    public void A_Z2_makes_a_parameters_card_only_from_switches(params string[] option)
    {
        var options = CliOptions.Parse(["filters", "--port", "COM14", .. option]);

        Assert.NotNull(FilterCommands.CardRefusal(options));
        Assert.Null(FilterCommands.CardRefusal(CliOptions.Parse(["filters", "--port", "COM14", "--otp1", "off"])));
    }

    private static DeviceParamWrite Param(
        byte status, ParamBlock? after, ParamChange[] mismatches, ParamChange[] elsewhere) =>
        new(
            Hex.Parse("02 0B 09 1C 02 00 00 00 00"),
            status,
            0x0B,
            Before,
            Changed,
            after,
            mismatches,
            elsewhere,
            after is null ? "no reply" : null);

    /// <summary>A 2B block with the AA 55 header and these switches (Zero not inverted).</summary>
    private static FilterBlock Filters(FilterSet s)
    {
        var b = new byte[32];
        b[0] = 0xAA;
        b[1] = 0x55;
        if (s.Zero)
        {
            b[0x10] |= 0x10;
        }

        return new FilterBlock(b);
    }
}
