namespace Gatesmith.Cli.Tests;

using Gatesmith.Transport.Serial;

/// <summary>sysfs link resolution: relative links resolve against the directory that holds them.</summary>
public class RealPathTests
{
    private const string Interface = "/sys/devices/pci0000:00/0000:00:14.0/usb1/1-2/1-2:1.0";

    [Fact]
    public void A_tty_device_link_resolves_to_its_USB_interface()
    {
        var links = new Dictionary<string, string>
        {
            ["/sys/class/tty/ttyUSB0"] = "../../devices/pci0000:00/0000:00:14.0/usb1/1-2/1-2:1.0/ttyUSB0/tty/ttyUSB0",
            [$"{Interface}/ttyUSB0/tty/ttyUSB0/device"] = "../../../ttyUSB0",
        };

        var path = SerialPorts.RealPath("/sys/class/tty/ttyUSB0/device", p => links.GetValueOrDefault(p));

        path.ShouldBe($"{Interface}/ttyUSB0");
    }

    [Fact]
    public void Absolute_links_restart_from_the_root()
    {
        var links = new Dictionary<string, string> { ["/a/b"] = "/c/d" };

        SerialPorts.RealPath("/a/b/e", p => links.GetValueOrDefault(p)).ShouldBe("/c/d/e");
    }

    [Fact]
    public void Dots_and_parents_above_the_root_are_handled()
    {
        SerialPorts.RealPath("/../a/./../b", _ => null).ShouldBe("/b");
    }

    [Fact]
    public void A_link_loop_gives_null()
    {
        var links = new Dictionary<string, string> { ["/a"] = "b", ["/b"] = "a" };

        SerialPorts.RealPath("/a/x", p => links.GetValueOrDefault(p)).ShouldBeNull();
    }
}
