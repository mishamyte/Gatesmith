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

        Assert.Equal($"{Interface}/ttyUSB0", path);
    }

    [Fact]
    public void Absolute_links_restart_from_the_root()
    {
        var links = new Dictionary<string, string> { ["/a/b"] = "/c/d" };

        Assert.Equal("/c/d/e", SerialPorts.RealPath("/a/b/e", p => links.GetValueOrDefault(p)));
    }

    [Fact]
    public void Dots_and_parents_above_the_root_are_handled()
    {
        Assert.Equal("/b", SerialPorts.RealPath("/../a/./../b", _ => null));
    }

    [Fact]
    public void A_link_loop_gives_null()
    {
        var links = new Dictionary<string, string> { ["/a"] = "b", ["/b"] = "a" };

        Assert.Null(SerialPorts.RealPath("/a/x", p => links.GetValueOrDefault(p)));
    }
}
