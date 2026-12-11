namespace Gatesmith.Usb.Ftdi.Tests;

public sealed class FtdiTests
{
    [Theory]
    [InlineData(9600, 0x4138, 0)]
    [InlineData(300, 0x2710, 0)]
    [InlineData(38400, 0xC04E, 0)]
    [InlineData(115200, 0x001A, 0)]
    [InlineData(3_000_000, 0x0000, 0)]
    [InlineData(2_000_000, 0x0001, 0)]
    [InlineData(1_500_000, 0x0002, 0)]
    [InlineData(183, 0xFFFF, 1)]
    public void Divisor_matches_libftdi(int baud, int value, int index) =>
        Assert.Equal(((ushort)value, (ushort)index), Ftdi.Divisor(baud));

    [Fact]
    public void Payload_drops_the_status_bytes_of_every_packet()
    {
        var transfer = new byte[64 + 64 + 5];
        transfer.AsSpan(2, 62).Fill(0xAA);
        transfer[64] = 0x01;
        transfer[65] = 0x60;
        transfer.AsSpan(66, 62).Fill(0xBB);
        transfer.AsSpan(130, 3).Fill(0xCC);
        var target = new byte[transfer.Length];

        var n = Ftdi.Payload(transfer, 64, target);

        Assert.Equal(62 + 62 + 3, n);
        byte[] expected =
            [.. Enumerable.Repeat((byte)0xAA, 62), .. Enumerable.Repeat((byte)0xBB, 62), 0xCC, 0xCC, 0xCC];
        Assert.Equal(expected, target[..n]);
    }

    [Fact]
    public void Payload_of_status_alone_is_empty() => Assert.Equal(0, Ftdi.Payload([0x01, 0x60], 64, new byte[2]));
}
