namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// One line of a session's history: a step, or a write with how it ended (its Sent and Result steps together, or the
/// backup saved for a write the record stopped before noting). Texts follow the language; the technical text (frames,
/// status, port) shows only while technical details are on.
/// </summary>
public sealed partial class HistoryRow : LocalizedObject
{
    /// <summary>How many fields a write's line names before it says how many more there are.</summary>
    private const int Named = 2;

    private readonly Func<string> title;
    private readonly Func<string?> detail;
    private readonly Func<string?> badge;
    private readonly string technical;
    private readonly Func<bool> showTechnical;

    private HistoryRow(
        DateTimeOffset time,
        Func<string> title,
        Func<string?> detail,
        Func<string?> badge,
        string technical,
        Func<bool> showTechnical)
    {
        Time = time;
        this.title = title;
        this.detail = detail;
        this.badge = badge;
        this.technical = technical;
        this.showTechnical = showTechnical;
    }

    public DateTimeOffset Time { get; }

    /// <summary>The time of day, as the language writes it.</summary>
    public string When => Time.ToLocalTime().ToString("t", Localizer.Instance.Culture);

    /// <summary>The reader a write went to, as last read before it.</summary>
    public string? Reader => ReaderStep is { } r ? RecordTexts.Reader(r) : null;

    public string Title => title();

    public string? Detail => detail();

    /// <summary>How a write ended, or null for a step that is not a write.</summary>
    public string? Badge => badge();

    public bool IsOk { get; private init; }

    public bool IsWarn { get; private init; }

    public string? Technical => showTechnical() && technical.Length > 0 ? technical : null;

    /// <summary>The line is a write: it has a badge saying how it ended.</summary>
    public bool IsWrite => Sent is not null || Result is not null || IsUnfinished;

    /// <summary>
    /// The write changed settings (or may have: one not finished is not known), and the settings saved before it are
    /// in the session: they can be set back.
    /// </summary>
    public bool CanRestore => OnRestore is not null && BackupPath is not null
        && (IsUnfinished || (Sent ?? Result)?.Write is WriteKind.Params or WriteKind.Restore)
        && Result?.Outcome is not WriteOutcome.Refused;

    /// <summary>The ReaderRead step last before a write.</summary>
    internal SessionStep? ReaderStep { get; private init; }

    /// <summary>A write's Sent step (null when only its result was recorded).</summary>
    internal SessionStep? Sent { get; private init; }

    /// <summary>A write's Result step (null when it ended with no result recorded).</summary>
    internal SessionStep? Result { get; private init; }

    /// <summary>The backup saved before a write, in its session folder.</summary>
    internal string? BackupPath { get; private init; }

    /// <summary>
    /// A backup was saved for a write, and then the record stopped (or the app ended) before it said whether the write
    /// went out: the session never closed.
    /// </summary>
    internal bool IsUnfinished { get; private init; }

    /// <summary>
    /// What the read-back after a write showed (2A data for a settings write, 2B for a filter write), or null when
    /// there was none.
    /// </summary>
    internal byte[]? After => Result is { } r ? ReadBack(r.Technical) : null;

    /// <summary>Where Restore goes; null where the page offers none.</summary>
    private Action<HistoryRow>? OnRestore { get; init; }

