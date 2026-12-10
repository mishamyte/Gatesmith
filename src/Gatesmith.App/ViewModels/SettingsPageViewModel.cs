namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader's settings: edit the ones offered for its model and firmware, review every field the change sets, then
/// apply it (backup, check, one send, read-back) and see how each step went. Nothing is sent before Apply, and undo
/// stages the reverse change for review: it never sends by itself.
/// </summary>
public sealed partial class SettingsPageViewModel : PageViewModel
{
    private readonly ReaderService reader;
    private readonly PreferencesViewModel preferences;
    private readonly Action showReader;
    private readonly Dictionary<ParamField, int> edits = [];
    private bool applying;
    private ParamApply? applied;
    private string? notice;

    public SettingsPageViewModel(ReaderService reader, PreferencesViewModel preferences, Action showReader)
        : base("Nav_Settings")
    {
        this.reader = reader;
        this.preferences = preferences;
        this.showReader = showReader;
        reader.PropertyChanged += (_, e) => ReaderChanged(e.PropertyName);
        preferences.PropertyChanged += (_, _) => Refresh();
        Rebuild();
    }

    public SettingsStep Step { get; private set; }

    /// <summary>No reader was read: there is nothing to edit.</summary>
    public bool NotConnected => reader.Last is null;

    /// <summary>The reader was read, but Gatesmith offers none of its settings.</summary>
    public bool Unsupported => reader.Last is not null && Rows.Count == 0;

    public bool IsEditing => Step == SettingsStep.Edit && Rows.Count > 0;

    public bool IsReviewing => Step == SettingsStep.Review;

    public bool IsResult => Step == SettingsStep.Result;

    public bool IsBusy => reader.IsBusy;

    /// <summary>The reader the settings belong to: its model and firmware.</summary>
    public string? Subtitle => reader.Last?.Device is { } d
        ? $"{(d.Model is { } m ? ModelName.Display(m) : Localizer.Instance["Reader_Unknown"])} · "
            + Localizer.Instance.Format("Reader_Firmware", d.Firmware)
        : null;

    public IReadOnlyList<SettingRow> Rows { get; private set; } = [];

    /// <summary>Some setting differs from what the reader holds.</summary>
    public bool HasChanges => edits.Count > 0;

    /// <summary>The fields the user changed, as the review lists them.</summary>
    public IReadOnlyList<ChangeRow> Asked { get; private set; } = [];

    /// <summary>The fields every write sets besides, as the review lists them.</summary>
    public IReadOnlyList<ChangeRow> Also { get; private set; } = [];

    public bool HasAlso => Also.Count > 0;

    /// <summary>The write also clears bits no setting uses, which only technical details list.</summary>
    public bool HidesBits { get; private set; }

    /// <summary>The change under review undoes the last one.</summary>
    public bool IsUndo { get; private set; }

    public string ReviewTitle => Localizer.Instance[IsUndo ? "Settings_ReviewUndoTitle" : "Settings_ReviewTitle"];

    /// <summary>How each step of the last change went.</summary>
    public IReadOnlyList<StepRow> Steps { get; private set; } = [];

