namespace Gatesmith.Usb.Ftdi.Tests;

using Gatesmith.Device;

public sealed class FtdiLinkTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    /// <summary>tests/Shared/CaseSensitiveStrings.cs reaches this project: a check given only the text minds case.
    /// </summary>
    [Fact]
    public void A_string_check_given_only_the_text_minds_case() =>
        Should.Throw<ShouldAssertException>(() => "Read again".ShouldStartWith("read"));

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
        usb.Requests.ToArray().ShouldBe(expected);
        link.Name.ShouldBe("usb-test");
    }

    [Fact]
    public void A_refused_request_fails_the_open_and_closes_the_connection()
    {
        var usb = new FakeUsb { Refuses = Ftdi.SetData };

        var e = Should.Throw<DeviceException>(() => FtdiLink.Open(usb));

        e.Code.ShouldBe(ErrorCode.PortError);
        e.Message.ShouldContain("8N1");
        usb.Disposed.ShouldBeTrue();
    }

    [Fact]
    public void Packets_that_cannot_hold_data_fail_the_open()
    {
        var usb = new FakeUsb { PacketSize = 2 };

        var e = Should.Throw<DeviceException>(() => FtdiLink.Open(usb));

        e.Code.ShouldBe(ErrorCode.PortError);
        usb.Disposed.ShouldBeTrue();
    }

    [Fact]
    public void A_platform_exception_while_setting_up_is_a_lost_link()
    {
        var usb = new FakeUsb { RequestThrows = new InvalidOperationException("device gone") };

        var e = Should.Throw<DeviceException>(() => FtdiLink.Open(usb));

        e.Code.ShouldBe(ErrorCode.LinkLost);
        usb.Disposed.ShouldBeTrue();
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
            n.ShouldBeGreaterThan(0);
            got.AddRange(buffer[..n]);
        }

        got.ShouldBe([.. full, 0xA0, 0x55]);
    }

    [Fact]
    public async Task A_quiet_chip_is_not_lost_while_it_answers_a_status_poll()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);

        var n = await link.ReadAsync(new byte[8], TimeSpan.FromMilliseconds(150), CancellationToken.None);

        n.ShouldBe(0);
        usb.Polls.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Writes_go_out_whole_in_as_many_transfers_as_the_chip_takes()
    {
        var usb = new FakeUsb { WriteChunk = 3 };
        await using var link = FtdiLink.Open(usb);

        await link.WriteAsync(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, CancellationToken.None);

        usb.Written.ToArray().ShouldBe([1, 2, 3, 4, 5, 6, 7]);
    }

    [Fact]
    public async Task An_unplugged_chip_ends_reads_and_writes_with_LinkLost()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);
        usb.Send([0x42]);
        var first = new byte[8];
        (await link.ReadAsync(first, Wait, CancellationToken.None)).ShouldBe(1);

        usb.Unplugged = true;

        var read = await Should.ThrowAsync<DeviceException>(() => link.ReadAsync(new byte[8], Wait, default));
        var write = await Should.ThrowAsync<DeviceException>(() => link.WriteAsync(new byte[] { 1 }, default));
        read.Code.ShouldBe(ErrorCode.LinkLost);
        read.Message.ShouldContain("unplugged");
        write.Code.ShouldBe(ErrorCode.LinkLost);
    }

    /// <summary>
    /// The link says it lost the chip by itself, with no read or write to find out; closing it is no loss.
    /// </summary>
    [Fact]
    public async Task An_unplugged_chip_is_reported_lost_at_once_and_a_closed_link_never()
    {
        var usb = new FakeUsb();
        var link = FtdiLink.Open(usb);
        var closed = FtdiLink.Open(new FakeUsb());
        await closed.DisposeAsync();

        usb.Unplugged = true;
        var lost = await link.Lost.WaitAsync(TimeSpan.FromSeconds(10));
        await link.DisposeAsync();

        lost.Code.ShouldBe(ErrorCode.LinkLost);
        closed.Lost.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public async Task A_platform_exception_in_a_transfer_is_a_lost_link()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);
        usb.Throw();

        var e = await Should.ThrowAsync<DeviceException>(() => link.ReadAsync(new byte[8], Wait, default));

        e.Code.ShouldBe(ErrorCode.LinkLost);
        e.InnerException.ShouldBeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task A_write_that_fails_is_a_lost_link_and_is_not_sent_again()
    {
        var usb = new FakeUsb();
        await using var link = FtdiLink.Open(usb);
        usb.Unplugged = true;

        var e = await Should.ThrowAsync<DeviceException>(() => link.WriteAsync(new byte[] { 1, 2 }, default));

        e.Code.ShouldBe(ErrorCode.LinkLost);
        usb.Written.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_write_cut_off_partway_is_a_lost_link_and_its_rest_is_not_sent_again()
    {
        var usb = new FakeUsb { WriteChunk = 3, WriteLimit = 3 };
        await using var link = FtdiLink.Open(usb);

        var e = await Should.ThrowAsync<DeviceException>(
            () => link.WriteAsync(new byte[] { 1, 2, 3, 4, 5, 6, 7 }, default));

        e.Code.ShouldBe(ErrorCode.LinkLost);
        usb.Written.ToArray().ShouldBe([1, 2, 3]);
        usb.BulkOuts.ShouldBe(2);
    }

    [Fact]
    public async Task A_closed_link_sends_nothing()
    {
        var usb = new FakeUsb();
        var link = FtdiLink.Open(usb);
        await link.DisposeAsync();

        var e = await Should.ThrowAsync<DeviceException>(() => link.WriteAsync(new byte[] { 1 }, default));

        e.Code.ShouldBe(ErrorCode.LinkLost);
        usb.BulkOuts.ShouldBe(0);
    }

    [Fact]
    public async Task Closing_stops_the_reader_and_closes_the_connection()
    {
        var usb = new FakeUsb();
        var link = FtdiLink.Open(usb);

        await link.DisposeAsync();
        await link.DisposeAsync();

        usb.Disposed.ShouldBeTrue();
        var e = await Should.ThrowAsync<DeviceException>(() => link.ReadAsync(new byte[8], Wait, default));
        e.Code.ShouldBe(ErrorCode.LinkLost);
    }
}
