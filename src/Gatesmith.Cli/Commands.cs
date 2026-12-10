namespace Gatesmith.Cli;

using System.Reflection;
using Gatesmith.Device;
using Gatesmith.Protocol;
using Gatesmith.Transport.Serial;

/// <summary>The CLI commands. Each prints a report and returns an exit code.</summary>
public static class Commands
{
    private static readonly string[] Interfaces = ["Auto", "One TM", "UART / RS-485", "Wiegand"];
    private static readonly string[] CodeTypes = ["Direct transmission", "RdAll", "7UID -> 6UID", "7UID reverse"];

    private static readonly string[] Wiegand =
        ["Factory settings", "Wiegand 26", "Wiegand 34", "Wiegand 42", "Wiegand 50", "Wiegand 58", "Wiegand 34/58"];

    private static readonly string[] WiegandNoParity =
        ["Factory settings", "Wiegand 24", "Wiegand 32", "Wiegand 40", "Wiegand 48", "Wiegand 56", "Wiegand 34/58"];

    internal static string Version =>
        typeof(Commands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "?";

    /// <summary>Show raw bytes, frames and status codes (<c>--technical</c>).</summary>
    internal static bool Technical { get; set; }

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
        try
        {
            return await PrintReadAsync(run, options, ct);
        }
        finally
        {
            run.Finish();
        }
    }

    public static async Task<int> KeysAsync(CliOptions options, CancellationToken ct)
    {
        await using var run = Run.Start(options, ct);
        try
        {
            var slots = await new Reader(run.Session).ReadKeysAsync(ct);
            foreach (var s in slots)
            {
                var name = $"slot {s.Slot,2} (sector {KeySlot.Sector(s.Slot),2}, key {KeySlot.KeyLetter(s.Slot)})";
                if (s.Refused)
                {
                    Console.WriteLine($"{name}: refused, status {s.Status:X2}");
                    Console.WriteLine("  The reader may give keys only in master mode. Stopped at the first refusal.");
                    break;
                }

                var key = options.Reveal ? Hex.Format(s.Key) : "** ** ** ** ** **";
                Console.WriteLine($"{name}: {key}  {s.Kind}");
            }

            return 0;
        }
        finally
        {
            run.Finish();
        }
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

            // Only what 'write' could set here is sent; what still differs is listed before the confirmation.
            var target = new ParamBlock(backup.Params);
            var edits = ParamEdits.Between(before, target, r.Capabilities, r.Device);
            var edited = ParamEdits.Apply(before, r.Capabilities, r.Device, edits);
            return await ApplyAsync(run, reader, r, before, edited, null, options, ct, target);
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
            Row("Write", "refused: unknown model, so its parameter layout is unknown");
            return null;
        }

        if (!r.Capabilities.ReadsParams)
        {
            Row("Write", "refused: Z-2 desktop readers are read-only in Gatesmith");
            return null;
        }

        if (r.Params is not { } p)
        {
            var why = r.ParamsStatus == 0x55
                ? "refused: the parameter reply was too short to decode"
                : "refused: the reader did not give its parameters";
            Row("Write", why);
            TechField("Status", $"{r.ParamsStatus:X2}");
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
        CancellationToken ct,
        ParamBlock? restoring = null)
    {
        var frame = edited.ToWriteFrame(r.Capabilities, WritePolicy.Compatible);
        var changes = ParamWrite.Changes(before, frame).ToList();
        List<ParamChange> left = restoring is null ? [] : NotRestorable(before, frame, restoring);
        if (restoring is not null && NothingToRestore(before, restoring, changes, left) is { } done)
        {
            return done;
        }

        if (left.Count > 0)
        {
            Row("Not restored", "after this write these will still differ from the backup:");
            foreach (var x in left)
            {
                Field(x.Field, $"{x.Before}, the backup has {x.After}");
            }
        }

        if (changes.Count == 0)
        {
            Row("Changes", "none: the reader already holds these values. Nothing sent");
            return 0;
        }

        Row("Changes", string.Empty);
        foreach (var x in changes)
        {
            var note = asked is null || asked.Contains(x.Field) ? string.Empty : "   (not asked: the write always does this)";
            Field(x.Field, $"{x.Before} -> {x.After}{note}");
        }

        TechRow("Frame", Hex.Format(frame));
        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        if (LogStopped(run) || TrySaveBackup(r, before) is not { } backupPath)
        {
            return 1;
        }

        var model = ModelName.Code(r.Device.Model);
        if (!Confirm(options, $"Write {changes.Count} change(s) to {model} on {run.Session.Name}?"))
        {
            Row("Cancelled", "nothing sent");
            return 130;
        }

        run.Session.Note($"write confirmed; backup {Path.GetFileName(backupPath)}");
        if (LogStopped(run))
        {
            return 1;
        }

        var w = await reader.WriteParamsAsync(r.Device, before, edited, WritePolicy.Compatible, ct);
        var code = PrintWriteResult(w);
        if (code != 0 || left.Count == 0)
        {
            return code;
        }

        // A verified restore that could not set every field still leaves the reader different from the backup.
        Row("Restore", "incomplete: the fields under 'Not restored' still differ from the backup");
        return 3;
    }

