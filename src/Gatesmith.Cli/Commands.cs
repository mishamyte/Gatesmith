namespace Gatesmith.Cli;

using System.Reflection;
using Gatesmith.Device;
using Gatesmith.Protocol;
using Gatesmith.Transport.Serial;

/// <summary>The CLI commands. Each prints a report and returns an exit code.</summary>
public static class Commands
{
    private static readonly string[] Interfaces = ["Avto", "One TM", "UART / RS-485", "Wiegand"];
    private static readonly string[] CodeTypes = ["Direct transmission", "RdAll", "7UID -> 6UID", "7UID reverse"];

    private static readonly string[] Wiegand =
        ["Factory settings", "Wiegand 26", "Wiegand 34", "Wiegand 42", "Wiegand 50", "Wiegand 58", "Wiegand 34/58"];

    private static readonly string[] WiegandNoParity =
        ["Factory settings", "Wiegand 24", "Wiegand 32", "Wiegand 40", "Wiegand 48", "Wiegand 56", "Wiegand 34/58"];

    private static string Version =>
        typeof(Commands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "?";

    public static int Help()
    {
        Console.WriteLine($"gatesmith {Version}: Iron Logic reader configuration (read-only build)");
        Console.WriteLine(CliOptions.Usage);
        return 0;
    }

    public static int Ports()
    {
        var ports = SerialPorts.List();
        if (ports.Count == 0)
        {
            Console.WriteLine("no serial ports");
            return 0;
        }

        foreach (var p in ports)
        {
            var mark = p.IsCandidate ? "*" : " ";
            Console.WriteLine($"{mark} {p.Name,-14} {p.UsbId,-9} {p.Description}");
        }

        Console.WriteLine("* = FTDI converter (Z-397); the only one is used when --port is not given");
        return 0;
    }

    public static async Task<int> ReadAsync(CliOptions options, CancellationToken ct)
    {
        await using var run = Run.Start(options, ct);
        var r = await new Reader(run.Session).ReadAllAsync(options.ProbeFilters, ct);
        var d = r.Device;
        var c = r.Capabilities;

        var model = d.IsKnownModel ? ModelName.V15(d.Model) : $"unknown model byte {d.ModelByte:X2}";
        Row("Reader", $"{model} (model {d.ModelByte}), firmware {d.Firmware}    V15 log: VERSION {d.V15VersionText}");

        if (!c.ReadsParams)
        {
            Row("Params", "not read: V15 never reads parameters from Z-2 desktop readers");
        }
        else if (r.Params is not { } p)
        {
            Row("Params", $"refused (status {r.ParamsStatus:X2})");
        }
        else
        {
            PrintParams(p, c, r.ParamsStatus);
        }

        PrintFilters(r);
        run.Finish();
        return 0;
    }

    public static async Task<int> KeysAsync(CliOptions options, CancellationToken ct)
    {
        await using var run = Run.Start(options, ct);
        var slots = await new Reader(run.Session).ReadKeysAsync(ct);
        foreach (var s in slots)
        {
            var name = $"slot {s.Slot,2} (sector {KeySlot.Sector(s.Slot),2}, key {KeySlot.KeyLetter(s.Slot)})";
            if (s.Refused)
            {
                Console.WriteLine($"{name}: refused, status {s.Status:X2}");
                Console.WriteLine("  The reader may only answer 5E in master mode. Stopped, as V15's test does.");
                break;
            }

            var key = options.Reveal ? Hex.Format(s.Key) : "** ** ** ** ** **";
            Console.WriteLine($"{name}: {key}  {s.Kind}");
        }

        run.Finish();
        return 0;
    }

    private static void PrintParams(ParamBlock p, Capabilities c, byte? status)
    {
        Row("Params", $"{Hex.Format(p.Raw)}  (status {status:X2}, {p.Length} data bytes)");
        var mode = p.Mode switch
        {
            0 => "reader",
            1 => "protected",
            2 => "your key",
            _ => $"unknown ({p.Mode})",
        };
        Field("Mode", mode + (p.MasterKey ? ", master key" : string.Empty));

        var names = p.WiegandNoParity ? WiegandNoParity : Wiegand;
        var protocol = p.Protocol < c.WiegandCount ? names[p.Protocol] : "not in V15's list";
        Field("Protocol", $"{p.Protocol} {protocol}");
        Field("Interface", $"{p.Interface} {Interfaces[p.Interface]}");

        if (c.WritePath == WritePath.Full)
        {
            Field("Code type", $"{p.CodeType} {CodeTypes[p.CodeType]}");
            Field("Reverse code", OnOff(p.ReverseCode));
        }

        Field("Restrict TM", OnOff(p.RestrictTm));
        Optional(c.WiegandNoParityVisible, "Wiegand no parity", OnOff(p.WiegandNoParity));
        Optional(c.Bcc7UidVisible, "Convert for Z5000", OnOff(p.Bcc7Uid));
        Optional(c.HidAnalysisVisible, "HID analysis", OnOff(p.HidAnalysis));
        Optional(c.LockVisible, "Lock", $"{OnOff(p.Lock)}, polarity {OnOff(p.LockPolarity)}");
        Optional(c.OpenTimeVisible && p.OpenTime100ms.HasValue, "Open time", $"{p.OpenTime100ms * 100} ms");
        Optional(p.D4.HasValue, "d4 (unknown)", $"{p.D4:X2}");
        Optional(p.UnusedBitsSet.Length > 0, "Unused bits set", string.Join(", ", p.UnusedBitsSet));

        if (c.WritePath != WritePath.Blocked)
        {
            Row("V15 write", $"{Hex.Format(p.ToWriteFrame(c, WritePolicy.V15))}   (preview only, not sent)");
        }
    }

    private static void PrintFilters(ReadResult r)
    {
        if (r.FiltersStatus is not { } status)
        {
            Row("Filters", "not read: V15 reads 2B only on models 1, 2, 15, 16 in protected mode (--probe-filters)");
            return;
        }

        if (r.Filters is not { } f)
        {
            Row("Filters", $"refused (status {status:X2}). V15 says: enter the master mode.");
            return;
        }

        var raw = f.Raw;
        Row("Filters", $"{Hex.Format(raw[..16])}");
        Row(string.Empty, $"{Hex.Format(raw[16..])}");
        if (!f.HasValidHeader)
        {
            Field("Header", "not AA 55: V15 would not decode this block");
            return;
        }

        var s = f.Decode(r.Capabilities.ZeroInverted);
        (string Name, bool On)[] all =
        [
            ("Filter1", s.Filter1), ("Filter2", s.Filter2), ("Filter2 exception", s.Filter2Exception),
            ("Zero", s.Zero), ("OTP1", s.Otp1), ("OTP2", s.Otp2), ("OTP2+", s.Otp2Plus), ("MF3", s.Mf3),
            ("SmKey", s.SmKey), ("SmKey+", s.SmKeyPlus), ("Counter", s.Counter), ("Counter make", s.CounterMake),
            ("Counter delete", s.CounterDelete), ("ILogic", s.ILogic), ("M+", s.MPlus),
            ("Local filter", s.LocalFilterEn), ("Allow all local", s.AllowAllLocalFilterWork),
        ];
        Field("On", string.Join(", ", all.Where(x => x.On).Select(x => x.Name)));
        Field("Off", string.Join(", ", all.Where(x => !x.On).Select(x => x.Name)));
        if (!r.V15WouldReadFilters)
        {
            Field("Note", "V15 never decodes 2B for this model: this bit map is unverified here");
        }
    }

    private static string OnOff(bool on) => on ? "on" : "off";

    private static void Row(string label, string text) => Console.WriteLine($"{label,-9} {text}");

    private static void Field(string label, string text) => Console.WriteLine($"  {label,-18} {text}");

    private static void Optional(bool show, string label, string text)
    {
        if (show)
        {
            Field(label, text);
        }
    }
}