    /// <summary>
    /// Every step of <paramref name="record"/>, a write's Sent and Result as one line; or, with
    /// <paramref name="writesOnly"/>, the writes alone. A write whose settings can be set back offers it through
    /// <paramref name="restore"/>. While the session is <paramref name="writing"/>, a backup with nothing after it is
    /// that write, not one left unfinished.
    /// </summary>
    internal static List<HistoryRow> Of(
        SessionRecord record,
        bool writesOnly,
        Func<bool> technical,
        Action<HistoryRow>? restore = null,
        bool writing = false)
    {
        var rows = new List<HistoryRow>();
        SessionStep? reader = null;
        SessionStep? sent = null;
        SessionStep? backup = null;

        void Add(SessionStep? s, SessionStep? result)
        {
            rows.Add(Write(s, result, reader, technical, BackupIn(record, backup), restore));
            (sent, backup) = (null, null);
        }

        void Flush()
        {
            if (sent is { } s)
            {
                Add(s, null);
            }
        }

        foreach (var step in record.Steps)
        {
            switch (step.Kind)
            {
                case StepKind.Sent:
                    Flush();
                    sent = step;
                    break;
                case StepKind.Result:
                    Add(sent, step);
                    break;
                default:
                    Flush();
                    if (step.Kind == StepKind.ReaderRead)
                    {
                        reader = step;
                    }
                    else if (step.Kind == StepKind.BackupSaved)
                    {
                        backup = step;
                    }
                    else if (step.Kind == StepKind.Refused)
                    {
                        // Nothing was sent: the backup saved for it belongs to no write.
                        backup = null;
                    }

                    if (!writesOnly)
                    {
                        rows.Add(Step(step, technical));
                    }

                    break;
            }
        }

        Flush();

        // The last backup, with no word of its write after it: the write may have gone out.
        if (backup is { } last && record.Summary.WriteInFlight && !writing)
        {
            rows.Add(Unfinished(last, reader, technical, BackupIn(record, last), restore));
        }

        return rows;
    }

    /// <summary>
    /// The writes of the sessions <paramref name="reader"/> started since the app opened, newest first, and the first
    /// thing that kept any of them from being read: a folder gone since, a record or steps that cannot be read.
    /// </summary>
    internal static (List<HistoryRow> Rows, Problem? Problem) ThisRun(
        ReaderService reader, Func<bool> technical, Action<HistoryRow>? restore = null)
    {
        var rows = new List<HistoryRow>();
        Problem? problem = null;
        var live = reader is { IsBusy: true, Sessions: [.., var last] } ? last : null;
        foreach (var id in reader.Sessions)
        {
            SessionRecord record;
            try
            {
                record = reader.Store.Load(id);
            }
            catch (ArgumentException e)
            {
                problem ??= new Problem("History_ListFailed", e.Message);
                continue;
            }

            problem ??= record.Summary switch
            {
                { Problem.Length: > 0 } s => new Problem("History_ListFailed", s.Problem),
                { Unreadable: > 0 } => new Problem("History_StepsUnreadable", null),
                _ => null,
            };
            rows.AddRange(Of(record, true, technical, restore, id == live));
        }

        return ([.. rows.OrderByDescending(r => r.Time)], problem);
    }

    internal void Refresh() => OnPropertyChanged(string.Empty);

    private static HistoryRow Write(
        SessionStep? sent,
        SessionStep? result,
        SessionStep? reader,
        Func<bool> technical,
        string? backupPath,
        Action<HistoryRow>? restore)
    {
        var any = (sent ?? result)!;
        var kind = any.Write is { } k ? k : (WriteKind?)null;
        var outcome = result?.Outcome is { } o ? o : (WriteOutcome?)null;
        var changes = sent?.Changes ?? [];
        var noParity = RecordTexts.NoParity(reader);
        var parity = changes.FirstOrDefault(c => c.Field == ParamFields.Caption(ParamField.WiegandNoParity));
        var (before, after) = parity is null ? (noParity, noParity) : (parity.Before == "on", parity.After == "on");
        var rows = changes.Select(c => RecordTexts.Change(c, before, after)).ToList();

        string? Detail()
        {
            if (rows.Count == 0)
            {
                return kind == WriteKind.FilterAutoSet && outcome == WriteOutcome.Refused
                    ? Localizer.Instance["Event_AutoRefused"]
                    : null;
            }

            var named = rows.Take(Named).Select(r => $"{r.Caption}: {r.Before} → {r.After}");
            string[] more = rows.Count > Named ? [Localizer.Instance.Format("History_More", rows.Count - Named)] : [];
            return string.Join("; ", named.Concat(more));
        }

        var technicalText = string.Join(
            "; ", new[] { sent?.Technical, result?.Technical, result?.Text }.Where(t => !string.IsNullOrEmpty(t)));
        return new HistoryRow(
            any.Time,
            () => RecordTexts.Kind(kind),
            Detail,
            () => RecordTexts.Outcome(outcome),
            technicalText,
            technical)
        {
            IsOk = RecordTexts.IsOk(outcome),
            IsWarn = RecordTexts.IsWarn(outcome),
            ReaderStep = reader,
            Sent = sent,
            Result = result,
            BackupPath = backupPath,
            OnRestore = restore,
        };
    }

