namespace Gatesmith.Cli;

using Gatesmith.Device;
using Gatesmith.Protocol;
using static Gatesmith.Cli.Commands;

/// <summary>The <c>filters</c> command: Set filter, with a backup, a diff and a read-back.</summary>
public static class FilterCommands
{
    public static async Task<int> FiltersAsync(CliOptions options, CancellationToken ct)
    {
        var source = options.BackupFile is { } file ? Backup.OfJson(await File.ReadAllTextAsync(file, ct)) : null;
        await using var run = Run.Start(options, ct);
        var reader = new Reader(run.Session);

        // The usual reads; with --auto also 2B (read-only) so the backup and the comparison have the block.
        var r = await reader.ReadAllAsync(options.Auto, ct);
        Journal?.ReaderRead(r);
        PrintReader(r.Device);
        PrintFilters(r);

        var filtersRead = r.FiltersReadByDefault && r.Filters is { HasValidHeader: true };
        var plan = FilterPlan.Decide(r.Device, r.Capabilities, options.Auto, filtersRead);
        switch (plan.Path)
        {
            case FilterWritePath.AutoSet when !options.Auto:
                Refuse("Set filter", $"{plan.Reason}, and what automatic setup changes is not fully known. Pass --auto to run it");
                return 1;
            case FilterWritePath.AutoSet:
                return await AutoSetAsync(run, reader, r, plan, options, ct);
            case FilterWritePath.Tlv when r.Filters is { } before:
                return await TlvAsync(run, reader, r, before, source, options, ct);
            default:
                Refuse("Set filter", plan.Reason);
                return 1;
        }
    }

    /// <summary>Prints what a TLV filter write did and returns the exit code.</summary>
    internal static int PrintFilterWriteResult(FilterWriteResult w)
    {
        TechRow("Sent", Hex.Format(w.Frame));
        if (!w.Accepted)
        {
            const string changed = "the filters changed although the reader refused: run 'gatesmith read --probe-filters'";
            PrintRefused(w.ReplyStatus, w.After is not null, w.NothingWritten, w.ReadBackProblem, changed);
            return ExitCode(w.Outcome);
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
            Field(m.Field, $"sent {m.Before}, the reader holds {m.After}");
        }

        var result = w.Verified
            ? "verified: the reader holds the switches sent"
            : "NOT verified: see above. 'gatesmith filters --from <backup>' writes the old switches back";
        Row("Result", result);
        return ExitCode(w.Outcome);
    }

    /// <summary>Prints what automatic setup did and returns the exit code.</summary>
    internal static int PrintAutoSetResult(AutoSetResult a, bool zeroInverted)
    {
        TechRow("Sent", Hex.Format(a.Frame));
        Row("Reply", a.Accepted ? "accepted" : "refused: it may need master mode");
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
                    ? FilterPlan.Changes(b.Decode(zeroInverted), f.Decode(zeroInverted)).ToList()
                    : [];
                foreach (var x in switches)
                {
                    Field(x.Field, $"{x.Before} -> {x.After}");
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

        // An accepted setup whose result could not be read is "written but not verified"; a refused one is "nothing
        // written" only when nothing shows it changed the filters (AutoSetResult.NothingWritten).
        return ExitCode(a.Outcome);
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
        var zeroInverted = r.Capabilities.ZeroInverted;
        var current = before.Decode(zeroInverted);
        FilterSet edited;
        HashSet<string>? asked;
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

            edited = saved.Decode(zeroInverted).WithInterlocks();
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
            Field(x.Field, $"{x.Before} -> {x.After}{note}");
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

        var question = $"Write {changes.Count} filter change(s) to {ModelName.Code(r.Device.Model)} on {run.Session.Name}?";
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

        var question = $"Run automatic filter setup on {ModelName.Code(r.Device.Model)} on {run.Session.Name}?";
        if (Arm(run, r, options, question, "2C 00 confirmed") is { } stop)
        {
            return stop;
        }

        var frame = Requests.FilterAutoSet();
        var a = await run.Steps.RecordWriteAsync(frame, reader.AutoSetFiltersAsync(r.Device, ct));
        return PrintAutoSetResult(a, r.Capabilities.ZeroInverted);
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
