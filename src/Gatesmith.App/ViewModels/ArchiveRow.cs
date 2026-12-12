namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.Device;

/// <summary>One session of the archive: when it ran, the readers it read, what it changed and how that ended.</summary>
public sealed partial class ArchiveRow(SessionSummary summary, Action<ArchiveRow> open) : LocalizedObject
{
    /// <summary>The day it started, as the language writes it.</summary>
    public string Date => Day(summary);

    /// <summary>From when to when, and how long, in minutes.</summary>
    public string Span => Format(summary);

    public string Readers => RecordTexts.Models(summary.Readers);

    public string What => summary switch
    {
        { Writes: > 0 } s => L.Format("History_Changes", s.Writes),
        { Imported: true } => L["History_CopiedIn"],
        _ => L["History_ReadOnly"],
    };

    /// <summary>How it ended: unreadable, unfinished, no changes, or how its last write ended.</summary>
    public string Outcome => summary switch
    {
        { Problem.Length: > 0 } => L["Outcome_Unreadable"],
        { WriteInFlight: true } => L["Outcome_Unfinished"],
        { Writes: 0 } => L["Outcome_NoChanges"],
        { Outcome: var o } => RecordTexts.Outcome(o),
    };

    /// <summary>
    /// How the session's badge looks. Red when its last write was refused yet changed the reader: the summary does not
    /// say whether a write was read back, so one accepted whose read-back differed is yellow here, though red in the
    /// opened session's timeline. Yellow too for a problem or a write that never ended; green for a write that worked.
    /// </summary>
    public Tone Tone =>
        RecordTexts.IsBad(LastWrite, readBack: false) ? Tone.Bad
        : summary.Problem.Length > 0 || summary.WriteInFlight
            || (summary.Writes > 0 && RecordTexts.IsWarn(summary.Outcome, readBack: false)) ? Tone.Warn
        : RecordTexts.IsOk(LastWrite) ? Tone.Ok
        : Tone.None;

    internal SessionSummary Summary => summary;

    private static Localizer L => Localizer.Instance;

    /// <summary>How its last write ended, for a readable session that ended and wrote; otherwise null.</summary>
    private WriteOutcome? LastWrite =>
        summary is { Problem.Length: 0, WriteInFlight: false, Writes: > 0 } s ? s.Outcome : null;

    /// <summary>The day <paramref name="s"/> started, as the language writes it.</summary>
    internal static string Day(SessionSummary s) => s.Started.ToLocalTime().ToString("d MMM yyyy", L.Culture);

    /// <summary>"23:30–23:52 · 22 min" for <paramref name="s"/>.</summary>
    internal static string Format(SessionSummary s) => L.Format(
        "History_Span",
        s.Started.ToLocalTime().ToString("t", L.Culture),
        s.Ended.ToLocalTime().ToString("t", L.Culture),
        (int)Math.Ceiling((s.Ended - s.Started).TotalMinutes));

    [RelayCommand]
    private Task OpenAsync()
    {
        open(this);
        return Task.CompletedTask;
    }
}
