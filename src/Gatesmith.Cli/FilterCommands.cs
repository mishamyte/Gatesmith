namespace Gatesmith.Cli;

using Gatesmith.Device;
using Gatesmith.Protocol;
using static Gatesmith.Cli.Commands;

/// <summary>
/// The <c>filters</c> command: Set filter, as switches (with a backup, a diff and a read-back) or automatic setup; on a
/// Z-2 desktop reader, a parameters card.
/// </summary>
public static class FilterCommands
{
    /// <summary>
    /// Follows the filters' row, which names the firmware (<see cref="ReadResult.FirmwareRefusesFilters"/>).
    /// </summary>
    private const string FirmwareRefusesAuto = "this firmware refuses automatic setup too";

    public static async Task<int> FiltersAsync(CliOptions options, CancellationToken ct)
    {
        var source = options.BackupFile is { } file ? Backup.OfJson(await File.ReadAllTextAsync(file, ct)) : null;
        await using var run = Run.Start(options, ct);
        var reader = new Reader(run.Session);

        // The usual reads; with --auto also 2B (read-only) so the backup and the comparison have the block.
        var r = await reader.ReadAllAsync(options.Auto, ct);
        run.Steps.ReaderRead(r);
        PrintReader(r.Device);
        PrintFilters(r);

        var filtersRead = r.FiltersReadByDefault && r.Filters is { HasValidHeader: true };
        var plan = FilterPlan.Decide(new FilterPlanInput(r.Device, options.Auto, filtersRead));
        switch (plan.Path)
        {
            case FilterWritePath.AutoSet when !options.Auto:
                var refusal = r.FirmwareRefusesFilters
                    ? $"{FirmwareRefusesAuto}; --auto tries anyway"
                    : $"{plan.Reason}, and what automatic setup changes is not fully known. Pass --auto to run it";
                Refuse("Set filter", refusal);
                return 1;
            case FilterWritePath.AutoSet:
                return await AutoSetAsync(run, reader, r, plan, options, ct);
            case FilterWritePath.Tlv when r.Filters is { } before:
                return await TlvAsync(run, reader, r, before, source, options, ct);
            case FilterWritePath.ParametersCard when CardRefusal(options) is { } why:
                Refuse("Set filter", why);
                return 1;
            case FilterWritePath.ParametersCard:
                return await CardAsync(run, reader, r, options, ct);
            default:
                Refuse("Set filter", plan.Reason);
                return 1;
        }
    }

    /// <summary>Prints what a TLV filter write did and returns the exit code.</summary>
    internal static int PrintFilterWriteResult(FilterWriteResult w)
    {
        TechRow("Sent", Hex.Format(w.Frame));
        if (IsRefused(w.Outcome))
        {
            const string changed = "the filters changed although the reader refused: run 'gatesmith read --probe-filters'";
            return PrintRefused(w.ReplyStatus, w.Outcome, w.ReadBackProblem, changed);
        }

        Row("Reply", "accepted");
        if (w.After is not { } after)
        {
            ReadBackFailed(w.ReadBackProblem);
            return ExitCode(w.Outcome);
        }

        TechRow("Read back", Hex.Format(after.Raw[..16]));
        TechRow(string.Empty, Hex.Format(after.Raw[16..]));
        foreach (var m in w.Mismatches)
        {
            Field(m.Caption, $"sent {m.BeforeText}, the reader holds {m.AfterText}");
        }

        var result = w.Outcome == WriteOutcome.Verified
            ? "verified: the reader holds the switches sent"
            : "NOT verified: see above. 'gatesmith filters --from <backup>' writes the old switches back";
        Row("Result", result);
        return ExitCode(w.Outcome);
    }

