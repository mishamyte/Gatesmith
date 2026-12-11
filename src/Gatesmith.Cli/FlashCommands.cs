namespace Gatesmith.Cli;

using Gatesmith.Device;
using Gatesmith.Protocol;
using static Gatesmith.Cli.Commands;

/// <summary>
/// The <c>flash</c> command: installs a firmware file of the 8-bit family (CP-Z-2, Matrix-II MF-I): the file checked
/// against the reader, a backup, a confirmation, then the update and a fresh read. With <c>--resume &lt;backup&gt;</c>
/// it starts again on a reader an unfinished update left in update mode, which may answer no read: the backup saved
/// before that update names the reader, so this run reads nothing first and saves no backup.
/// </summary>
public static class FlashCommands
{
    public static async Task<int> FlashAsync(CliOptions options, CancellationToken ct)
    {
        var path = options.RomFile ?? throw new ArgumentException("flash needs a firmware file");
        var read = Rom.Read(await File.ReadAllBytesAsync(path, ct));
        var image = read.Image ?? throw new ArgumentException($"{path} is not a firmware file ({read.Problem})");
        var resumed = options.ResumeFrom is { } file ? Backup.OfJson(await File.ReadAllTextAsync(file, ct)) : null;
        await using var run = Run.Start(options, ct);
        var madeFor = Rom.MadeFor(image);
        Row("File", path);
        TechRow("Banner", image.Banner);
        Row("Made for", madeFor.Length > 0 ? string.Join(", ", madeFor) : "a product Gatesmith does not know");
        Row("Records", $"{image.Records}, about {Math.Ceiling(Rom.Estimate(image).TotalMinutes):0} min");

        ReadResult? r = null;
        DeviceInfo device;
        if (resumed is null)
        {
            r = await new Reader(run.Session).ReadAllAsync(false, ct);
            run.Steps.ReaderRead(r);
            PrintReader(r.Device);
            device = r.Device;
        }
        else
        {
            device = resumed.Device;
            Row("Resuming", $"{ModelName.Of(device)}, firmware {device.Firmware}, as the backup names it");
        }

        switch (Rom.Fit(device, image))
        {
            case RomFit.Fits:
                break;
            case RomFit.Unsure when options.ForThisReader:
                Row("Note", "the file's banner is on images for other readers too: installed on your word");
                break;
            case RomFit.Unsure:
                var others = string.Join(", ", madeFor);
                Refuse("Flash", $"images for {others} share this banner: pass --for-this-reader if it is for this one");
                return 1;
            case var fit:
                Refuse("Flash", $"the file is not for this reader ({fit})");
                return 1;
        }

        if (options.DryRun)
        {
            Row("Dry run", "nothing sent");
            return 0;
        }

        var question = $"Install this firmware on {ModelName.Of(device)} on {run.Session.Name}? If the update stops, "
            + "the reader waits in update mode until one finishes.";
        if (r is null)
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
        }
        else if (r.Params is not { } settings)
        {
            Refuse("Flash", "no parameter block to back up");
            return 1;
        }
        else if (ArmWrite(run, r, settings, options, question, "firmware update confirmed") is { } stop)
        {
            return stop;
        }

        Row("Updating", "do not unplug the reader or the converter; Ctrl+C stops between records");
        var started = false;
        var shown = -1;
        var reports = new Reports(p =>
        {
            if (!started)
            {
                started = true;
                run.Steps.FlashStarted(device, image, resumed is not null);
            }

            shown = Show(p, shown);
        });

        FlashResult result;
        try
        {
            IFlasher flasher = new OldTypeFlasher();
            result = await flasher.FlashAsync(
                new Reader(run.Session), device, image, resuming: resumed is not null, reports, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested && !started)
        {
            Row("Cancelled", "nothing sent");
            return 130;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            result = FlashResult.Stopped;
        }
        catch (Exception e) when (started
            && (e is DeviceException || (e is InvalidOperationException && run.Session.LogFailure is not null)))
        {
            // A lost link, or a log that stopped between records: the reader may wait in update mode.
            result = FlashResult.Failed(e.Message);
        }

        if (started)
        {
            run.Steps.FlashEnded(result);
        }

        if (result.End != FlashEnd.Done)
        {
            var why = result.End == FlashEnd.Stopped ? "stopped" : $"failed: {result.Problem}";
            var backup = options.ResumeFrom ?? "the backup printed above";
            Row("Result", $"{why}. The reader may wait in update mode: run this command again with --resume {backup}");
            return 3;
        }

        Row("Result", "installed; reading the reader again");
        try
        {
            // Not cancellable: the update is done, and a Ctrl+C during its last records did not stop it.
            var after = await new Reader(run.Session).ReadAllAsync(false, CancellationToken.None);
            run.Steps.ReaderRead(after);
            PrintReader(after.Device);
            return 0;
        }
        catch (DeviceException e)
        {
            Row("Read", $"failed ({e.Message}): run 'gatesmith read' once the reader has started");
            return 3;
        }
    }

    /// <summary>Prints a stage once, and sending at every tenth of the records; returns the tenth shown.</summary>
    private static int Show(FlashProgress p, int shown)
    {
        switch (p.Stage)
        {
            case FlashStage.EnterUpdateMode:
                Row("Stage", "entering update mode");
                return shown;
            case FlashStage.Restart:
                Row("Stage", $"{p.Sent} of {p.Total} records taken; ending the update");
                return shown;
            case FlashStage.Send when p.Total > 0 && p.Sent * 10 / p.Total > shown:
                var left = FlashProgressModule.TimeLeft(p) is { } t
                    ? $", about {Math.Ceiling(t.TotalSeconds):0} s left"
                    : string.Empty;
                Row("Sent", $"{p.Sent} of {p.Total}{left}");
                return p.Sent * 10 / p.Total;
            default:
                return shown;
        }
    }

    /// <summary>Progress reported at once, on the flasher's thread.</summary>
    private sealed class Reports(Action<FlashProgress> report) : IProgress<FlashProgress>
    {
        public void Report(FlashProgress value) => report(value);
    }
}
