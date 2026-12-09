namespace Gatesmith.Cli;

using Gatesmith.Device;
using Gatesmith.Protocol;
using static Gatesmith.Cli.Commands;

/// <summary>The <c>filters</c> command: V15's Set filter, with a backup, a diff and a read-back.</summary>
public static class FilterCommands
{
    public static async Task<int> FiltersAsync(CliOptions options, CancellationToken ct)
    {
        var source = options.BackupFile is { } file ? Backup.OfJson(await File.ReadAllTextAsync(file, ct)) : null;
        await using var run = Run.Start(options, ct);
        try
        {
            var reader = new Reader(run.Session);

            // V15's own reads; with --auto also 2B (read-only) so the backup and the comparison have the block.
            var r = await reader.ReadAllAsync(options.Auto, ct);
            PrintReader(r.Device);
            PrintFilters(r);

            var filtersRead = r.V15WouldReadFilters && r.Filters is { HasValidHeader: true };
            var plan = FilterPlan.Decide(r.Device, r.Capabilities, options.Auto, filtersRead);
            switch (plan.Path)
            {
                case FilterWritePath.AutoSet when !options.Auto:
                    Row("Set filter", $"refused: {plan.Reason}, and what 2C 00 sets is not known yet. Pass --auto to send it");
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

            edited = saved.Decode(zeroInverted).WithV15Interlocks();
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
            var note = asked is null || asked.Contains(x.Field) ? string.Empty : "   (not asked: V15's interlock)";
            Field(x.Field, $"{x.Before} -> {x.After}{note}");
        }

        if (!edited.Filter1 && !edited.Filter2)
        {
            Row("Note", "Filter 1 is not in the TLV frame: with Filter 2 off the reader decides Filter 1 (B §3)");
        }

        var frame = FilterWrite.Tlv(edited);
        Row("Frame", Hex.Format(frame));
        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        if (!SaveBackupOrRefuse(r, out var backupPath))
        {
            return 1;
        }

        var model = ModelName.V15(r.Device.Model);
        if (!Confirm(options, $"Write {changes.Count} filter change(s) to {model} on {run.Session.Name}?"))
        {
            Row("Cancelled", "nothing sent");
            return 130;
        }

        run.Session.Note($"filter write confirmed; backup {Path.GetFileName(backupPath)}");
        var w = await reader.WriteFiltersAsync(r.Device, before, edited, ct);
        Row("Sent", Hex.Format(w.Frame));
        if (!w.Accepted)
        {
            Row("Reply", $"status {w.ReplyStatus:X2}: the reader refused the write. It may need master mode");
            return 1;
        }

        Row("Reply", "status 55, accepted");
        if (w.After is not { } after)
        {
            Row("Read back", "failed: run 'gatesmith read' to see what the reader holds");
            return 3;
        }

        Row("Read back", Hex.Format(after.Raw[..16]));
        Row(string.Empty, Hex.Format(after.Raw[16..]));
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

    private static async Task<int> AutoSetAsync(
        Run run,
        Reader reader,
        ReadResult r,
        FilterWritePlan plan,
        CliOptions options,
        CancellationToken ct)
    {
        Row("Set filter", $"2C 00: {plan.Reason}");
        Row("Warning", "what 2C 00 sets is not known yet (TESTPLAN L1); 2B is read before and after to show it");
        Row("Frame", Hex.Format(Requests.FilterAutoSet()));
        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        if (!SaveBackupOrRefuse(r, out var backupPath))
        {
            return 1;
        }

        var model = ModelName.V15(r.Device.Model);
        if (!Confirm(options, $"Send 2C 00 to {model} on {run.Session.Name}?"))
        {
            Row("Cancelled", "nothing sent");
            return 130;
        }

        run.Session.Note($"2C 00 confirmed; backup {Path.GetFileName(backupPath)}");
        var a = await reader.AutoSetFiltersAsync(r.Device, ct);
        Row("Sent", Hex.Format(a.Frame));
        Row("Reply", a.Accepted ? "status 55, accepted" : $"status {a.ReplyStatus:X2}: refused. It may need master mode");
        if (a.Before is { } b && a.After is { } f)
        {
            if (Hex.Format(b.Raw) == Hex.Format(f.Raw))
            {
                Row("2B", "unchanged");
            }
            else
            {
                Row("2B before", Hex.Format(b.Raw));
                Row("2B after", Hex.Format(f.Raw));
                var zero = r.Capabilities.ZeroInverted;
                var switches = FilterPlan.Changes(b.Decode(zero), f.Decode(zero)).ToList();
                foreach (var x in switches)
                {
                    Field(x.Field, $"{x.Before} -> {x.After}");
                }

                var before = b.Raw;
                var after = f.Raw;
                var bytes = Enumerable.Range(0, 32).Where(i => before[i] != after[i])
                    .Select(i => $"0x{i:X2} {before[i]:X2}->{after[i]:X2}");
                var list = string.Join(", ", bytes);
                if (switches.Count == 0)
                {
                    Field("No switch", $"V15 shows changed; bytes changed: {list}");
                }
                else
                {
                    Field("Bytes", list);
                }
            }
        }
        else
        {
            Row("2B", "not readable before and after: the effect cannot be shown");
        }

        return a.Accepted ? 0 : 1;
    }

    private static bool SaveBackupOrRefuse(ReadResult r, out string path)
    {
        path = string.Empty;
        if (r.Params is not { } p)
        {
            Row("Set filter", "refused: no parameter block to back up");
            return false;
        }

        path = SaveBackup(r, p);
        Row("Backup", path);
        return true;
    }
}
