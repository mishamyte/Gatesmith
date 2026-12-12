namespace Gatesmith.Cli.Tests;

using Gatesmith.Transport.Serial;

/// <summary>Port choice: the only FTDI converter, or a named port that must be FTDI unless --any-port.</summary>
public class PickPortTests
{
    private static readonly SerialPortInfo Proxmark = new("COM3", 0x9AC4, 0x4B8F);
    private static readonly SerialPortInfo Z397 = new("COM11", 0x0403, 0x1237);
    private static readonly SerialPortInfo OtherFtdi = new("COM14", 0x0403, 0x1234);
    private static readonly SerialPortInfo Bluetooth = new("COM9", null, null);

    [Fact]
    public void The_only_FTDI_converter_is_picked()
    {
        Run.PickPort([Proxmark, Z397, Bluetooth], null, anyPort: false).ShouldBeSameAs(Z397);
    }

    [Theory]
    [InlineData(false, "no FTDI converter")]
    [InlineData(true, "more than one")]
    public void No_single_converter_needs_a_named_port(bool two, string message)
    {
        SerialPortInfo[] ports = two ? [Z397, OtherFtdi] : [Proxmark, Bluetooth];

        var e = Should.Throw<ArgumentException>(() => Run.PickPort(ports, null, anyPort: false));
        e.Message.ShouldContain(message, Case.Sensitive);
    }

    [Theory]
    [InlineData("COM3")]
    [InlineData("com9")]
    [InlineData("COM99")]
    public void A_named_port_that_is_not_FTDI_is_refused_without_any_port(string name)
    {
        Should.Throw<ArgumentException>(() => Run.PickPort([Proxmark, Z397, Bluetooth], name, anyPort: false));
        Run.PickPort([Proxmark, Z397, Bluetooth], name, anyPort: true).Name.ShouldBe(
            name, StringCompareShould.IgnoreCase);
    }

    [Fact]
    public void A_named_FTDI_port_is_used_whatever_its_case()
    {
        Run.PickPort([Z397, OtherFtdi], "com14", anyPort: false).ShouldBeSameAs(OtherFtdi);
    }
}