    /// <summary>
    /// A frame always rewrites some fields (open time 0 becomes 100 ms, dropped bits), so a restore is sent only when
    /// it moves at least one field to the backup's value. Otherwise this says what the reader holds and returns the
    /// exit code (0: it already matches the backup, 1: it differs where this write cannot help); null means send.
    /// </summary>
    internal static int? NothingToRestore(
        ParamBlock before, ParamBlock target, List<ParamChange> changes, List<ParamChange> left)
    {
        if (BringsCloser(changes, left))
        {
            return null;
        }

        var differs = ParamWrite.Differences(before, target).ToList();
        if (differs.Count == 0)
        {
            Row("Changes", "none: the reader already holds the backup's values. Nothing sent");
            return 0;
        }

        Row("Not restored", "this reader's write cannot set these, so nothing is sent:");
        foreach (var x in differs)
        {
            Field(x.Field, $"{x.Before}, the backup has {x.After}");
        }

        return 1;
    }

    /// <summary>True when some field the write changes ends up as the backup has it.</summary>
    internal static bool BringsCloser(List<ParamChange> changes, List<ParamChange> left) =>
        changes.Any(c => left.All(l => l.Field != c.Field));

    /// <summary>Fields where the reader will still differ from <paramref name="target"/> after this frame.</summary>
    internal static List<ParamChange> NotRestorable(ParamBlock before, byte[] frame, ParamBlock target) =>
        ParamWrite.Differences(ParamWrite.ExpectedAfter(before, frame), target).ToList();

    internal static int PrintWriteResult(ParamWriteResult w)
    {
        TechRow("Sent", Hex.Format(w.Frame));
        if (!w.Accepted)
        {
            Row("Reply", "refused: the reader did not accept the write. It may need master mode");
            TechField("Status", $"{w.ReplyStatus:X2}");
            if (w.After is not { } a)
            {
                Row("Read back", $"failed ({w.ReadBackProblem}): cannot confirm nothing changed. Run 'gatesmith read'");
                return 3;
            }

            if (Hex.Format(a.Raw) != Hex.Format(w.Before.Raw))
            {
                Row("Read back", "the parameters changed although the reader refused: run 'gatesmith read'");
                return 3;
            }

            return 1;
        }

        Row("Reply", Technical ? $"accepted (status 55, frame type {w.ReplyFrameType:X2})" : "accepted");
        if (w.After is not { } after)
        {
            Row("Read back", $"failed ({w.ReadBackProblem}): run 'gatesmith read' to see what the reader holds");
            return 3;
        }

        TechRow("Read back", Hex.Format(after.Raw));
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

        Row("Result", "NOT verified: see the fields above. 'gatesmith restore <backup>' writes back what it can");
        return 3;
    }

    /// <summary>Saves the backup and prints its path, or says why not and returns null: nothing is sent then.</summary>
    internal static string? TrySaveBackup(ReadResult r, ParamBlock p)
    {
        try
        {
            var path = SaveBackup(r, p);
            Row("Backup", path);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Row("Write", $"refused: the backup could not be saved ({ex.Message}). Nothing sent");
            return null;
        }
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
        var model = d.IsKnownModel ? ModelName.Code(d.Model) : $"unknown model {d.ModelByte:X2}";
        var detail = Technical ? $"  (model {d.ModelByte}, version {d.VersionText})" : string.Empty;
        Row("Reader", $"{model}, firmware {d.Firmware}{detail}");
    }