    /// <summary>
    /// Prints what automatic setup did and returns the exit code; <paramref name="firmwareRefuses"/> is
    /// <see cref="ReadResult.FirmwareRefusesFilters"/> of the read before it.
    /// </summary>
    internal static int PrintAutoSetResult(AutoSetResult a, FilterLayout layout, bool firmwareRefuses)
    {
        TechRow("Sent", Hex.Format(a.Frame));
        Row("Reply", AutoSetReply(a.Accepted, firmwareRefuses));
        TechField("Status", $"{a.ReplyStatus:X2}");
        if (a.Before is { } b && a.After is { } f)
        {
            if (b.Raw.AsSpan().SequenceEqual(f.Raw))
            {
                Row("Filters", "unchanged");
            }
            else
            {
                TechRow("Before", Hex.Format(b.Raw));
                TechRow("After", Hex.Format(f.Raw));

                // Switches are decoded only from blocks with the AA 55 header (B §2.1).
                var decodable = b.HasValidHeader && f.HasValidHeader;
                var switches = decodable
                    ? FilterPlan.Changes(b.Decode(layout), f.Decode(layout)).ToList()
                    : [];
                foreach (var x in switches)
                {
                    Field(x.Caption, $"{x.BeforeText} -> {x.AfterText}");
                }

                var before = b.Raw;
                var after = f.Raw;
                var bytes = Enumerable.Range(0, 32).Where(i => before[i] != after[i])
                    .Select(i => $"0x{i:X2} {before[i]:X2}->{after[i]:X2}");
                var list = string.Join(", ", bytes);
                if (!decodable)
                {
                    Field("Switches", "not decoded: a block has no AA 55 header; the bytes changed");
                }
                else if (switches.Count == 0)
                {
                    Field("Switches", "none changed; only internal bytes did");
                }

                TechField("Bytes", list);
            }
        }
        else
        {
            var which = (a.Before, a.After) switch
            {
                (null, null) => "before and after",
                (null, _) => "before",
                _ => "after",
            };
            Row("Filters", $"not readable {which}: the effect cannot be shown");
            if (a.After is null)
            {
                Field("Read back", $"failed ({a.ReadBackProblem})");
            }
        }

        return ExitCode(a.Outcome);
    }

    /// <summary>The reply to automatic setup: a refusal names the firmware only where it gives no filters.</summary>
    internal static string AutoSetReply(bool accepted, bool firmwareRefuses) => (accepted, firmwareRefuses) switch
    {
        (true, _) => "accepted",
        (false, true) => $"refused: {FirmwareRefusesAuto}",
        _ => "refused: it may need master mode",
    };

    /// <summary>Why the options make no parameters card on a Z-2, or null when they do.</summary>
    internal static string? CardRefusal(CliOptions options) => options switch
    {
        { BackupFile: not null } => "a parameters card is made from switches, not from a backup",
        { Auto: true } => "a Z-2 has no automatic setup: leave out --auto to make a parameters card",
        _ => null,
    };

    /// <summary>Prints what a parameters card's codes did and returns the exit code.</summary>
    internal static int PrintCardResult(ParametersCardResult c)
    {
        TechRow("Sent", $"{c.Accepted} of {c.Codes.Length} codes accepted");
        if (c.Armed)
        {
            Row("Reply", "every code accepted: the Z-2's light turns yellow");
            Row("Next", "show the Z-2 a key card made with the same Object card, or an old parameters card, and wait");
            Row(string.Empty, "for red; then, with the reader in protected mode, show it the Object card and, within");
            Row(string.Empty, "about 15 s, the parameters card");
            Row("Result", "nothing to read back here: read the reader after it took the card");
            return ExitCode(c.Outcome);
        }

        if (c.NeedsObjectCard)
        {
            Row("Reply", "refused: the Z-2 has no Object card registered (it forgets it when it loses power)");
            Row("Next", "show the Z-2 the Object card, then run this again");
        }
        else
        {
            Row("Reply", $"refused: the Z-2 did not accept code {c.Accepted + 1} of {c.Codes.Length}");
        }

        TechField("Code", $"{c.RefusedCode.GetValueOrDefault():X2}");
        TechField("Status", $"{c.ReplyStatus:X2}");
        if (c.Outcome == WriteOutcome.RefusedUnchecked)
        {
            Row("Note", "earlier codes were accepted, so the Z-2 may wait for a card with only part of the switches:");
            Row(string.Empty, "show it no card until a run has every code accepted");
        }

        return ExitCode(c.Outcome);
    }

    private static async Task<int> TlvAsync(
        Run run,
        Reader reader,
        ReadResult r,
        FilterBlock before,
        Backup? source,
        CliOptions options,
        CancellationToken ct)
    {
        var layout = r.Capabilities.FilterLayout;
        var current = before.Decode(layout);
        FilterSet edited;
        HashSet<FilterField>? asked;
        if (source is not null)
        {
            if (source.RefusalFor(r.Device) is { } refusal)
            {
                Refuse("Set filter", refusal);
                return 1;
            }

            var saved = source.Filters.Length == 32 ? new FilterBlock(source.Filters) : null;
            if (saved is not { HasValidHeader: true })
            {
                Refuse("Set filter", "the backup holds no readable filter block");
                return 1;
            }

            edited = saved.Decode(layout).WithInterlocks();
            asked = null;
        }
        else
        {
            (edited, asked) = FilterEdits.Apply(current, options.Edits);
        }

        var changes = FilterPlan.Changes(current, edited).ToList();
        if (changes.Count == 0)
        {
            Row("Changes", "none: the reader already holds these switches. Nothing sent");
            return 0;
        }

        Row("Changes", string.Empty);
        foreach (var x in changes)
        {
            var note = asked is null || asked.Contains(x.Field) ? string.Empty : "   (not asked: follows from the other switches)";
            Field(x.Caption, $"{x.BeforeText} -> {x.AfterText}{note}");
        }

        if (!edited.Filter1 && !edited.Filter2)
        {
            Row("Note", "Filter 1 is not sent: with Filter 2 off the reader decides Filter 1");
        }

        var frame = FilterWrite.Tlv(edited);
        TechRow("Frame", Hex.Format(frame));
        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        var question = $"Write {changes.Count} filter change(s) to {ModelName.Of(r.Device)} on {run.Session.Name}?";
        if (Arm(run, r, options, question, "filter write confirmed") is { } stop)
        {
            return stop;
        }

        var kind = source is null ? WriteKind.Filters : WriteKind.FiltersRestore;
        var w = await run.Steps.RecordWriteAsync(kind, changes, frame, reader.WriteFiltersAsync(r.Device, before, edited, ct));
        return PrintFilterWriteResult(w);
    }

