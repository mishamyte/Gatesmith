namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// A parameters card made through a Z-2 desktop reader (B §5.5), on the Filters page. The switches start at the factory
/// settings, as the Z-2 cannot read what another reader holds; a review lists those that differ; Send sends the
/// reviewed card's codes to the Z-2, which writes them on the next key card made with its Object card, or old
/// parameters card, shown to it, and a reader in protected mode takes that card after its Object card. Nothing can be
/// read back here: that reader shows the result. OTP 2 Plus shows off, and cannot change, while OTP 2 is off, as a
/// reader keeps it off then (<see cref="FilterWrite.CardAllows"/>); the codes then carry it as the original sends it.
/// </summary>
public sealed partial class ParametersCardViewModel : LocalizedObject, IFilterSwitches
{
    private readonly ReaderService reader;
    private readonly Func<bool> technical;
    private FilterSet card = FilterSet.Default;
    private (DeviceInfo Device, FilterSet Card)? reviewed;
    private ChangeApply<ParametersCardResult>? made;
    private string? notice;

    internal ParametersCardViewModel(ReaderService reader, Func<bool> technical)
    {
        this.reader = reader;
        this.technical = technical;
        Rows = [.. FilterFields.OnCard.Select(f => new FilterRow(this, f))];
        Presets =
        [
            new Choice(
                () => L["Filters_PresetFactory"],
                () => Taken.Equals(FilterSet.Default),
                () => SetAll(FilterSet.Default),
                FilterTexts.FactoryHelp),
            new Choice(
                () => L["Filters_PresetOff"],
                () => FilterFields.OnCard.All(f => !Taken.Get(f)),
                () => SetAll(FilterTexts.AllOff(card, FilterFields.OnCard, FilterWrite.CardAllows)),
                () => L["Filters_PresetOffHelp"]),
        ];
    }

    /// <summary>The switches a card carries.</summary>
    public IReadOnlyList<FilterRow> Rows { get; }

    /// <summary>
    /// Every switch at once: the factory settings, or every switch the card carries off. Picked while the card matches
    /// it.
    /// </summary>
    public IReadOnlyList<Choice> Presets { get; }

    /// <summary>The switches can be set: no review or result is shown.</summary>
    public bool IsEditing => reviewed is null && made is null;

    public bool IsReviewing => reviewed is not null;

    public bool IsResult => made is not null;

    public bool IsBusy => reader.IsBusy;

    /// <summary>Some switch is not at its factory setting.</summary>
    public bool HasChanges => !Taken.Equals(FilterSet.Default);

    /// <summary>What the card holds that is not the factory setting, by caption, or that every switch is.</summary>
    public string PendingText => FilterPlan.CardChanges(card) is { Length: > 0 } changes
        ? L.Format("Card_NotFactory", string.Join(", ", changes.Select(c => FilterTexts.Caption(c.Field))))
        : L["Card_AllFactory"];

    /// <summary>The card can be reviewed now (<see cref="ReaderService.MayChange"/>).</summary>
    public bool CanReview => IsEditing && reader.MayChange;

    /// <summary>Why no card can be made now: the session record or its log stopped.</summary>
    public string? RecordProblem => reader.NoRecord?.Text(technical());

    /// <summary>The switches under review that are not at their factory settings.</summary>
    public IReadOnlyList<ChangeRow> Changes { get; private set; } = [];

    /// <summary>Every code was accepted: the Z-2 waits for a card to write.</summary>
    public bool IsArmed => made?.Outcome == WriteOutcome.Applied;

    /// <summary>
    /// The headline's mark, as History shows the same write: a green tick once the Z-2 waits for a card.
    /// </summary>
    public Tone HeadlineTone => made?.Outcome is { } o ? RecordTexts.ToneOf(o, readBack: false) : Tone.None;

    /// <summary>How sending the card went, in one sentence.</summary>
    public string? Headline => made is not { } m ? null : L[m switch
    {
        { Outcome: null } => "Result_NotSent",
        { Outcome: WriteOutcome.Applied } => "Card_Armed",
        { Write.NeedsObjectCard: true } => "Card_NoObject",
        { Outcome: WriteOutcome.Refused } => "Card_Refused",
        { Outcome: WriteOutcome.RefusedUnchecked } => "Card_Partly",
        _ when RecordStopped => "Card_RecordStopped",
        _ => "Card_NoAnswer",
    }];

    /// <summary>What to do once the Z-2 is ready: make the card, then show it to the reader.</summary>
    public IReadOnlyList<HelpStep> NextSteps { get; } = [new(1, "Card_Next1"), new(2, "Card_Next2")];

