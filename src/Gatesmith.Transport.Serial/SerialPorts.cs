namespace Gatesmith.Transport.Serial;

using System.IO.Ports;
using System.Text.RegularExpressions;
using Microsoft.Win32;

/// <summary>Lists serial ports. VID/PID come from the registry on Windows and sysfs on Linux.</summary>
public static partial class SerialPorts
{
    public static IReadOnlyList<SerialPortInfo> List()
    {
        Func<string, (int Vid, int Pid)?> usbId = _ => null;
        if (OperatingSystem.IsWindows())
        {
            var ids = WindowsUsbIds();
            usbId = name => ids.TryGetValue(name, out var found) ? found : null;
        }
        else if (OperatingSystem.IsLinux())
        {
            usbId = LinuxUsbId;
        }

        return SerialPort.GetPortNames()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => usbId(name) is { } id
                ? new SerialPortInfo(name, id.Vid, id.Pid)
                : new SerialPortInfo(name, null, null))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Gets the only candidate port, or null when there is none or more than one.</summary>
    public static SerialPortInfo? SingleCandidate(IReadOnlyList<SerialPortInfo> ports)
    {
        var candidates = ports.Where(p => p.IsCandidate).ToList();
        return candidates.Count == 1 ? candidates[0] : null;
    }

    /// <summary>
    /// Resolves every link in an absolute Unix path against the physical directory that holds it, as realpath does.
    /// .NET joins a relative link target to the path as written, which goes wrong under /sys/class.
    /// </summary>
    /// <param name="path">An absolute path with '/' separators.</param>
    /// <param name="linkTarget">The target of a symbolic link, or null when the path is not a link.</param>
    /// <returns>The physical path, or null after too many links (a loop).</returns>
    internal static string? RealPath(string path, Func<string, string?> linkTarget)
    {
        var pending = new Stack<string>(path.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse());
        var current = "/";
        var hops = 0;
        while (pending.Count > 0)
        {
            var part = pending.Pop();
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                current = Parent(current) ?? "/";
                continue;
            }

            var next = current == "/" ? "/" + part : current + "/" + part;
            if (linkTarget(next) is not { } target)
            {
                current = next;
                continue;
            }

            if (++hops > 40)
            {
                return null;
            }

            foreach (var p in target.Split('/', StringSplitOptions.RemoveEmptyEntries).Reverse())
            {
                pending.Push(p);
            }

            if (target.StartsWith('/'))
            {
                current = "/";
            }
        }

        return current;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Dictionary<string, (int Vid, int Pid)> WindowsUsbIds()
    {
        // Enum\<bus>\VID_xxxx+PID_xxxx+<serial>\<instance>\Device Parameters\PortName (FTDIBUS),
        // Enum\USB\VID_xxxx&PID_xxxx\<serial>\Device Parameters\PortName (CDC and others).
        var result = new Dictionary<string, (int Vid, int Pid)>(StringComparer.OrdinalIgnoreCase);
        var active = ActivePorts();
        using var enumKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum");
        if (enumKey is null)
        {
            return result;
        }

        foreach (var bus in new[] { "FTDIBUS", "USB" })
        {
            using var busKey = enumKey.OpenSubKey(bus);
            if (busKey is null)
            {
                continue;
            }

            foreach (var deviceName in busKey.GetSubKeyNames())
            {
                var m = VidPid().Match(deviceName);
                if (!m.Success)
                {
                    continue;
                }

                (int Vid, int Pid) id = (Convert.ToInt32(m.Groups[1].Value, 16), Convert.ToInt32(m.Groups[2].Value, 16));
                using var deviceKey = busKey.OpenSubKey(deviceName);
                foreach (var instance in deviceKey?.GetSubKeyNames() ?? [])
                {
                    using var parameters = deviceKey!.OpenSubKey($@"{instance}\Device Parameters");
                    if (parameters?.GetValue("PortName") is not string portName)
                    {
                        continue;
                    }

                    // A removed FTDI device keeps its entry, and its COM name may go to another device: count it
                    // only while the FTDI driver (\Device\VCPn) holds the port.
                    if (bus == "FTDIBUS"
                        && !(active.TryGetValue(portName, out var driver)
                             && driver.StartsWith(@"\Device\VCP", StringComparison.OrdinalIgnoreCase)))
                    {
                        continue;
                    }

                    // FTDIBUS entries name the driver that owns the port: prefer them over USB.
                    result.TryAdd(portName, id);
                }
            }
        }

        return result;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Dictionary<string, string> ActivePorts()
    {
        // SERIALCOMM lists the ports present now: driver device object (\Device\VCP0, \Device\USBSER000) -> COM name.
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
        foreach (var name in key?.GetValueNames() ?? [])
        {
            if (key!.GetValue(name) is string port)
            {
                result.TryAdd(port, name);
            }
        }

        return result;
    }

    private static string? Parent(string path)
    {
        var cut = path.LastIndexOf('/');
        return cut switch
        {
            < 0 => null,
            0 => path.Length > 1 ? "/" : null,
            _ => path[..cut],
        };
    }

    private static (int Vid, int Pid)? LinuxUsbId(string portName)
    {
        // /sys/class/tty/ttyUSB0/device -> .../usbX/X-Y/X-Y:1.0/ttyUSB0; idVendor sits a few levels up.
        try
        {
            var dir = RealPath($"/sys/class/tty/{Path.GetFileName(portName)}/device", p => new FileInfo(p).LinkTarget);
            for (var i = 0; dir is not null && i < 6; i++, dir = Parent(dir))
            {
                var vendor = dir + "/idVendor";
                var product = dir + "/idProduct";
                if (File.Exists(vendor) && File.Exists(product))
                {
                    return (Convert.ToInt32(File.ReadAllText(vendor).Trim(), 16),
                        Convert.ToInt32(File.ReadAllText(product).Trim(), 16));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
            or ArgumentOutOfRangeException or OverflowException)
        {
            // No USB identity for this port (an empty or odd sysfs file during an unplug too); it is still listed.
        }

        return null;
    }

    [GeneratedRegex("VID_([0-9A-F]{4})[+&]PID_([0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex VidPid();
}