    private static async Task<int> AutoSetAsync(
        Run run,
        Reader reader,
        ReadResult r,
        FilterWritePlan plan,
        CliOptions options,
        CancellationToken ct)
    {
        Row("Set filter", $"automatic setup: {plan.Reason}");
        Row("Warning", "what automatic setup changes is not fully known; filters are read before and after");
        if (r.FirmwareRefusesFilters)
        {
            Row("Note", FirmwareRefusesAuto);
        }

        TechRow("Frame", Hex.Format(Requests.FilterAutoSet()));
        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        if (r.Capabilities.FilterWrite != FilterWriteKind.Tlv)
        {
            Row("Note", "no backup can undo automatic setup on this reader: its filters cannot be written back");
        }

        var question = $"Run automatic filter setup on {ModelName.Of(r.Device)} on {run.Session.Name}?";
        if (Arm(run, r, options, question, "2C 00 confirmed") is { } stop)
        {
            return stop;
        }

        var frame = Requests.FilterAutoSet();
        var a = await run.Steps.RecordWriteAsync(frame, reader.AutoSetFiltersAsync(r.Device, ct));
        return PrintAutoSetResult(a, r.Capabilities.FilterLayout, r.FirmwareRefusesFilters);
    }

    /// <summary>
    /// A parameters card: the Z-2 is sent the switches' codes and writes them on the next key card made with its Object
    /// card, or old parameters card, shown to it. The Z-2's state cannot be read, so nothing is backed up or read back;
    /// the reader that takes the card shows the result.
    /// </summary>
    private static async Task<int> CardAsync(
        Run run, Reader reader, ReadResult r, CliOptions options, CancellationToken ct)
    {
        var card = FilterEdits.Card(options.Edits);
        var holds = FilterWrite.CardResult(card);
        Row("Card", "a parameters card: the Z-2 writes these switches on the next key card made with its Object card");
        foreach (var f in FilterFields.OnCard)
        {
            var note = holds.Get(f) == FilterSet.Default.Get(f) ? string.Empty : "   (not the factory setting)";
            var needs = FilterWrite.CardAllows(card, f) ? string.Empty : "   (needs OTP 2)";
            Field(FilterFields.Caption(f), $"{OnOff(holds.Get(f))}{needs}{note}");
        }

        TechRow("Codes", Hex.Format(FilterWrite.CardCodes(card)));
        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        var question = $"Make a parameters card on {ModelName.Of(r.Device)} on {run.Session.Name}?";
        if (ConfirmWrite(run, options, question, "parameters card confirmed") is { } stop)
        {
            return stop;
        }

        try
        {
            var c = await run.Steps.RecordWriteAsync(reader.ArmParametersCardAsync(r.Device, card, ct), card);
            return PrintCardResult(c);
        }
        catch (DeviceException e) when (e.Code == ErrorCode.WriteUnconfirmed)
        {
            Row("Reply", "no confirmed answer, and the codes are not sent again");
            TechField("Error", e.Message);
            Row("Next", "the Z-2 may wait for a card with only part of the switches: run this again, and show the Z-2");
            Row(string.Empty, "no card until a run has every code accepted");
            return 3;
        }
    }

    /// <summary><see cref="ArmWrite"/> with the parameter block as the backup; without one the write is refused.</summary>
    private static int? Arm(Run run, ReadResult r, CliOptions options, string question, string note)
    {
        if (r.Params is not { } p)
        {
            Refuse("Set filter", "no parameter block to back up");
            return 1;
        }

        return ArmWrite(run, r, p, options, question, note);
    }
}