    internal static void PrintParams(ParamBlock p, Capabilities c, byte? status, bool preview)
    {
        Row("Params", Technical ? $"{Hex.Format(p.Raw)}  (status {status:X2}, {p.Length} data bytes)" : string.Empty);
        var mode = p.Mode switch
        {
            0 => "reader",
            1 => "protected",
            2 => "your key",
            _ => $"unknown ({p.Mode})",
        };
        Field("Mode", mode + (p.MasterKey ? ", master key" : string.Empty));

        var names = p.WiegandNoParity ? WiegandNoParity : Wiegand;
        var protocol = p.Protocol < c.WiegandCount ? names[p.Protocol] : "unknown";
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
        Optional(Technical && p.D4.HasValue, p.Length == 5 ? "d4 (check byte)" : "d4 (unknown)", $"{p.D4:X2}");
        Optional(Technical && p.UnusedBitsSet.Length > 0, "Unused bits set", string.Join(", ", p.UnusedBitsSet));

        if (Technical && preview && c.ReadsParams && c.WritePath != WritePath.Blocked)
        {
            Row("Preview", $"{Hex.Format(p.ToWriteFrame(c, WritePolicy.Compatible))}   (the write frame, not sent)");
        }
    }

    internal static void PrintFilters(ReadResult r)
    {
        if (r.FiltersStatus is not { } status)
        {
            Row("Filters", "not read for this model and mode (--probe-filters asks anyway)");
            return;
        }

        if (r.Filters is not { } f)
        {
            Row("Filters", status == 0x55 ? Refusal(status) : "refused: enter master mode and read again");
            TechField("Status", $"{status:X2}");
            return;
        }

        var raw = f.Raw;
        Row("Filters", Technical ? Hex.Format(raw[..16]) : string.Empty);
        TechRow(string.Empty, Hex.Format(raw[16..]));
        if (!f.HasValidHeader)
        {
            Field("Layout", "unknown header: not decoded");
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
        if (!r.FiltersReadByDefault)
        {
            Field("Note", "the switch layout is unverified on this model");
        }
    }

    internal static string OnOff(bool on) => on ? "on" : "off";

    /// <summary>Why a read gave no block: a status-55 reply was only too short to decode.</summary>
    internal static string Refusal(byte? status) => status == 0x55 ? "the reply was too short to decode" : "refused";

    /// <summary>Refuses a write while the traffic log is broken: the record of what was sent would be missing.</summary>
    internal static bool LogStopped(Run run)
    {
        if (run.LogProblem is not { } why)
        {
            return false;
        }

        Row("Write", $"refused: the traffic log stopped working ({why}). Nothing sent");
        return true;
    }

    internal static void Row(string label, string text) => Console.WriteLine($"{label,-9} {text}");

    internal static void Field(string label, string text) => Console.WriteLine($"  {label,-18} {text}");

    internal static void TechRow(string label, string text)
    {
        if (Technical)
        {
            Row(label, text);
        }
    }

    internal static void TechField(string label, string text) => Optional(Technical, label, text);

    internal static void Optional(bool show, string label, string text)
    {
        if (show)
        {
            Field(label, text);
        }
    }

    private static async Task<int> PrintReadAsync(Run run, CliOptions options, CancellationToken ct)
    {
        var r = await new Reader(run.Session).ReadAllAsync(options.ProbeParams, options.ProbeFilters, ct);
        var c = r.Capabilities;
        PrintReader(r.Device);

        if (!c.ReadsParams && r.ParamsStatus is null)
        {
            Row("Params", "not read on Z-2 desktop readers (--probe-params asks anyway)");
        }
        else if (!c.ReadsParams)
        {
            var data = r.Params is { } raw ? Hex.Format(raw.Raw) : "no data";
            Row("Params", $"{data}  (status {r.ParamsStatus:X2}; not decoded: the layout is unknown on this model)");
        }
        else if (r.Params is not { } p)
        {
            Row("Params", Refusal(r.ParamsStatus));
            TechField("Status", $"{r.ParamsStatus:X2}");
        }
        else
        {
            PrintParams(p, c, r.ParamsStatus, preview: true);
        }

        PrintFilters(r);
        return 0;
    }
}