    /// <summary>
    /// Why nothing was sent. An unconfirmed send's headline says what to do, so its cause shows only with technical
    /// details on: the usual advice to read the reader again does not fit a Z-2.
    /// </summary>
    public string? Problem => made switch
    {
        { Outcome: WriteOutcome.Unconfirmed, Problem.Cause: var cause } => technical() ? cause : null,
        { Problem: { } p } => p.Text(technical()),
        _ => null,
    };

    /// <summary>
    /// Says when the session record or its log stopped while the codes went out, unless the headline says so.
    /// </summary>
    public string? Note => made is { Unrecorded: true } && !RecordStopped ? L["Result_Unrecorded"] : null;

    /// <summary>The card's codes and how many the Z-2 accepted, with technical details on.</summary>
    public string? Codes => technical() && made?.Write is { } w
        ? L.Format("Card_Codes", Hex.Format(w.Codes), w.Accepted, w.Codes.Length)
        : null;

    /// <summary>A note about the last action, such as that another operation was running.</summary>
    public string? Notice => notice is { } key ? L[key] : null;

    FilterSet? IFilterSwitches.Shown => Taken;

    private static Localizer L => Localizer.Instance;

    /// <summary>The switches a reader holds after taking the card.</summary>
    private FilterSet Taken => FilterWrite.CardResult(card);

    /// <summary>No answer confirmed the card, and the session record or its log stopped meanwhile.</summary>
    private bool RecordStopped => made is { Outcome: WriteOutcome.Unconfirmed, Unrecorded: true };

    bool IFilterSwitches.Allows(FilterField field) => Allows(field);

    string? IFilterSwitches.Was(FilterField field) => Taken.Get(field) != FilterSet.Default.Get(field)
        ? L.Format("Card_Factory", FilterTexts.Value(FilterSet.Default.Get(field)))
        : null;

    void IFilterSwitches.Set(FilterField field, bool on)
    {
        if (Allows(field))
        {
            card = card.With(field, on);
            notice = null;
        }

        // The switch the user moved shows what the card holds, allowed or not.
        Refresh();
    }

    /// <summary>
    /// The reader was read again: a review stays only while it is the Z-2 it belongs to, and a result until another
    /// reader is read (with none, as after a lost link, it still says what the Z-2 may do). The switches stay, for the
    /// next card.
    /// </summary>
    internal void ReaderChanged()
    {
        if (reviewed is { } rv && reader.Last?.Device.Equals(rv.Device) != true)
        {
            reviewed = null;
        }

        if (made is { } m && reader.Last is { } last && !last.Device.Equals(m.Device))
        {
            made = null;
        }

        Refresh();
    }

    /// <summary>Raises every property again, and each row's and preset's.</summary>
    internal void Refresh()
    {
        foreach (var row in Rows)
        {
            row.Refresh();
        }

        foreach (var preset in Presets)
        {
            preset.Refresh();
        }

        OnPropertyChanged(string.Empty);
    }

    /// <summary>Whether the switches may change now: while editing, and only as a card can carry them.</summary>
    private bool Allows(FilterField field) => IsEditing && FilterWrite.CardAllows(card, field);

    [RelayCommand]
    private Task ReviewAsync()
    {
        if (CanReview && reader.Last is { } r)
        {
            reviewed = (r.Device, card);
            Changes = [.. FilterPlan.CardChanges(card).Select(c => ChangeRow.Of(c))];
            notice = null;
            Refresh();
        }

        return Task.CompletedTask;
    }

    /// <summary>Sets every switch to <paramref name="target"/> while editing (a preset).</summary>
    private void SetAll(FilterSet target)
    {
        if (IsEditing)
        {
            card = target;
            notice = null;
        }

        // Refreshed even when nothing was set: the presets follow the card, never the click.
        Refresh();
    }

    [RelayCommand]
    private Task BackAsync()
    {
        reviewed = null;
        notice = null;
        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>Sends the card under review, exactly as reviewed: the user's confirmation.</summary>
    [RelayCommand]
    private async Task SendAsync()
    {
        if (reviewed is not { } rv)
        {
            return;
        }

        var run = await reader.MakeCardAsync(rv.Device, rv.Card);
        if (run is null)
        {
            notice = "Settings_Busy";
            Refresh();
            return;
        }

        (made, reviewed, notice) = (run, null, null);
        Refresh();
    }

    /// <summary>Back to the switches, as they were, for another card.</summary>
    [RelayCommand]
    private Task DoneAsync()
    {
        made = null;
        notice = null;
        Refresh();
        return Task.CompletedTask;
    }
}
