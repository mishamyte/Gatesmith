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
        try
        {
            var reader = new Reader(run.Session);

            // The usual reads; with --auto also 2B (read-only) so the backup and the comparison have the block.
            var r = await reader.ReadAllAsync(options.Auto, ct);
            PrintReader(r.Device);
            PrintFilters(r);

            var filtersRead = r.FiltersReadByDefault && r.Filters is { HasValidHeader: true };
            var plan = FilterPlan.Decide(r.Device, r.Capabilities, options.Auto, filtersRead);
            switch (plan.Path)
            {
                case FilterWritePath.AutoSet when !options.Auto:
                    Row("Set filter", $"refused: {plan.Reason}, and what automatic setup changes is not fully known. Pass --auto to run it");
                    return 1;
                case FilterWritePath.AutoSet:
                    return await AutoSetAsync(run, reader, r, plan, options, ct);
                case FilterWritePath.Tlv when r.Filters is { } before:
                    return await TlvAsync(run, reader, r, before, source, options, ct);
                default:
                    Row("Set filter", $"refused: {plan.Reason}");
                    return 1;
            }
        }
        finally
        {
            run.Finish();
        }
    }

    /// <summary>Prints what a TLV filter write did and returns the exit code.</summary>
    internal static int PrintFilterWriteResult(FilterWriteResult w)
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
                Row("Read back", "the filters changed although the reader refused: run 'gatesmith read --probe-filters'");
                return 3;
            }

            return 1;
        }

        Row("Reply", "accepted");
        if (w.After is not { } after)
        {
            Row("Read back", $"failed ({w.ReadBackProblem}): run 'gatesmith read' to see what the reader holds");
            return 3;
        }

        TechRow("Read back", Hex.Format(after.Raw[..16]));
        TechRow(string.Empty, Hex.Format(after.Raw[16..]));
        foreach (var m in w.Mismatches)
        {
            Field(m.Field, $"sent {m.Before}, the reader holds {m.After}");
        }

        if (w.Verified)
        {
            Row("Result", "verified: the reader holds the switches sent");
            return 0;
        }

        Row("Result", "NOT verified: see above. 'gatesmith filters --from <backup>' writes the old switches back");
        return 3;
    }

    /// <summary>Prints what automatic setup did and returns the exit code.</summary>
    internal static int PrintAutoSetResult(AutoSetResult a, bool zeroInverted)
    {
        TechRow("Sent", Hex.Format(a.Frame));
        Row("Reply", a.Accepted ? "accepted" : "refused: it may need master mode");
        TechField("Status", $"{a.ReplyStatus:X2}");
        if (a.Before is { } b && a.After is { } f)
        {
            if (Hex.Format(b.Raw) == Hex.Format(f.Raw))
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

        // An accepted setup whose result could not be read is "written but not verified". A refused one is "nothing
        // written" only when the filters read the same before and after; a failed read after a good one proves nothing.
        var changed = a.Before is { } was && a.After is { } now && Hex.Format(was.Raw) != Hex.Format(now.Raw);
        var unconfirmed = a.Before is not null && a.After is null;
        return a.Accepted
            ? a.After is null ? 3 : 0
            : changed || unconfirmed ? 3 : 1;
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
                Row("Set filter", $"refused: {refusal}");
                return 1;
            }

            var saved = source.Filters.Length == 32 ? new FilterBlock(source.Filters) : null;
            if (saved is not { HasValidHeader: true })
            {
                Row("Set filter", "refused: the backup holds no readable filter block");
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

        if (LogStopped(run) || !SaveBackupOrRefuse(r, out var backupPath))
        {
            return 1;
        }

        var model = ModelName.Code(r.Device.Model);
        if (!Confirm(options, $"Write {changes.Count} filter change(s) to {model} on {run.Session.Name}?"))
        {
            Row("Cancelled", "nothing sent");
            return 130;
        }

        run.Session.Note($"filter write confirmed; backup {Path.GetFileName(backupPath)}");
        if (LogStopped(run))
        {
            return 1;
        }

        return PrintFilterWriteResult(await reader.WriteFiltersAsync(r.Device, before, edited, ct));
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

        if (LogStopped(run) || !SaveBackupOrRefuse(r, out var backupPath))
        {
            return 1;
        }

        var model = ModelName.Code(r.Device.Model);
        if (!Confirm(options, $"Run automatic filter setup on {model} on {run.Session.Name}?"))
        {
            Row("Cancelled", "nothing sent");
            return 130;
        }

        run.Session.Note($"2C 00 confirmed; backup {Path.GetFileName(backupPath)}");
        if (LogStopped(run))
        {
            return 1;
        }

        return PrintAutoSetResult(await reader.AutoSetFiltersAsync(r.Device, ct), r.Capabilities.ZeroInverted);
    }

    private static bool SaveBackupOrRefuse(ReadResult r, out string path)
    {
        path = string.Empty;
        if (r.Params is not { } p)
        {
            Row("Set filter", "refused: no parameter block to back up");
            return false;
        }

        if (TrySaveBackup(r, p) is not { } saved)
        {
            return false;
        }

        path = saved;
        return true;
    }
}
