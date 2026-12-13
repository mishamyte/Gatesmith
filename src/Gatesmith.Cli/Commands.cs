namespace Gatesmith.Cli;

using System.Reflection;
using Gatesmith.Device;
using Gatesmith.Protocol;
using Gatesmith.Transport.Serial;

/// <summary>The CLI commands. Each prints a report and returns an exit code.</summary>
public static class Commands
{
    /// <summary>
    /// The width of a row's label under a heading: the longest caption of a parameter field or a filter switch, so
    /// every list of fields and changes lines up. A label that is not a caption must stay within it.
    /// </summary>
    internal static readonly int FieldWidth = Enum.GetValues<ParamField>().Select(ParamFields.Caption)
        .Concat(FilterFields.All.Select(FilterFields.Caption))
        .Max(c => c.Length);

    private static readonly string[] Interfaces = ["Auto", "One TM", "UART / RS-485", "Wiegand"];
    private static readonly string[] CodeTypes = ["Direct transmission", "RdAll", "7UID -> 6UID", "7UID reverse"];

    internal static string Version =>
        typeof(Commands).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "?";

    /// <summary>Show raw bytes, frames and status codes (<c>--technical</c>).</summary>
    internal static bool Technical { get; set; }

    /// <summary>
    /// Gets or sets the record of this run's session. Set once the port is picked, before it opens; it records the
    /// reads, refusals, writes and, last, how the run ended.
    /// </summary>
    internal static SessionRecorder? Journal { get; set; }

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
        run.Steps.ReaderRead(r);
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
            Row("Params", r.ParamsStatus == Status.Ok ? "the reply was too short to decode" : "refused");
            TechField("Status", $"{r.ParamsStatus:X2}");
        }
        else
        {
            PrintParams(p, c, r.ParamsStatus, preview: true);
        }

        PrintFilters(r);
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
                Console.WriteLine("  The reader may give keys only in master mode. Stopped at the first refusal.");
                break;
            }

            var key = options.Reveal ? Hex.Format(s.Key) : "** ** ** ** ** **";
            Console.WriteLine($"{name}: {key}  {s.Kind}");
        }

        return 0;
    }

    public static async Task<int> WriteAsync(CliOptions options, CancellationToken ct)
    {
        await using var run = Run.Start(options, ct);
        var reader = new Reader(run.Session);
        var r = await reader.ReadAllAsync(false, ct);
        run.Steps.ReaderRead(r);
        PrintReader(r.Device);
        if (Writable(r) is not { } before)
        {
            return 1;
        }

        var edited = ParamOptions.Apply(before, r.Device, options.Edits);
        var asked = options.Edits.Select(e => ParamOptions.Fields[e.Option]).ToHashSet();
        return await ApplyAsync(run, reader, r, before, edited, asked, options, ct);
    }

    public static async Task<int> RestoreAsync(CliOptions options, CancellationToken ct)
    {
        var file = options.BackupFile ?? throw new ArgumentException("restore needs a backup file");
        var backup = Backup.OfJson(await File.ReadAllTextAsync(file, ct));
        await using var run = Run.Start(options, ct);
        Row("Backup", $"{file}  (saved {backup.Created.ToLocalTime():yyyy-MM-dd HH:mm} by {backup.Tool})");
        var reader = new Reader(run.Session);
        var r = await reader.ReadAllAsync(false, ct);
        run.Steps.ReaderRead(r);
        PrintReader(r.Device);
        if (Writable(r) is not { } before)
        {
            return 1;
        }

        if (backup.ParamsRefusalFor(r.Device, before.Length) is { } refusal)
        {
            Refuse("Restore", refusal);
            return 1;
        }

        if (backup.Match(r.Device) == BackupMatch.OtherFirmware)
        {
            Row("Warning", $"the backup comes from firmware {backup.Device.Firmware}, the reader runs {r.Device.Firmware}");
        }

        if (backup.Filters.Length > 0)
        {
            Row("Filters", "saved in the backup, not restored here: 'gatesmith filters --from <backup>' (models 15/16)");
        }

        // Only what 'write' could set here is sent; what still differs is listed before the confirmation.
        var target = new ParamBlock(backup.Params);
        var edits = ParamEdits.Between(r.Device, before, target);
        var edited = ParamEdits.Apply(r.Device, before, edits);
        var frame = edited.ToWriteFrame(r.Capabilities, WritePolicy.Compatible);
        if (NothingToRestore(before, frame, target) is { } done)
        {
            return done;
        }

        var left = ParamWrite.NotRestorable(before, frame, target).ToList();
        return await ApplyAsync(run, reader, r, before, edited, null, options, ct, left);
    }

    /// <summary>The parameter block to edit, or null (after saying why) when Gatesmith does not write this reader.</summary>
    internal static ParamBlock? Writable(ReadResult r)
    {
        if (r.Device.Model is null || r.Capabilities.WritePath == WritePath.Blocked)
        {
            Refuse("Write", "unknown model, so its parameter layout is unknown");
            return null;
        }

        if (!r.Capabilities.ReadsParams)
        {
            var instead = r.Capabilities.MakesCards
                ? " ('filters' makes a parameters card)"
                : string.Empty;
            Refuse("Write", $"a Z-2 desktop reader takes no parameter writes{instead}");
            return null;
        }

        if (r.Params is not { } p)
        {
            var why = r.ParamsRead == BlockRead.TooShort
                ? "the parameter reply was too short to decode"
                : "the reader did not give its parameters";
            Refuse("Write", why);
            TechField("Status", $"{r.ParamsStatus:X2}");
            return null;
        }

        PrintParams(p, r.Capabilities, r.ParamsStatus, preview: false);
        return p;
    }

    /// <summary>
    /// Diff, frame, backup, confirmation, then one write and its read-back. For a restore, <paramref name="notRestored"/>
    /// lists the fields that will still differ from the backup after this write.
    /// </summary>
    internal static async Task<int> ApplyAsync(
        Run run,
        Reader reader,
        ReadResult r,
        ParamBlock before,
        ParamBlock edited,
        HashSet<ParamField>? asked,
        CliOptions options,
        CancellationToken ct,
        IReadOnlyList<ParamChange>? notRestored = null)
    {
        var frame = edited.ToWriteFrame(r.Capabilities, WritePolicy.Compatible);
        var changes = ParamWrite.Changes(before, frame).ToList();
        IReadOnlyList<ParamChange> left = notRestored ?? [];
        PrintNotRestored("after this write these will still differ from the backup:", left);

        if (changes.Count == 0)
        {
            Row("Changes", "none: the reader already holds these values. Nothing sent");
            return 0;
        }

        Row("Changes", string.Empty);
        foreach (var x in changes)
        {
            var note = asked is null || asked.Contains(x.Field) ? string.Empty : "   (not asked: the write always does this)";
            Field(x.Caption, $"{x.BeforeText} -> {x.AfterText}{note}");
        }

        TechRow("Frame", Hex.Format(frame));
        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        var question = $"Write {changes.Count} change(s) to {ModelName.Of(r.Device)} on {run.Session.Name}?";
        if (ArmWrite(run, r, before, options, question, "write confirmed") is { } stop)
        {
            return stop;
        }

        var kind = notRestored is null ? WriteKind.Params : WriteKind.Restore;
        var write = reader.WriteParamsAsync(r.Device, before, edited, WritePolicy.Compatible, ct);
        var w = await run.Steps.RecordWriteAsync(kind, changes, frame, write);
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
    internal static int? NothingToRestore(ParamBlock before, byte[] frame, ParamBlock target)
    {
        if (ParamWrite.BringsCloser(before, frame, target))
        {
            return null;
        }

        var differs = ParamWrite.Differences(before, target).ToList();
        if (differs.Count == 0)
        {
            Row("Changes", "none: the reader already holds the backup's values. Nothing sent");
            return 0;
        }

        PrintNotRestored("this reader's write cannot set these, so nothing is sent:", differs);
        Journal?.Refused("this reader's write cannot set the fields that differ from the backup");
        return 1;
    }

    internal static int PrintWriteResult(ParamWriteResult w)
    {
        TechRow("Sent", Hex.Format(w.Frame));
        if (IsRefused(w.Outcome))
        {
            const string changed = "the parameters changed although the reader refused: run 'gatesmith read'";
            return PrintRefused(w.ReplyStatus, w.Outcome, w.ReadBackProblem, changed);
        }

        Row("Reply", Technical ? $"accepted (status 55, frame type {w.ReplyFrameType:X2})" : "accepted");
        if (w.After is not { } after)
        {
            ReadBackFailed(w.ReadBackProblem);
            return ExitCode(w.Outcome);
        }

        TechRow("Read back", Hex.Format(after.Raw));
        foreach (var m in w.Mismatches)
        {
            Field(m.Caption, $"wrote {m.BeforeText}, the reader holds {m.AfterText}");
        }

        foreach (var e in w.ChangedElsewhere)
        {
            Field(e.Caption, $"{e.BeforeText} -> {e.AfterText}   (outside the write)");
        }

        var result = w.Outcome == WriteOutcome.Verified
            ? "verified: the reader holds what was written"
            : "NOT verified: see the fields above. 'gatesmith restore <backup>' writes back what it can";
        Row("Result", result);
        return ExitCode(w.Outcome);
    }

    /// <summary>The reader said no: what its read-back shows is in the outcome.</summary>
    internal static bool IsRefused(WriteOutcome outcome) =>
        outcome is WriteOutcome.Refused or WriteOutcome.RefusedButChanged or WriteOutcome.RefusedUnchecked;

    /// <summary>A refused write and what its read-back shows; returns the outcome's exit code.</summary>
    internal static int PrintRefused(byte status, WriteOutcome outcome, string? problem, string changed)
    {
        Row("Reply", "refused: the reader did not accept the write. It may need master mode");
        TechField("Status", $"{status:X2}");
        if (outcome == WriteOutcome.RefusedUnchecked)
        {
            Row("Read back", $"failed ({problem}): cannot confirm nothing changed. Run 'gatesmith read'");
        }
        else if (outcome == WriteOutcome.RefusedButChanged)
        {
            Row("Read back", changed);
        }

        return ExitCode(outcome);
    }

    /// <summary>An accepted write whose read-back failed: written but not verified.</summary>
    internal static void ReadBackFailed(string? problem) =>
        Row("Read back", $"failed ({problem}): run 'gatesmith read' to see what the reader holds");

    /// <summary>
    /// The last steps before a write: a working traffic log and session record, a saved backup, the user's yes, a
    /// note in the log. Returns the exit code to stop with, or null to send. Once sending starts, the session refuses
    /// the write if the log fails.
    /// </summary>
    internal static int? ArmWrite(Run run, ReadResult r, ParamBlock backup, CliOptions options, string question, string note)
    {
        if (LogStopped(run) || TrySaveBackup(run, r, backup) is not { } backupPath)
        {
            return 1;
        }

        return ConfirmWrite(run, options, question, $"{note}; backup {Path.GetFileName(backupPath)}");
    }

    /// <summary>
    /// <see cref="ArmWrite"/> for a write with nothing to back up (a parameters card) or whose backup was saved before
    /// (a resumed update): a working log and record, the user's yes, a note. The exit code to stop with, or null.
    /// </summary>
    internal static int? ConfirmWrite(Run run, CliOptions options, string question, string note)
    {
        if (LogStopped(run))
        {
            return 1;
        }

        if (!Confirm(options, question))
        {
            Row("Cancelled", "nothing sent");
            return 130;
        }

        run.Session.Note(note);
        return null;
    }

    /// <summary>
    /// Saves the backup in the session folder and prints its path, or says why not and returns null: nothing is sent
    /// then. A backup never overwrites a file.
    /// </summary>
    internal static string? TrySaveBackup(Run run, ReadResult r, ParamBlock p)
    {
        var tool = $"gatesmith {Version}";
        var backup = Backup.Create(r.Device, p, r.Filters, tool, DateTimeOffset.Now);
        try
        {
            var path = run.Steps.SaveBackup(backup);
            Row("Backup", path);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The message says whether the backup could not be saved or the session record stopped.
            Refuse("Write", $"{ex.Message}. Nothing sent");
            return null;
        }
    }

    /// <summary>
    /// The exit code for a write's outcome: 0 verified (or automatic setup applied), 1 refused with nothing written,
    /// otherwise 3.
    /// </summary>
    internal static int ExitCode(WriteOutcome outcome) => outcome switch
    {
        WriteOutcome.Verified or WriteOutcome.Applied => 0,
        WriteOutcome.Refused => 1,
        _ => 3,
    };

    /// <summary>Prints a refusal and notes it in the session.</summary>
    internal static void Refuse(string label, string why)
    {
        Row(label, $"refused: {why}");
        Journal?.Refused(why);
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
        var model = d.Model is { } m ? ModelName.Code(m) : $"unknown model {d.ModelByte:X2}";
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

        var protocol = p.Protocol switch
        {
            0 => "Factory settings",
            _ when p.Protocol < c.WiegandCount && ParamFields.WiegandBits(p.Protocol, p.WiegandNoParity) is { } bits =>
                "Wiegand " + bits,
            _ => "unknown",
        };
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

    /// <summary>
    /// Why the filters are missing. A refusal is the firmware's where <see cref="ReadResult.FirmwareRefusesFilters"/>
    /// says so and calls for master mode where <see cref="ReadResult.FiltersNeedMasterMode"/> does; any other refusal
    /// answered a probe, which proves nothing.
    /// </summary>
    internal static string MissingFilters(ReadResult r) => r.FiltersRead switch
    {
        BlockRead.NotSent => "not read for this model and mode (--probe-filters asks anyway)",
        BlockRead.TooShort => "the reply was too short to decode",
        BlockRead.Unanswered => "no usable reply: read again to see them",
        _ when r.FirmwareRefusesFilters => "refused by this firmware, in master mode too: 1.6.13 and newer give them",
        _ when r.FiltersNeedMasterMode => "refused: enter master mode and read again",
        _ => "refused: this reader may not give them, or not in this mode",
    };

    internal static void PrintFilters(ReadResult r)
    {
        if (r.Filters is not { } f)
        {
            Row("Filters", MissingFilters(r));
            Optional(Technical && r.FiltersStatus.HasValue, "Status", $"{r.FiltersStatus:X2}");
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

        var s = f.Decode(r.Capabilities.FilterLayout);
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
            Field("Note", "OTP1, OTP2, OTP2+, MF3, Zero, SmKey and SmKey+ are mapped on hardware; the rest is not");
        }
    }

    internal static string OnOff(bool on) => on ? "on" : "off";

    /// <summary>
    /// Refuses a write while the session record or the traffic log is broken (<see cref="Session.LogFailure"/>, which
    /// the session itself refuses on): the record of what was sent would be missing.
    /// </summary>
    internal static bool LogStopped(Run run)
    {
        var why = run.Steps.Failure is { } steps ? $"the session record stopped ({ErrorText.Short(steps)})"
            : run.Session.LogFailure is { } log ? $"the traffic log is not working ({ErrorText.Short(log)})"
            : null;
        if (why is null)
        {
            return false;
        }

        Refuse("Write", $"{why}. Nothing sent");
        return true;
    }

    internal static void Row(string label, string text) => Console.WriteLine($"{label,-9} {text}");

    /// <summary>A row under a heading, its label padded to <see cref="FieldWidth"/>.</summary>
    internal static void Field(string label, string text) =>
        Console.WriteLine($"  {label.PadRight(FieldWidth)} {text}");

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

    /// <summary>Lists fields that differ from the backup under a heading; prints nothing when there are none.</summary>
    private static void PrintNotRestored(string heading, IReadOnlyCollection<ParamChange> fields)
    {
        if (fields.Count == 0)
        {
            return;
        }

        Row("Not restored", heading);
        foreach (var x in fields)
        {
            Field(x.Caption, $"{x.BeforeText}, the backup has {x.AfterText}");
        }
    }
}
