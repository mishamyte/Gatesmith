namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader's settings: edit the ones offered for its model and firmware, review every field the change sets, then
/// apply exactly what was reviewed (backup, check, one send, read-back) and see how each step went. Nothing is sent
/// before Apply, and undo stages the reverse change for review: it never sends by itself. Edits, the review and the
/// last result belong to one reader: reading another one drops them, except the result of a change whose own read
/// found the other reader, which stays (without undo) until Done.
/// </summary>
public sealed partial class SettingsPageViewModel : PageViewModel
{
    private readonly ReaderService reader;
    private readonly PreferencesViewModel preferences;
    private readonly Action showReader;
    private readonly Dictionary<ParamField, int> edits = [];
    private DeviceInfo? editsFor;
    private ParamReview? review;
    private ParamApply? applied;
    private bool applying;
    private string? notice;

    public SettingsPageViewModel(ReaderService reader, PreferencesViewModel preferences, Action showReader)
        : base("Nav_Settings")
    {
        this.reader = reader;
        this.preferences = preferences;
        this.showReader = showReader;
        reader.PropertyChanged += (_, e) => ReaderChanged(e.PropertyName);
        preferences.PropertyChanged += (_, _) =>
        {
            // Technical details on or off changes what the review and the result list and what problems say.
            ListReview();
            ListDiffers();
            Refresh();
        };
        Rebuild();
    }

    /// <summary>Gets where the page is: a review under way, the result of the last change, or else editing.</summary>
    public SettingsStep Step =>
        review is not null ? SettingsStep.Review : applied is not null ? SettingsStep.Result : SettingsStep.Edit;

    /// <summary>No reader was read: there is nothing to edit.</summary>
    public bool NotConnected => Last is null;

    /// <summary>The reader's parameters were refused or came too short: why, and to read again.</summary>
    public string? ParamsNote => Last switch
    {
        { Params: not null } or null => null,
        { ParamsRead: BlockRead.Refused } => Localizer.Instance["Reader_NoteRefused"],
        { ParamsRead: BlockRead.TooShort } => Localizer.Instance["Reader_NoteTooShort"],
        _ => null,
    };

    /// <summary>The reader was read, but Gatesmith offers none of its settings.</summary>
    public bool Unsupported => Last is not null && Rows.Count == 0 && ParamsNote is null && !reader.IsStale;

    /// <summary>A change was sent but the read after it failed: read again before anything else.</summary>
    public bool IsStale => reader.IsStale;

    public bool IsEditing => Step == SettingsStep.Edit && Rows.Count > 0 && !reader.IsStale;

    public bool IsReviewing => Step == SettingsStep.Review;

    public bool IsResult => Step == SettingsStep.Result;

    public bool IsBusy => reader.IsBusy;

    /// <summary>The reader the settings belong to: its model and firmware.</summary>
    public string? Subtitle => Last?.Device is { } d
        ? $"{(d.Model is { } m ? ModelName.Display(m) : Localizer.Instance["Reader_Unknown"])} · "
            + Localizer.Instance.Format("Reader_Firmware", d.Firmware)
        : null;

    public IReadOnlyList<SettingRow> Rows { get; private set; } = [];

    /// <summary>Some setting differs from what the reader holds.</summary>
    public bool HasChanges => edits.Count > 0;

    /// <summary>Why no change can be made now: the session record or its log stopped.</summary>
    public string? RecordProblem => reader.RecordProblem is { } why
        ? new Problem("Settings_NoRecord", why).Text(preferences.Current.ShowTechnical)
        : null;

    public bool CanReview => HasChanges && reader.RecordProblem is null && !reader.IsBusy;

    /// <summary>The fields the user changed, as the review lists them.</summary>
    public IReadOnlyList<ChangeRow> Asked { get; private set; } = [];

    /// <summary>The fields this write changes that the user did not ask for (bits only with technical details).
    /// </summary>
    public IReadOnlyList<ChangeRow> Also { get; private set; } = [];

    public bool HasAlso => Also.Count > 0;

    /// <summary>The write also clears bits no setting uses, which only technical details list.</summary>
    public bool HidesBits { get; private set; }

    public string ReviewTitle =>
        Localizer.Instance[review is { IsUndo: true } ? "Settings_ReviewUndoTitle" : "Settings_ReviewTitle"];