    /// <summary>What the last change did, in one sentence.</summary>
    public string? Headline => applied switch
    {
        null => null,
        { Outcome: null } => Localizer.Instance["Result_NotSent"],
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

    public bool IsVerified => applied?.Outcome == WriteOutcome.Verified;

    /// <summary>Why the last change stopped, or why it is unconfirmed.</summary>
    public string? ResultProblem => applied?.Problem?.Text(preferences.Current.ShowTechnical);

    /// <summary>The last change may have changed the reader, and the reader was read since.</summary>
    public bool CanUndo =>
        applied is { Outcome: not (null or WriteOutcome.Refused) } && reader.Last?.Params is not null;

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

    /// <summary>Sets a value to apply later; setting what the reader holds drops the edit.</summary>
    internal void Set(ParamField field, int value)
    {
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
        OnPropertyChanged(nameof(HasChanges));
        OnPropertyChanged(nameof(Notice));
    }

    private ParamBlock Edited(ReadResult r, ParamBlock before) =>
        ParamEdits.Apply(r.Device, before, [.. edits.Select(e => new ParamEdit(e.Key, e.Value))]);

    private void ReaderChanged(string? property)
    {
        if (applying || property is not (nameof(ReaderService.Last) or nameof(ReaderService.Port) or null or ""))
        {
            Refresh();
            return;
        }

        // A new read: what is under review may no longer be what the reader holds.
        if (Step == SettingsStep.Review || Last is null)
        {
            Step = SettingsStep.Edit;
        }

        if (Last is null)
        {
            edits.Clear();
            applied = null;
        }

        Rebuild();
    }

    /// <summary>Builds the rows for the reader as last read, keeping the edits that still change something.</summary>
    private void Rebuild()
    {
        var r = Last;
        var p = r?.Params;
        if (r is null || p is null)
        {
            Rows = [];
        }
        else
        {
            var offered = ParamEdits.Offered(r.Device, p);
            foreach (var f in edits.Keys.Where(f => !offered.Contains(f) || ParamFields.Value(p, f) == edits[f]))
            {
                edits.Remove(f);
            }

            Rows = [.. offered.Select(f => new SettingRow(this, f, ParamEdits.Choices(r.Device, f)))];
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

    /// <summary>Lists every field the change sets: those asked for, then those every write sets besides.</summary>
    private void Prepare(ReadResult r, ParamBlock before)
    {
        var frame = Edited(r, before).ToWriteFrame(r.Capabilities, WritePolicy.Compatible);
        var changes = ParamWrite.Changes(before, frame);
        var technical = preferences.Current.ShowTechnical;
        ChangeRow Row(ParamChange c) => new(
            () => ParamTexts.Caption(c.Field),
            () => ParamTexts.Value(c.Field, c.Before, before.WiegandNoParity),
            () => ParamTexts.Value(c.Field, c.After, Value(ParamField.WiegandNoParity) == 1));

        Asked = [.. changes.Where(c => edits.ContainsKey(c.Field)).Select(Row)];
        var also = changes.Where(c => !edits.ContainsKey(c.Field)).ToList();
        Also = [.. also.Where(c => technical || !ParamTexts.IsTechnical(c.Field)).Select(Row)];
        HidesBits = !technical && also.Any(c => ParamTexts.IsTechnical(c.Field));
        Step = SettingsStep.Review;
        Refresh();
    }

    private void ShowResult(ParamApply result)
    {
        applied = result;
        var at = result.StoppedAt;
        StepState State(ApplyStep s) => s switch
        {
            _ when at is null || s < at => StepState.Done,
            _ when s == at && result.Outcome == WriteOutcome.Unconfirmed => StepState.Unknown,
            _ when s == at => StepState.Failed,
            _ => StepState.NotReached,
        };

        Steps = [.. Enum.GetValues<ApplyStep>().Select(s => new StepRow(s, State(s)))];
        Step = SettingsStep.Result;
        IsUndo = false;
        edits.Clear();
        Rebuild();
    }

    [RelayCommand]
    private Task ReviewAsync()
    {
        if (Last is { Params: { } before } r && edits.Count > 0)
        {
            IsUndo = false;
            Prepare(r, before);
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

    [RelayCommand]
    private Task BackAsync()
    {
        Step = SettingsStep.Edit;
        IsUndo = false;
        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>Applies the change under review: the user's confirmation.</summary>
    [RelayCommand]
    private async Task ApplyAsync()
    {
        if (Step != SettingsStep.Review || Last is not { Params: { } before } r)
        {
            return;
        }

        applying = true;
        ParamApply? result;
        try
        {
            result = await reader.ApplyParamsAsync(Edited(r, before));
        }
        finally
        {
            applying = false;
        }

        if (result is not null)
        {
            ShowResult(result);
        }
        else
        {
            // Another operation held the reader, or it failed before the change started: read again and review.
            Step = SettingsStep.Edit;
            Rebuild();
        }
    }

    /// <summary>Stages the change back to the settings the last change started from, for review.</summary>
    [RelayCommand]
    private Task UndoAsync()
    {
        if (applied is not { } a || Last is not { Params: { } now } r)
        {
            return Task.CompletedTask;
        }

        var back = ParamEdits.Between(r.Device, now, a.Before);
        edits.Clear();
        if (back.Length == 0)
        {
            notice = "Settings_NothingToUndo";
            Step = SettingsStep.Edit;
            Rebuild();
            return Task.CompletedTask;
        }

        foreach (var e in back)
        {
            edits[e.Field] = e.Value;
        }

        RefreshRows();
        IsUndo = true;
        Prepare(r, now);
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task DoneAsync()
    {
        applied = null;
        Step = SettingsStep.Edit;
        Rebuild();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task GoToReaderAsync()
    {
        showReader();
        return Task.CompletedTask;
    }
}
