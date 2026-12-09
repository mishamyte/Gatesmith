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

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Dictionary<string, (int Vid, int Pid)> WindowsUsbIds()
    {
        // Enum\<bus>\VID_xxxx+PID_xxxx+<serial>\<instance>\Device Parameters\PortName (FTDIBUS),
        // Enum\USB\VID_xxxx&PID_xxxx\<serial>\Device Parameters\PortName (CDC and others).
        var result = new Dictionary<string, (int Vid, int Pid)>(StringComparer.OrdinalIgnoreCase);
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
                    if (parameters?.GetValue("PortName") is string portName)
                    {
                        // FTDIBUS entries name the driver that owns the port: prefer them over USB.
                        result.TryAdd(portName, id);
                    }
                }
            }
        }

        return result;
    }

    private static (int Vid, int Pid)? LinuxUsbId(string portName)
    {
        // /sys/class/tty/ttyUSB0/device -> .../usbX/X-Y/X-Y:1.0/ttyUSB0; idVendor sits a few levels up.
        try
        {
            var device = new DirectoryInfo($"/sys/class/tty/{Path.GetFileName(portName)}/device");
            var dir = device.ResolveLinkTarget(returnFinalTarget: true) as DirectoryInfo ?? device;
            for (var i = 0; dir is not null && i < 6; i++, dir = dir.Parent)
            {
                var vendor = Path.Combine(dir.FullName, "idVendor");
                var product = Path.Combine(dir.FullName, "idProduct");
                if (File.Exists(vendor) && File.Exists(product))
                {
                    return (Convert.ToInt32(File.ReadAllText(vendor).Trim(), 16),
                        Convert.ToInt32(File.ReadAllText(product).Trim(), 16));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            // No USB identity for this port; it is still listed.
        }

        return null;
    }

    [GeneratedRegex("VID_([0-9A-F]{4})[+&]PID_([0-9A-F]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex VidPid();
}
