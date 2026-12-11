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
    private ChangeApply<ParamWriteResult>? applied;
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
            Result?.Refresh();
            Refresh();
        };
        Rebuild();
    }

    /// <summary>What a review stages: the user's edits, the last change's undo, or a restore from History.</summary>
    private enum Staged
    {
        Edits,
        Undo,
        Restore,
    }

    /// <summary>No reader was read: there is nothing to edit.</summary>
    public bool NotConnected => Last is null && reader.Connecting is null;

    /// <summary>The reader's parameters were refused or came too short: why, and to read again.</summary>
    public string? ParamsNote => Last is { } r ? ReaderPageViewModel.ParamsNote(r) : null;

    /// <summary>The reader was read, but Gatesmith offers none of its settings.</summary>
    public bool Unsupported => Last is not null && Rows.Count == 0 && ParamsNote is null && !reader.IsStale;

    /// <summary>A change was sent but the read after it failed: read again before anything else.</summary>
    public bool IsStale => reader.IsStale;

    public bool IsEditing => Editing && Rows.Count > 0 && !reader.IsStale;

    public bool IsReviewing => review is not null;

    /// <summary>The result of the last change is shown (a review of its undo or a restore shows instead).</summary>
    public bool IsResult => review is null && applied is not null;

    /// <summary>That a reader is connected, so it can be read again from the page's header.</summary>
    public bool IsConnected => reader.Port is not null;

    public bool IsBusy => reader.IsBusy;

    /// <summary>The reader the settings belong to: its model and firmware.</summary>
    public string? Subtitle => Last?.Device is { } d ? ReaderPageViewModel.Identity(d) : null;

    /// <summary>The reader's mode and what it means; the mode is not set here.</summary>
    public string? ModeNow => Last?.Params is { } p && ParamTexts.ModeHelp(p.Mode) is { } help
        ? Localizer.Instance.Format("Settings_ModeNow", ParamTexts.Mode(p.Mode), help)
        : null;

    public IReadOnlyList<SettingRow> Rows { get; private set; } = [];

    /// <summary>Some setting differs from what the reader holds.</summary>
    public bool HasChanges => edits.Count > 0;

    /// <summary>The settings changed and not sent yet, or that nothing is sent before a review.</summary>
    public string PendingText => HasChanges
        ? Localizer.Instance.Format(
            "Settings_NotSent", string.Join(", ", Rows.Where(r => r.IsChanged).Select(r => r.Caption)))
        : Localizer.Instance["Settings_Intro"];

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
        Localizer.Instance[review switch
        {
            { Kind: Staged.Undo } => "Settings_ReviewUndoTitle",
            { Kind: Staged.Restore } => "Settings_ReviewRestoreTitle",
            _ => "Settings_ReviewTitle",
        }];

    /// <summary>How the last change went, or null while none is shown.</summary>
    public ChangeResult? Result { get; private set; }

    /// <summary>The result's note; null while none shows (a binding through a null Result logs).</summary>
    public string? ResultNote => Result?.Note;

    /// <summary>
    /// The fields the read-back shows other than expected: sent fields that did not take, and others that changed
    /// (bits no setting uses only with technical details).
    /// </summary>
    public IReadOnlyList<ChangeRow> Differs { get; private set; } = [];

    public bool HasDiffers => Differs.Count > 0;

    /// <summary>Bits no setting uses read back other than expected, which only technical details list.</summary>
    public bool DiffersHidesBits { get; private set; }

    /// <summary>The last change may have changed this reader, and the reader was read after it.</summary>
    public bool CanUndo =>
        applied is { WasSent: true, Outcome: not WriteOutcome.Refused } a && review is null && !reader.IsStale
        && Last is { Params: not null } r && r.Device.Equals(a.Device);

    /// <summary>A note about the last action, such as that there was nothing to undo.</summary>
    public string? Notice => notice is { } key ? Localizer.Instance[key] : null;

    public string? Problem => reader.Problem?.Text(preferences.Current.ShowTechnical);

    private ReadResult? Last => reader.Last;

    /// <summary>Gets a value indicating whether neither a review nor a result is shown.</summary>
    private bool Editing => review is null && applied is null;

    /// <summary>Gets a value indicating whether the last read is not the reader the edits were made for.</summary>
    private bool OtherReader => Last is not { } r || (editsFor is { } d && !d.Equals(r.Device));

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
        if (!Editing)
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

    /// <summary>
    /// Why settings saved from <paramref name="from"/> (from any reader, when null) cannot be staged back now, as a
    /// text key; null when they can: the last read has settings, is up to date, is that model and firmware, no other
    /// operation runs, and this page offers its settings.
    /// </summary>
    internal string? RestoreBlocker(DeviceInfo? from) =>
        Last is not { Params: not null } r ? "History_RestoreConnect"
        : reader.IsBusy ? "Settings_Busy"
        : reader.IsStale ? "Reader_NoteStale"
        : from is not null && !from.Equals(r.Device) ? "History_RestoreOtherReader"
        : Rows.Count == 0 ? "History_RestoreNotHere"
        : null;

    /// <summary>
    /// Stages the change back to <paramref name="target"/>, settings saved from <paramref name="from"/> before an
    /// earlier change, for review, unless <see cref="RestoreBlocker"/> says why not. Apply replaces edits in progress,
    /// as any change does; Back keeps them.
    /// </summary>
    /// <returns>Null when staged; otherwise why not, as a text key.</returns>
    internal string? StageRestore(DeviceInfo from, ParamBlock target)
    {
        if (RestoreBlocker(from) is { } why)
        {
            return why;
        }

        StageBack(target, Staged.Restore);
        return null;
    }

    private void ReaderChanged(string? property)
    {
        if (applying || property is not (nameof(ReaderService.Last) or nameof(ReaderService.Port) or null or ""))
        {
            Refresh();
            return;
        }

        // A new read: a review stays only while the reader still holds what it was made against, and so does a notice.
        if (review is { } rv && !reader.Holds(rv.Device, rv.Plan.Before))
        {
            review = null;
        }

        if (review is null)
        {
            notice = null;
        }

        // Another reader, or none, drops the last result too (Rebuild drops the edits).
        if (OtherReader)
        {
            (applied, Result) = (null, null);
        }

        Rebuild();
    }

    /// <summary>
    /// Builds the rows for the reader as last read, keeping the edits it takes that still change it. Edits made for
    /// another reader are dropped, also when the read came during a change.
    /// </summary>
    private void Rebuild()
    {
        if (OtherReader)
        {
            edits.Clear();
        }

        var r = Last;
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
    /// Fixes the change to review: the reader and the write <paramref name="list"/> makes on <paramref name="before"/>.
    /// Refuses (false, with a notice) when the write would not set every field asked for as asked.
    /// </summary>
    private bool Prepare(ReadResult r, ParamBlock before, ParamEdit[] list, Staged kind)
    {
        var plan = ReaderService.Plan(r.Device, before, list);
        if (plan.Unmet.Length > 0)
        {
            notice = "Settings_NotWritten";
            Refresh();
            return false;
        }

        review = new ParamReview(r.Device, plan, kind);
        notice = null;
        ListReview();
        Refresh();
        return true;
    }

    /// <summary>
    /// The rows for <paramref name="changes"/>, and whether some were left out: fields no setting covers, which only
    /// technical details list.
    /// </summary>
    private (IReadOnlyList<ChangeRow> Rows, bool Hidden) Shown(
        IEnumerable<ParamChange> changes, bool beforeNoParity, bool afterNoParity)
    {
        var technical = preferences.Current.ShowTechnical;
        var all = changes.ToList();
        return (
            [.. all.Where(c => technical || !ParamTexts.IsTechnical(c.Field))
                .Select(c => ChangeRow.Of(c, beforeNoParity, afterNoParity))],
            !technical && all.Any(c => ParamTexts.IsTechnical(c.Field)));
    }

    /// <summary>Lists the review's fields: those asked for, then those this write sets besides.</summary>
    private void ListReview()
    {
        if (review is not { Plan: var plan })
        {
            return;
        }

        var (before, after) = (plan.Before.WiegandNoParity, plan.Expected.WiegandNoParity);
        var asked = plan.Edits.Select(e => e.Field).ToHashSet();
        Asked = Shown(plan.Changes.Where(c => asked.Contains(c.Field)), before, after).Rows;
        (Also, HidesBits) = Shown(plan.Changes.Where(c => !asked.Contains(c.Field)), before, after);
    }

    /// <summary>Lists the fields the last change's read-back shows other than expected.</summary>
    private void ListDiffers() => (Differs, DiffersHidesBits) = applied?.Write is { } w
        ? Shown(w.Mismatches.Concat(w.ChangedElsewhere), w.Expected.WiegandNoParity, w.After?.WiegandNoParity ?? false)
        : ([], false);

    private void ShowResult(ChangeApply<ParamWriteResult> result, ParamEdit[] reviewed)
    {
        applied = result;
        Result = ChangeResult.Of(result, () => preferences.Current.ShowTechnical);
        review = null;
        notice = null;
        ListDiffers();

        // A change that went out is done with; one that was not sent (an undo too) stays, to review again.
        edits.Clear();
        if (!result.WasSent)
        {
            foreach (var e in reviewed)
            {
                edits[e.Field] = e.Value;
            }
        }

        Rebuild();
    }

    [RelayCommand]
    private Task ReviewAsync()
    {
        if (Editing && Last is { Params: { } before } r && CanReview)
        {
            _ = Prepare(r, before, [.. edits.Select(e => new ParamEdit(e.Key, e.Value))], Staged.Edits);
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

    /// <summary>Leaves the review: back to editing, or to the result an undo (or a restore) started from.</summary>
    [RelayCommand]
    private Task BackAsync()
    {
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
        ChangeApply<ParamWriteResult>? result;
        try
        {
            result = await reader.ApplyParamsAsync(
                rv.Device, rv.Plan.Before, rv.Plan.Edits, rv.Kind == Staged.Restore);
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

        ShowResult(result, rv.Plan.Edits);
    }

    /// <summary>Stages the change back to the settings the last change started from, for review.</summary>
    [RelayCommand]
    private Task UndoAsync()
    {
        if (CanUndo && applied is { } a)
        {
            StageBack(a.Before, Staged.Undo);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Stages the change from what the reader holds now back to <paramref name="target"/>, for review: what the last
    /// change started from (undo), or settings saved before an earlier one (restore). A notice says when nothing, or
    /// not everything, can be set back.
    /// </summary>
    private void StageBack(ParamBlock target, Staged kind)
    {
        if (Last is not { Params: { } now } r)
        {
            return;
        }

        // Only what the write can set as asked: the compatible write sends an open time of 0 as 100 ms.
        var all = ReaderService.Plan(r.Device, now, ParamEdits.Between(r.Device, now, target));
        ParamEdit[] back = [.. all.Edits.Except(all.Unmet)];
        if (back.Length == 0)
        {
            notice = (ParamWrite.Differences(now, target).Length == 0, kind) switch
            {
                (true, Staged.Undo) => "Settings_NothingToUndo",
                (true, _) => "Settings_NothingToRestore",
                (false, Staged.Undo) => "Settings_CannotUndo",
                _ => "Settings_CannotRestore",
            };
            Refresh();
        }
        else if (Prepare(r, now, back, kind)
            && ParamWrite.NotRestorable(now, review!.Plan.Frame, target).Length > 0)
        {
            // Some earlier settings stay out of reach (an open time of 0, settings not offered here, unused bits).
            notice = kind == Staged.Undo ? "Settings_UndoPartial" : "Settings_RestorePartial";
            Refresh();
        }
    }

    [RelayCommand]
    private Task DoneAsync()
    {
        (applied, Result) = (null, null);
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

    /// <summary>A change fixed for review: the reader and the write, which Apply sends as it is.</summary>
    private sealed record ParamReview(DeviceInfo Device, ParamPlan Plan, Staged Kind);
}
