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

    internal static string Version =>
        typeof(Commands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "?";

    public static int Help()
    {
        Console.WriteLine($"gatesmith {Version}: Iron Logic reader configuration");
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
        var r = await new Reader(run.Session).ReadAllAsync(options.ProbeParams, options.ProbeFilters, ct);
        var c = r.Capabilities;
        PrintReader(r.Device);

        if (!c.ReadsParams && r.ParamsStatus is null)
        {
            Row("Params", "not read: V15 never reads parameters from Z-2 desktop readers (--probe-params)");
        }
        else if (!c.ReadsParams)
        {
            var data = r.Params is { } raw ? Hex.Format(raw.Raw) : "no data";
            Row("Params", $"{data}  (status {r.ParamsStatus:X2}; V15 never reads 2A here, so it is not decoded)");
        }
        else if (r.Params is not { } p)
        {
            Row("Params", $"refused (status {r.ParamsStatus:X2})");
        }
        else
        {
            PrintParams(p, c, r.ParamsStatus, preview: true);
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

    public static async Task<int> WriteAsync(CliOptions options, CancellationToken ct)
    {
        await using var run = Run.Start(options, ct);
        try
        {
            var reader = new Reader(run.Session);
            var r = await reader.ReadAllAsync(false, ct);
            PrintReader(r.Device);
            if (Writable(r) is not { } before)
            {
                return 1;
            }

            var edited = ParamEdits.Apply(before, r.Capabilities, r.Device, options.Edits);
            var asked = options.Edits.Select(e => ParamEdits.Fields[e.Option]).ToHashSet();
            return await ApplyAsync(run, reader, r, before, edited, asked, options, ct);
        }
        finally
        {
            run.Finish();
        }
    }

    public static async Task<int> RestoreAsync(CliOptions options, CancellationToken ct)
    {
        var file = options.BackupFile ?? throw new ArgumentException("restore needs a backup file");
        var backup = Backup.OfJson(await File.ReadAllTextAsync(file, ct));
        await using var run = Run.Start(options, ct);
        try
        {
            Row("Backup", $"{file}  (saved {backup.Created.ToLocalTime():yyyy-MM-dd HH:mm} by {backup.Tool})");
            var reader = new Reader(run.Session);
            var r = await reader.ReadAllAsync(false, ct);
            PrintReader(r.Device);
            if (Writable(r) is not { } before)
            {
                return 1;
            }

            if (backup.RefusalFor(r.Device) is { } refusal)
            {
                Row("Restore", $"refused: {refusal}");
                return 1;
            }

            if (backup.Params.Length != before.Length)
            {
                Row("Restore", $"refused: the backup has {backup.Params.Length} parameter bytes, the reader sends {before.Length}");
                return 1;
            }

            if (backup.FirmwareDiffers(r.Device))
            {
                Row("Warning", $"the backup comes from firmware {backup.Device.Firmware}, the reader runs {r.Device.Firmware}");
            }

            if (backup.Filters.Length > 0)
            {
                Row("Filters", "saved in the backup, not restored here: 'gatesmith filters --from <backup>' (models 15/16)");
            }

            return await ApplyAsync(run, reader, r, before, new ParamBlock(backup.Params), null, options, ct);
        }
        finally
        {
            run.Finish();
        }
    }

    /// <summary>The parameter block to edit, or null (after saying why) when Gatesmith does not write this reader.</summary>
    internal static ParamBlock? Writable(ReadResult r)
    {
        if (!r.Device.IsKnownModel || r.Capabilities.WritePath == WritePath.Blocked)
        {
            Row("Write", "refused: unknown model. V15 does not write it either");
            return null;
        }

        if (!r.Capabilities.ReadsParams)
        {
            Row("Write", "refused: Z-2 desktop readers are read-only in Gatesmith (V15 writes them from UI defaults)");
            return null;
        }

        if (r.Params is not { } p)
        {
            Row("Write", $"refused: the reader did not give its parameters (status {r.ParamsStatus:X2})");
            return null;
        }

        PrintParams(p, r.Capabilities, r.ParamsStatus, preview: false);
        return p;
    }

    /// <summary>Diff, frame, backup, confirmation, then one write and its read-back.</summary>
    internal static async Task<int> ApplyAsync(
        Run run,
        Reader reader,
        ReadResult r,
        ParamBlock before,
        ParamBlock edited,
        HashSet<string>? asked,
        CliOptions options,
        CancellationToken ct)
    {
        var frame = edited.ToWriteFrame(r.Capabilities, WritePolicy.V15);
        var changes = ParamWrite.Changes(before, frame).ToList();
        if (changes.Count == 0)
        {
            Row("Changes", "none: the reader already holds these values. Nothing sent");
            return 0;
        }

        Row("Changes", string.Empty);
        foreach (var x in changes)
        {
            var note = asked is null || asked.Contains(x.Field) ? string.Empty : "   (not asked: V15's write does this)";
            Field(x.Field, $"{x.Before} -> {x.After}{note}");
        }

        Row("Frame", Hex.Format(frame));
        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        var backupPath = SaveBackup(r, before);
        Row("Backup", backupPath);
        var model = ModelName.V15(r.Device.Model);
        if (!Confirm(options, $"Write {changes.Count} change(s) to {model} on {run.Session.Name}?"))
        {
            Row("Cancelled", "nothing sent");
            return 130;
        }

        run.Session.Note($"write confirmed; backup {Path.GetFileName(backupPath)}");
        var w = await reader.WriteParamsAsync(r.Device, before, edited, WritePolicy.V15, ct);
        return PrintWriteResult(w);
    }

    internal static int PrintWriteResult(ParamWriteResult w)
    {
        Row("Sent", Hex.Format(w.Frame));
        if (!w.Accepted)
        {
            Row("Reply", $"status {w.ReplyStatus:X2}: the reader refused the write. Read it again; it may need master mode");
            return 1;
        }

        Row("Reply", $"status 55, accepted (frame type {w.ReplyFrameType:X2})");
        if (w.After is not { } after)
        {
            Row("Read back", "failed: run 'gatesmith read' to see what the reader holds");
            return 3;
        }

        Row("Read back", Hex.Format(after.Raw));
        foreach (var m in w.Mismatches)
        {
            Field(m.Field, $"wrote {m.Before}, the reader holds {m.After}");
        }

        foreach (var e in w.ChangedElsewhere)
        {
            Field(e.Field, $"{e.Before} -> {e.After}   (outside the write)");
        }

        if (w.Verified)
        {
            Row("Result", "verified: the reader holds what was written");
            return 0;
        }

        Row("Result", "NOT verified: see the fields above. 'gatesmith restore <backup>' writes the old values back");
        return 3;
    }

    internal static string SaveBackup(ReadResult r, ParamBlock p)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gatesmith", "backups");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-model{r.Device.ModelByte}.json");
        var tool = $"gatesmith {Version}";
        var backup = r.Filters is { } f
            ? Backup.Create(r.Device, p, f, tool, DateTimeOffset.Now)
            : Backup.Create(r.Device, p, tool, DateTimeOffset.Now);

        // CreateNew: a backup is never overwritten.
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(backup.ToJson());
        }

        return path;
    }

    internal static bool Confirm(CliOptions options, string question)
    {
        if (options.Yes)
        {
            return true;
        }

        if (Console.IsInputRedirected)
        {
            throw new ArgumentException("no terminal to confirm on: pass --yes, or --dry-run to only look");
        }

        Console.Write($"{question} Type 'yes' to write: ");
        return string.Equals(Console.ReadLine()?.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
    }

    internal static void PrintReader(DeviceInfo d)
    {
        var model = d.IsKnownModel ? ModelName.V15(d.Model) : $"unknown model byte {d.ModelByte:X2}";
        Row("Reader", $"{model} (model {d.ModelByte}), firmware {d.Firmware}    V15 log: VERSION {d.V15VersionText}");
    }

    internal static void PrintParams(ParamBlock p, Capabilities c, byte? status, bool preview)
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
        Optional(p.D4.HasValue, p.Length == 5 ? "d4 (check byte)" : "d4 (unknown)", $"{p.D4:X2}");
        Optional(p.UnusedBitsSet.Length > 0, "Unused bits set", string.Join(", ", p.UnusedBitsSet));

        if (preview && c.ReadsParams && c.WritePath != WritePath.Blocked)
        {
            Row("V15 write", $"{Hex.Format(p.ToWriteFrame(c, WritePolicy.V15))}   (preview only, not sent)");
        }
    }

    internal static void PrintFilters(ReadResult r)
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

    internal static string OnOff(bool on) => on ? "on" : "off";

    internal static void Row(string label, string text) => Console.WriteLine($"{label,-9} {text}");

    internal static void Field(string label, string text) => Console.WriteLine($"  {label,-18} {text}");

    internal static void Optional(bool show, string label, string text)
    {
        if (show)
        {
            Field(label, text);
        }
    }
}
