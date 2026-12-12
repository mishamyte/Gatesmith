namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// A parameters card made through a Z-2 desktop reader (B §5.5), on the Filters page. The switches start at the factory
/// settings, as the Z-2 cannot read what another reader holds; a review lists those that differ; Send sends their codes
/// to the Z-2, which writes them on the next card shown to it, and a reader in protected mode takes that card after its
/// Object card. Nothing can be read back here: that reader shows the result. OTP 2 Plus shows off, and cannot change,
/// while OTP 2 is off, as a reader keeps it off then; the codes still carry it as the original sends it.
/// </summary>
public sealed partial class ParametersCardViewModel : LocalizedObject, IFilterSwitches
{
    private readonly ReaderService reader;
    private readonly Func<bool> technical;
    private FilterSet card = FilterSet.Default;
    private DeviceInfo? reviewed;
    private CardRun? made;
    private bool busy;

    internal ParametersCardViewModel(ReaderService reader, Func<bool> technical)
    {
        this.reader = reader;
        this.technical = technical;
        Rows = [.. FilterFields.OnCard.Select(f => new FilterRow(this, f))];
    }

    /// <summary>The switches a card carries.</summary>
    public IReadOnlyList<FilterRow> Rows { get; }

    /// <summary>The switches can be set: no review or result is shown.</summary>
    public bool IsEditing => reviewed is null && made is null;

    public bool IsReviewing => reviewed is not null;

    public bool IsResult => reviewed is null && made is not null;

    public bool IsBusy => reader.IsBusy;

    /// <summary>Some switch is not at its factory setting.</summary>
    public bool HasChanges => !Taken.Equals(FilterSet.Default);

    /// <summary>The card can be reviewed now: the session record works and nothing else runs.</summary>
    public bool CanReview => IsEditing && reader.RecordProblem is null && !reader.IsBusy;

    /// <summary>Why no card can be made now: the session record or its log stopped.</summary>
    public string? RecordProblem => reader.RecordProblem is { } why
        ? new Problem("Settings_NoRecord", why).Text(technical())
        : null;

    /// <summary>The switches under review that are not at their factory settings.</summary>
    public IReadOnlyList<ChangeRow> Changes { get; private set; } = [];

    /// <summary>What the review lists: the switches that differ, or that every one is at its factory setting.</summary>
    public string ChangesCaption => L[Changes.Count > 0 ? "Card_Differs" : "Card_AllFactory"];

    /// <summary>Every code was accepted: the Z-2 waits for a card to write.</summary>
    public bool IsArmed => made?.Outcome == WriteOutcome.Applied;

    /// <summary>How sending the card went, in one sentence.</summary>
    public string? Headline => made is not { } m ? null : L[m switch
    {
        { Outcome: null } => "Result_NotSent",
        { Outcome: WriteOutcome.Applied } => "Card_Armed",
        { Write.NeedsObjectCard: true } => "Card_NoObject",
        { Outcome: WriteOutcome.Refused } => "Card_Refused",
        { Outcome: WriteOutcome.RefusedUnchecked } => "Card_Partly",
        _ => "Card_NoAnswer",
    }];

    /// <summary>What to do once the Z-2 is ready: make the card, then show it to the reader.</summary>
    public IReadOnlyList<HelpStep> NextSteps { get; } = [new(1, "Card_Next1"), new(2, "Card_Next2")];

    /// <summary>Why nothing was sent, or why the send is unconfirmed.</summary>
    public string? Problem => made?.Problem?.Text(technical());

    /// <summary>Says when the session record stopped while the codes went out.</summary>
    public string? Note => made is { Unrecorded: true } ? L["Result_Unrecorded"] : null;

    /// <summary>The codes sent and how many the Z-2 accepted, with technical details on.</summary>
    public string? Codes => technical() && made?.Write is { } w
        ? L.Format("Card_Codes", Hex.Format(FilterWrite.Z2OpCodes(w.Card)), w.Accepted, w.Frames.Length)
        : null;

    /// <summary>A note about the last action, such as that another operation was running.</summary>
    public string? Notice => busy ? L["Settings_Busy"] : null;

    FilterSet? IFilterSwitches.Shown => Taken;

    private static Localizer L => Localizer.Instance;

    /// <summary>The switches a reader holds after taking the card.</summary>
    private FilterSet Taken => FilterWrite.CardResult(card);

    bool IFilterSwitches.Allows(FilterField field) => IsEditing && (field != FilterField.Otp2Plus || card.Otp2);

    bool IFilterSwitches.IsChanged(FilterField field) => Taken.Get(field) != FilterSet.Default.Get(field);

    string? IFilterSwitches.Was(FilterField field) => Taken.Get(field) != FilterSet.Default.Get(field)
        ? L.Format("Card_Factory", FilterTexts.Value(FilterSet.Default.Get(field)))
        : null;

    void IFilterSwitches.Set(FilterField field, bool on)
    {
        if (((IFilterSwitches)this).Allows(field))
        {
            card = card.With(field, on);
            busy = false;
        }

        // The switch the user moved shows what the card holds, allowed or not.
        Refresh();
    }

    /// <summary>
    /// The reader was read again: a review or a result stays only while it is the Z-2 they belong to. The switches
    /// stay, for the next card.
    /// </summary>
    internal void ReaderChanged()
    {
        if (reviewed is { } d && reader.Last?.Device.Equals(d) != true)
        {
            reviewed = null;
        }

        if (made is { } m && reader.Last?.Device.Equals(m.Device) != true)
        {
            made = null;
        }

        Refresh();
    }

    /// <summary>Raises every property again, and each row's.</summary>
    internal void Refresh()
    {
        foreach (var row in Rows)
        {
            row.Refresh();
        }

        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private Task ReviewAsync()
    {
        if (CanReview && reader.Last is { } r)
        {
            reviewed = r.Device;
            Changes = [.. FilterPlan.Changes(FilterSet.Default, Taken).Select(c => ChangeRow.Of(c))];
            busy = false;
            Refresh();
        }

        return Task.CompletedTask;
    }

    /// <summary>Sets every switch back to its factory setting.</summary>
    [RelayCommand]
    private Task ResetAsync()
    {
        if (IsEditing)
        {
            card = FilterSet.Default;
            busy = false;
            Refresh();
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task BackAsync()
    {
        reviewed = null;
        busy = false;
        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>Sends the card under review, exactly as reviewed: the user's confirmation.</summary>
    [RelayCommand]
    private async Task SendAsync()
    {
        if (reviewed is not { } device)
        {
            return;
        }

        var run = await reader.MakeCardAsync(device, card);
        if (run is null)
        {
            busy = true;
            Refresh();
            return;
        }

        (made, reviewed, busy) = (run, null, false);
        Refresh();
    }

    /// <summary>Back to the switches, as they were, for another card.</summary>
    [RelayCommand]
    private Task DoneAsync()
    {
        made = null;
        busy = false;
        Refresh();
        return Task.CompletedTask;
    }
}
