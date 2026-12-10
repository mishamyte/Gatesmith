namespace Gatesmith.App.ViewModels;

using Gatesmith.App.Localization;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// One line of a session's history: a step, or a write with how it ended (its Sent and Result steps together). Texts
/// follow the language; the technical text (frames, status, port) shows only while technical details are on.
/// </summary>
public sealed class HistoryRow : LocalizedObject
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
    public bool IsWrite => Sent is not null || Result is not null;

    /// <summary>The ReaderRead step last before a write.</summary>
    internal SessionStep? ReaderStep { get; private init; }

    /// <summary>A write's Sent step (null when only its result was recorded).</summary>
    internal SessionStep? Sent { get; private init; }

    /// <summary>A write's Result step (null when it ended with no result recorded).</summary>
    internal SessionStep? Result { get; private init; }

    /// <summary>
    /// Every step of <paramref name="steps"/>, a write's Sent and Result as one line; or, with
    /// <paramref name="writesOnly"/>, the writes alone.
    /// </summary>
    internal static List<HistoryRow> Of(IEnumerable<SessionStep> steps, bool writesOnly, Func<bool> technical)
    {
        var rows = new List<HistoryRow>();
        SessionStep? reader = null;
        SessionStep? sent = null;

        void Flush()
        {
            if (sent is { } s)
            {
                rows.Add(Write(s, null, reader, technical));
                sent = null;
            }
        }

        foreach (var step in steps)
        {
            switch (step.Kind)
            {
                case StepKind.Sent:
                    Flush();
                    sent = step;
                    break;
                case StepKind.Result:
                    rows.Add(Write(sent, step, reader, technical));
                    sent = null;
                    break;
                default:
                    Flush();
                    if (step.Kind == StepKind.ReaderRead)
                    {
                        reader = step;
                    }

                    if (!writesOnly)
                    {
                        rows.Add(Step(step, technical));
                    }

                    break;
            }
        }

        Flush();
        return rows;
    }

    internal void Refresh() => OnPropertyChanged(string.Empty);

    private static HistoryRow Write(SessionStep? sent, SessionStep? result, SessionStep? reader, Func<bool> technical)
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
        };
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
}