    /// <summary>
    /// The file of <paramref name="backup"/> in <paramref name="record"/>'s folder; null when it was recorded as
    /// unreadable (copied in), or names anything but a backup file right in that folder.
    /// </summary>
    private static string? BackupIn(SessionRecord record, SessionStep? backup) =>
        backup is { File: { Length: > 0 } file, Text.Length: 0 } && Path.GetFileName(file) == file
            && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(record.Summary.Folder, file)
            : null;

    /// <summary>A write the record stopped before noting: only its backup is known.</summary>
    private static HistoryRow Unfinished(
        SessionStep backup, SessionStep? reader, Func<bool> technical, string? backupPath, Action<HistoryRow>? restore)
    {
        var loc = Localizer.Instance;
        return new HistoryRow(
            backup.Time,
            () => loc["Write_Unfinished"],
            () => loc["Event_UnfinishedDetail"],
            () => loc["Outcome_Unfinished"],
            backup.File,
            technical)
        {
            IsWarn = true,
            ReaderStep = reader,
            BackupPath = backupPath,
            OnRestore = restore,
            IsUnfinished = true,
        };
    }

    /// <summary>The bytes a Result step's technical text says were read back ("reply 55; read back …").</summary>
    private static byte[]? ReadBack(string technical)
    {
        const string ReadBackPrefix = "read back ";
        var part = technical.Split("; ").FirstOrDefault(p => p.StartsWith(ReadBackPrefix, StringComparison.Ordinal));
        try
        {
            return part is null ? null : Hex.Parse(part[ReadBackPrefix.Length..]);
        }
        catch (Exception e) when (e is FormatException or ArgumentException)
        {
            return null;
        }
    }

    private static HistoryRow Step(SessionStep step, Func<bool> technical)
    {
        var loc = Localizer.Instance;
        Func<string?> none = () => null;
        var (title, detail, text) = step.Kind switch
        {
            StepKind.Opened => (
                "Event_Opened",
                step.Text is "app" or "" ? none : () => loc.Format("Event_Command", step.Text),
                step.Technical),
            StepKind.ReaderRead => ("Event_Read", () => RecordTexts.Reader(step), step.Technical),
            StepKind.BackupSaved => (
                "Event_Saved",
                step.Text.Length > 0 ? () => loc["Event_SavedUnreadable"] : none,
                string.Join("; ", new[] { step.File, step.Text }.Where(t => t.Length > 0))),
            StepKind.Refused => ("Event_Refused", () => loc["Event_RefusedDetail"], step.Text),
            StepKind.Closed => (
                "Event_Closed",
                step.Text.Length > 0 ? () => loc["Event_ClosedError"] : none,
                string.Join(
                    "; ",
                    new[] { step.ExitCode?.ToString(loc.Culture), step.Text }.Where(t => !string.IsNullOrEmpty(t)))),
            _ => ("Event_Imported", () => step.Text, string.Empty),
        };
        return new HistoryRow(step.Time, () => loc[title], detail, none, text, technical);
    }

    [RelayCommand]
    private Task RestoreAsync()
    {
        if (CanRestore)
        {
            OnRestore!(this);
        }

        return Task.CompletedTask;
    }
}