    /// <summary>How each step of the last change went.</summary>
    public IReadOnlyList<StepRow> Steps { get; private set; } = [];

    /// <summary>What the last change did, in one sentence.</summary>
    public string? Headline => applied switch
    {
        null => null,
        { Outcome: null } => Localizer.Instance["Result_NotSent"],
        { Outcome: WriteOutcome.NotVerified, Write.After: null } => Localizer.Instance["Result_NotReadBack"],
        { Outcome: var o } => Localizer.Instance[o switch
        {
            WriteOutcome.Verified => "Result_Verified",
            WriteOutcome.NotVerified => "Result_NotVerified",
            WriteOutcome.Refused => "Result_Refused",
            WriteOutcome.RefusedButChanged => "Result_RefusedButChanged",
            WriteOutcome.RefusedUnchecked => "Result_RefusedUnchecked",
            _ => "Result_Unconfirmed",
        }],
    };

    /// <summary>Why the last change stopped, or why it is unconfirmed.</summary>
    public string? ResultProblem => applied?.Problem?.Text(preferences.Current.ShowTechnical);

    /// <summary>
    /// The fields the read-back shows other than expected: sent fields that did not take, and others that changed
    /// (bits no setting uses only with technical details).
    /// </summary>
    public IReadOnlyList<ChangeRow> Differs { get; private set; } = [];

    public bool HasDiffers => Differs.Count > 0;

    /// <summary>Bits no setting uses read back other than expected, which only technical details list.</summary>
    public bool DiffersHidesBits { get; private set; }

    /// <summary>Says when the session record stopped during the last change, so it is not fully recorded.</summary>
    public string? ResultNote => applied is { Unrecorded: true } ? Localizer.Instance["Result_Unrecorded"] : null;

    /// <summary>The last change may have changed this reader, and the reader was read after it.</summary>
    public bool CanUndo =>
        applied is { WasSent: true, Outcome: not WriteOutcome.Refused } a && review is null && !reader.IsStale
        && Last is { Params: not null } r && r.Device.Equals(a.Device);

    /// <summary>A note about the last action, such as that there was nothing to undo.</summary>
    public string? Notice => notice is { } key ? Localizer.Instance[key] : null;

    public string? Problem => reader.Problem?.Text(preferences.Current.ShowTechnical);

    private ReadResult? Last => reader.Last;

    /// <summary>The value the page shows: the edit, or else what the reader holds.</summary>
    internal int? Value(ParamField field) =>
        edits.TryGetValue(field, out var v) ? v : Last?.Params is { } p ? ParamFields.Value(p, field) : null;

    internal bool IsChanged(ParamField field) => edits.ContainsKey(field);

    /// <summary>What the reader holds for <paramref name="field"/>, as text.</summary>
    internal string ReadText(ParamField field) => Last?.Params is { } p
        ? ParamTexts.Value(field, ParamFields.Value(p, field), p.WiegandNoParity)
        : string.Empty;

    /// <summary><paramref name="value"/> as text, with the Wiegand names the edited settings call for.</summary>
    internal string ValueText(ParamField field, int value) =>
        ParamTexts.Value(field, value, Value(ParamField.WiegandNoParity) == 1);

    /// <summary>Sets a value to apply later, while editing; setting what the reader holds drops the edit.</summary>
    internal void Set(ParamField field, int value)
    {
        if (Step != SettingsStep.Edit)
        {
            return;
        }

        if (Last?.Params is { } p && ParamFields.Value(p, field) == value)
        {
            edits.Remove(field);
        }
        else
        {
            edits[field] = value;
        }

        notice = null;
        RefreshRows();
        Refresh();
    }

    /// <summary>The frame the app sends for <paramref name="edits"/>: always the compatible write.</summary>
    private static byte[] Frame(ReadResult r, ParamBlock before, IEnumerable<ParamEdit> edits) =>
        ParamEdits.Apply(r.Device, before, edits).ToWriteFrame(r.Capabilities, WritePolicy.Compatible);

