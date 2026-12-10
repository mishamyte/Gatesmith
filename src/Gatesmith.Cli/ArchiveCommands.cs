namespace Gatesmith.Cli;

using Gatesmith.Device;
using static Gatesmith.Cli.Commands;

/// <summary>The <c>archive</c> command: earlier sessions, one session's steps, or one session as a zip file.</summary>
public static class ArchiveCommands
{
    public static int Archive(CliOptions options)
    {
        var store = new SessionStore(Run.DataRoot);
        Run.ImportOld(store);
        if (options.Session is not { } id)
        {
            PrintList(store.List());
            return 0;
        }

        if (options.ExportPath is { } zip)
        {
            store.Export(id, zip);
            Row("Exported", Path.GetFullPath(zip));
            return 0;
        }

        PrintSession(store.Load(id));
        return 0;
    }

    internal static void PrintList(IReadOnlyList<SessionSummary> sessions)
    {
        if (sessions.Count == 0)
        {
            Console.WriteLine("no sessions yet: each command that opens a port is recorded as one");
            return;
        }

        Console.WriteLine($"{"Session",-34} {"Took",6}  {"Reader",-32} Result");
        foreach (var s in sessions)
        {
            var readers = s.Readers.Length == 0 ? "-" : string.Join("; ", s.Readers);
            Console.WriteLine($"{s.Id,-34} {Took(s),6}  {readers,-32} {ResultText(s)}");
        }

        Console.WriteLine("'gatesmith archive <session>' shows its steps");
    }

    internal static void PrintSession(SessionRecord record)
    {
        var s = record.Summary;
        Row("Session", s.Imported ? $"{s.Id}  (copied in from an older Gatesmith's files)" : s.Id);
        Row("Folder", s.Folder);
        Row("Started", $"{s.Started.ToLocalTime():yyyy-MM-dd HH:mm:ss}");
        foreach (var step in record.Steps)
        {
            var (label, text) = Describe(step);
            Console.WriteLine($"{step.Time.ToLocalTime():HH:mm:ss}  {label,-9} {text}".TrimEnd());
            var result = step.Kind == StepKind.Result;
            foreach (var c in step.Changes)
            {
                var change = result ? $"expected {c.Before}, holds {c.After}" : $"{c.Before} -> {c.After}";
                Console.WriteLine($"            {c.Field,-18} {change}");
            }

            if (Technical && step.Technical.Length > 0)
            {
                Console.WriteLine($"            {step.Technical}");
            }
        }

        if (s.Unreadable > 0)
        {
            Row("Note", $"{s.Unreadable} line(s) of the record could not be read");
        }

        Row("Result", ResultText(s));
    }

    /// <summary>A session's result in a few words, for the list and the end of the steps.</summary>
    internal static string ResultText(SessionSummary s)
    {
        if (s.Imported)
        {
            return s.Writes > 0 ? $"copied in; {s.Writes} write(s) sent" : "copied in";
        }

        if (s.Outcome is { } o)
        {
            var text = OutcomeText(o);
            if (o == WriteOutcome.Verified && s.ExitCode == 3)
            {
                text += ", restore incomplete";
            }

            return s.Writes > 1 ? $"{text} (the last of {s.Writes} writes)" : text;
        }

        return s.ExitCode switch
        {
            null => "did not finish: stopped or crashed",
            0 => "done",
            1 => "refused or reader error: nothing written",
            2 => "stopped: usage, a bad file or no converter",
            130 => "cancelled: nothing sent",
            { } code => $"exit {code}",
        };
    }

    internal static string OutcomeText(WriteOutcome outcome) => outcome switch
    {
        WriteOutcome.Verified => "verified",
        WriteOutcome.NotVerified => "written, NOT verified",
        WriteOutcome.Refused => "refused: nothing written",
        WriteOutcome.RefusedButChanged => "refused, but the reader changed",
        WriteOutcome.Unconfirmed => "sent, not confirmed: read the reader again",
        _ => outcome.ToString(),
    };

    internal static string Took(SessionSummary s)
    {
        var took = s.Ended - s.Started;
        return took.TotalSeconds < 60 ? $"{Math.Max(0, (int)took.TotalSeconds)} s"
            : took.TotalMinutes < 60 ? $"{(int)took.TotalMinutes} min"
            : $"{(int)took.TotalHours} h";
    }

    private static (string Label, string Text) Describe(SessionStep step) => step.Kind switch
    {
        StepKind.Opened => ("Opened", step.Text),
        StepKind.ReaderRead => ("Reader", step.Reader),
        StepKind.BackupSaved => ("Backup", step.File),
        StepKind.Sent => ("Sent", step.Changes.Length > 0 ? $"{step.Text}, {step.Changes.Length} change(s)" : step.Text),
        StepKind.Result when step.Outcome is { } o => ("Result", step.Text.Length > 0 ? $"{OutcomeText(o)} ({step.Text})" : OutcomeText(o)),
        StepKind.Refused => ("Refused", step.Text),
        StepKind.Closed when step.ExitCode is null => ("Closed", "end of the copied log"),
        StepKind.Closed => ("Closed", step.Text.Length > 0 ? $"exit {step.ExitCode}: {step.Text}" : $"exit {step.ExitCode}"),
        StepKind.Imported => ("Imported", $"from {step.Text}"),
        _ => (step.Kind.ToString(), step.Text),
    };
}
