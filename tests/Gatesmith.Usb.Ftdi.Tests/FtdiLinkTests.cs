namespace Gatesmith.Usb.Ftdi.Tests;

using Gatesmith.Device;

public sealed class FtdiLinkTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Open_sets_9600_8N1_without_flow_control_or_DTR_and_RTS_then_purges()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);

        (byte, ushort, ushort)[] expected =
        [
            (Ftdi.Reset, 0, 0),
            (Ftdi.SetBaudRate, 0x4138, 0),
            (Ftdi.SetData, 0x0008, 0),
            (Ftdi.SetFlowControl, 0, 0),
            (Ftdi.SetModemControl, 0x0300, 0),
            (Ftdi.Reset, 1, 0),
            (Ftdi.Reset, 2, 0),
        ];
        Assert.Equal(expected, usb.Requests.ToArray());
        Assert.Equal("usb-test", link.Name);
    }

    [Fact]
    public void A_refused_request_fails_the_open_and_closes_the_connection()
    {
        var usb = new FakeUsb { Refuses = Ftdi.SetData };

        var e = Assert.Throws<DeviceException>(() => FtdiLink.Open(usb));

        Assert.Equal(ErrorCode.PortError, e.Code);
        Assert.Contains("8N1", e.Message, StringComparison.Ordinal);
        Assert.True(usb.Disposed);
    }

    [Fact]
    public void Packets_that_cannot_hold_data_fail_the_open()
    {
        var usb = new FakeUsb { PacketSize = 2 };

        var e = Assert.Throws<DeviceException>(() => FtdiLink.Open(usb));

        Assert.Equal(ErrorCode.PortError, e.Code);
        Assert.True(usb.Disposed);
    }

    [Fact]
    public void A_platform_exception_while_setting_up_is_a_lost_link()
    {
        var usb = new FakeUsb { RequestThrows = new InvalidOperationException("device gone") };

        var e = Assert.Throws<DeviceException>(() => FtdiLink.Open(usb));

        Assert.Equal(ErrorCode.LinkLost, e.Code);
        Assert.True(usb.Disposed);
    }

    [Fact]
    public async Task Reads_give_the_data_without_status_bytes()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);
        var full = Enumerable.Range(0, 62).Select(i => (byte)i).ToArray();
        usb.Send(full, [0xA0]);
        usb.Send(Array.Empty<byte>());
        usb.Send([0x55]);

        var got = new List<byte>();
        var buffer = new byte[16];
        while (got.Count < 64)
        {
            var n = await link.ReadAsync(buffer, Wait, CancellationToken.None);
            Assert.True(n > 0);
            got.AddRange(buffer[..n]);
        }

        Assert.Equal([.. full, 0xA0, 0x55], got);
    }

    [Fact]
    public async Task A_quiet_chip_is_not_lost_while_it_answers_a_status_poll()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);

        var n = await link.ReadAsync(new byte[8], TimeSpan.FromMilliseconds(150), CancellationToken.None);

        Assert.Equal(0, n);
        Assert.True(usb.Polls > 0);
    }

    [Fact]
    public async Task Writes_go_out_whole_in_as_many_transfers_as_the_chip_takes()
    {
        var usb = new FakeUsb { WriteChunk = 3 };
        await using var link = FtdiLink.Open(usb);

        await link.WriteAsync(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, CancellationToken.None);

        Assert.Equal([1, 2, 3, 4, 5, 6, 7], usb.Written.ToArray());
    }

    [Fact]
    public async Task An_unplugged_chip_ends_reads_and_writes_with_LinkLost()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);
        usb.Send([0x42]);
        var first = new byte[8];
        Assert.Equal(1, await link.ReadAsync(first, Wait, CancellationToken.None));

        usb.Unplugged = true;

        var read = await Assert.ThrowsAsync<DeviceException>(() => link.ReadAsync(new byte[8], Wait, default));
        var write = await Assert.ThrowsAsync<DeviceException>(() => link.WriteAsync(new byte[] { 1 }, default));
        Assert.Equal(ErrorCode.LinkLost, read.Code);
        Assert.Contains("unplugged", read.Message, StringComparison.Ordinal);
        Assert.Equal(ErrorCode.LinkLost, write.Code);
    }

    [Fact]
    public async Task A_platform_exception_in_a_transfer_is_a_lost_link()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);
        usb.Throw();

        var e = await Assert.ThrowsAsync<DeviceException>(() => link.ReadAsync(new byte[8], Wait, default));

        Assert.Equal(ErrorCode.LinkLost, e.Code);
        Assert.IsType<InvalidOperationException>(e.InnerException);
    }

    [Fact]
    public async Task A_write_that_fails_is_a_lost_link_and_is_not_sent_again()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);
        usb.Unplugged = true;

        var e = await Assert.ThrowsAsync<DeviceException>(() => link.WriteAsync(new byte[] { 1, 2 }, default));

        Assert.Equal(ErrorCode.LinkLost, e.Code);
        Assert.Empty(usb.Written);
    }

    [Fact]
    public async Task A_write_cut_off_partway_is_a_lost_link_and_its_rest_is_not_sent_again()
    {
        var usb = new FakeUsb { WriteChunk = 3, WriteLimit = 3 };
        await using var link = FtdiLink.Open(usb);

        var e = await Assert.ThrowsAsync<DeviceException>(
            () => link.WriteAsync(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, default));

        Assert.Equal(ErrorCode.LinkLost, e.Code);
        Assert.Equal([1, 2, 3], usb.Written.ToArray());
        Assert.Equal(2, usb.BulkOuts);
    }

    [Fact]
    public async Task A_closed_link_sends_nothing()
    {
        var usb = new FakeUsb();
        var link = FtdiLink.Open(usb);
        await link.DisposeAsync();

        var e = await Assert.ThrowsAsync<DeviceException>(() => link.WriteAsync(new byte[] { 1 }, default));

        Assert.Equal(ErrorCode.LinkLost, e.Code);
        Assert.Equal(0, usb.BulkOuts);
    }

    [Fact]
    public async Task Closing_stops_the_reader_and_closes_the_connection()
    {
        var usb = new FakeUsb();
        var link = FtdiLink.Open(usb);

        await link.DisposeAsync();
        await link.DisposeAsync();

        Assert.True(usb.Disposed);
        var e = await Assert.ThrowsAsync<DeviceException>(() => link.ReadAsync(new byte[8], Wait, default));
        Assert.Equal(ErrorCode.LinkLost, e.Code);
    }
}