    private void ReaderChanged(string? property)
    {
        if (applying || property is not (nameof(ReaderService.Last) or nameof(ReaderService.Port) or null or ""))
        {
            Refresh();
            return;
        }

        // A new read: a review stays only while the reader still holds what it was made against.
        if (review is { } rv && !(Last is { Params: { } p } r && r.Device.Equals(rv.Device) && p.Equals(rv.Before)))
        {
            if (rv.IsUndo)
            {
                edits.Clear();
            }

            review = null;
        }

        // What a notice said may no longer hold after a new read; one about a review that stays still does.
        if (review is null)
        {
            notice = null;
        }

        // Another reader, or none, drops the last result too (Rebuild drops the edits).
        if (Last is not { } now || (editsFor is { } d && !d.Equals(now.Device)))
        {
            applied = null;
            notice = null;
        }

        Rebuild();
    }

    /// <summary>
    /// Builds the rows for the reader as last read, keeping the edits it takes that still change it. Edits made for
    /// another reader are dropped, also when the read came during a change.
    /// </summary>
    private void Rebuild()
    {
        var r = Last;
        if (r is null || (editsFor is { } d && !d.Equals(r.Device)))
        {
            edits.Clear();
        }

        editsFor = r?.Device;
        if (r is not { Params: { } p })
        {
            Rows = [];
        }
        else
        {
            foreach (var (f, v) in edits.ToList())
            {
                if (!ParamEdits.Takes(r.Device, p, new ParamEdit(f, v)) || ParamFields.Value(p, f) == v)
                {
                    edits.Remove(f);
                }
            }

            Rows =
            [
                .. ParamEdits.Offered(r.Device, p)
                    .Select(f => new SettingRow(this, f, ParamEdits.Choices(r.Device, f))),
            ];
        }

        Refresh();
    }

    private void RefreshRows()
    {
        foreach (var row in Rows)
        {
            row.Refresh();
        }
    }

    private void Refresh() => OnPropertyChanged(string.Empty);

    /// <summary>
    /// Fixes the change to review: the reader, the settings it starts from, the edits and every field the write sets.
    /// Refuses (false, with a notice) when the write would not set every field asked for as asked.
    /// </summary>
    private bool Prepare(ReadResult r, ParamBlock before, bool isUndo)
    {
        ParamEdit[] list = [.. edits.Select(e => new ParamEdit(e.Key, e.Value))];
        var frame = Frame(r, before, list);
        var changes = ParamWrite.Changes(before, frame);
        var expected = ParamWrite.ExpectedAfter(before, frame);
        if (list.Any(e => !changes.Any(c => c.Field == e.Field && c.After == e.Value)))
        {
            notice = "Settings_NotWritten";
            Refresh();
            return false;
        }

        review = new ParamReview(
            r.Device, before, list, changes, before.WiegandNoParity, expected.WiegandNoParity, isUndo);
        notice = null;
        ListReview();
        Refresh();
        return true;
    }

    /// <summary>Lists the review's fields: those asked for, then those this write sets besides.</summary>
    private void ListReview()
    {
        if (review is not { } rv)
        {
            return;
        }

        var technical = preferences.Current.ShowTechnical;
        ChangeRow Row(ParamChange c) => new(
            () => ParamTexts.Caption(c.Field),
            () => ParamTexts.Value(c.Field, c.Before, rv.BeforeNoParity),
            () => ParamTexts.Value(c.Field, c.After, rv.AfterNoParity));

        var asked = rv.Edits.Select(e => e.Field).ToHashSet();
        Asked = [.. rv.Changes.Where(c => asked.Contains(c.Field)).Select(Row)];
        var also = rv.Changes.Where(c => !asked.Contains(c.Field)).ToList();
        Also = [.. also.Where(c => technical || !ParamTexts.IsTechnical(c.Field)).Select(Row)];
        HidesBits = !technical && also.Any(c => ParamTexts.IsTechnical(c.Field));
    }

    /// <summary>Lists the fields the last change's read-back shows other than expected.</summary>
    private void ListDiffers()
    {
        if (applied?.Write is not { } w)
        {
            Differs = [];
            DiffersHidesBits = false;
            return;
        }

        var technical = preferences.Current.ShowTechnical;
        var all = w.Mismatches.Concat(w.ChangedElsewhere).ToList();
        Differs =
        [
            .. all.Where(c => technical || !ParamTexts.IsTechnical(c.Field)).Select(c => new ChangeRow(
                () => ParamTexts.Caption(c.Field),
                () => ParamTexts.Value(c.Field, c.Before, w.Expected.WiegandNoParity),
                () => ParamTexts.Value(c.Field, c.After, w.After?.WiegandNoParity ?? false))),
        ];
        DiffersHidesBits = !technical && all.Any(c => ParamTexts.IsTechnical(c.Field));
    }

    private void ShowResult(ParamApply result)
    {
        applied = result;
        review = null;
        notice = null;
        var at = result.StoppedAt;
        StepState State(ApplyStep s) => s switch
        {
            _ when at is null || s < at => StepState.Done,
            _ when s == at && result.Outcome == WriteOutcome.Unconfirmed => StepState.Unknown,
            _ when s == at => StepState.Failed,
            _ => StepState.NotReached,
        };

        Steps = [.. Enum.GetValues<ApplyStep>().Select(s => new StepRow(s, State(s)))];
        ListDiffers();

        // A change that went out is done with; one that was not sent stays, to review again.
        if (result.WasSent)
        {
            edits.Clear();
        }

        Rebuild();
    }

    [RelayCommand]
    private Task ReviewAsync()
    {
        if (Step == SettingsStep.Edit && Last is { Params: { } before } r && CanReview)
        {
            _ = Prepare(r, before, false);
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task DiscardAsync()
    {
        edits.Clear();
        notice = null;
        Rebuild();
        return Task.CompletedTask;
    }

    /// <summary>Leaves the review: back to editing, or to the result an undo started from (the undo is dropped).
    /// </summary>
    [RelayCommand]
    private Task BackAsync()
    {
        if (review is { IsUndo: true })
        {
            edits.Clear();
        }

        review = null;
        notice = null;
        Rebuild();
        return Task.CompletedTask;
    }

    /// <summary>Applies the change under review, exactly as reviewed: the user's confirmation.</summary>
    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (review is not { } rv)
        {
            return;
        }

        applying = true;
        ParamApply? result;
        try
        {
            result = await reader.ApplyParamsAsync(rv.Device, rv.Before, rv.Edits);
        }
        finally
        {
            applying = false;
        }

        if (result is null)
        {
            notice = "Settings_Busy";
            Refresh();
            return;
        }

        ShowResult(result);
    }

    /// <summary>Stages the change back to the settings the last change started from, for review.</summary>
    [RelayCommand]
    private Task UndoAsync()
    {
        if (!CanUndo || applied is not { } a || Last is not { Params: { } now } r)
        {
            return Task.CompletedTask;
        }

        // Only what the write can set as asked: the compatible write sends an open time of 0 as 100 ms.
        var back = ParamEdits.Between(r.Device, now, a.Before);
        var changes = ParamWrite.Changes(now, Frame(r, now, back));
        back = [.. back.Where(e => changes.Any(c => c.Field == e.Field && c.After == e.Value))];
        if (back.Length == 0)
        {
            notice = ParamWrite.Differences(now, a.Before).Length == 0
                ? "Settings_NothingToUndo"
                : "Settings_CannotUndo";
            Refresh();
            return Task.CompletedTask;
        }

        edits.Clear();
        foreach (var e in back)
        {
            edits[e.Field] = e.Value;
        }

        if (!Prepare(r, now, true))
        {
            edits.Clear();
        }
        else if (ParamWrite.NotRestorable(now, Frame(r, now, back), a.Before).Length > 0)
        {
            // Some earlier settings stay out of reach (an open time of 0, settings not offered here, unused bits).
            notice = "Settings_UndoPartial";
            Refresh();
        }

        RefreshRows();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task DoneAsync()
    {
        applied = null;
        notice = null;
        Rebuild();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ReadAgainAsync() => reader.ReadAsync();

    [RelayCommand]
    private Task GoToReaderAsync()
    {
        showReader();
        return Task.CompletedTask;
    }

    /// <summary>A change fixed for review: the reader, the settings it starts from, the edits, what it sets.</summary>
    private sealed record ParamReview(
        DeviceInfo Device,
        ParamBlock Before,
        ParamEdit[] Edits,
        ParamChange[] Changes,
        bool BeforeNoParity,
        bool AfterNoParity,
        bool IsUndo);
}
