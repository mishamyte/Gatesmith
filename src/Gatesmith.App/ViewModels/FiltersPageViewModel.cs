namespace Gatesmith.App.ViewModels;

using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader's filters: which card types it accepts. What the page offers follows the reader: the switches one by
/// one (models 15 and 16, reviewed and applied as settings are), automatic setup in master mode (the CP-Z-2 and other
/// readers that set their filters only that way), a parameters card for another reader (a Z-2 desktop reader,
/// <see cref="Card"/>), or the filters as read, with why they cannot be changed here. Nothing is sent before Apply,
/// Start or Send. Edits, the review and the last result belong to one reader.
/// </summary>
public sealed partial class FiltersPageViewModel : PageViewModel, IReaderPage, IFilterSwitches
{
    /// <summary>The switches listed one by one; Filter 1 and Filter 2 are the filter mode.</summary>
    private static readonly FilterField[] Listed =
        [.. FilterFields.All.Where(f => f is not (FilterField.Filter1 or FilterField.Filter2))];

    private readonly ReaderService reader;
    private readonly PreferencesViewModel preferences;
    private readonly Action showReader;
    private readonly Action showFirmware;
    private FilterSet? edited;
    private DeviceInfo? editsFor;
    private FilterReview? review;
    private ChangeApply<FilterWriteResult>? applied;
    private ChangeApply<AutoSetResult>? autoSet;
    private bool applying;
    private string? notice;

    public FiltersPageViewModel(
        ReaderService reader, PreferencesViewModel preferences, Action showReader, Action showFirmware)
        : base("Nav_Filters")
    {
        this.reader = reader;
        this.preferences = preferences;
        this.showReader = showReader;
        this.showFirmware = showFirmware;
        Modes =
        [
            new Choice(
                () => FilterTexts.Caption(FilterField.Filter1),
                () => Shown is { Filter2: false },
                () => Set(FilterField.Filter2, false)),
            new Choice(
                () => FilterTexts.Caption(FilterField.Filter2),
                () => Shown is { Filter2: true },
                () => Set(FilterField.Filter2, true)),
        ];
        Rows = [.. Listed.Select(f => new FilterRow(this, f))];
        Card = new ParametersCardViewModel(reader, () => preferences.Current.ShowTechnical);

        // A card's result stays on show after a read that failed: the page follows the card's state too.
        Card.PropertyChanged += (_, _) => OnPropertyChanged(nameof(IsCard));
        reader.PropertyChanged += (_, e) => ReaderChanged(e.PropertyName);
        preferences.PropertyChanged += (_, _) =>
        {
            // Technical details on or off changes what problems say and whether the bytes are listed.
            Result?.Refresh();
            Card.Refresh();
            Refresh();
        };
        Rebuild();
    }

    /// <summary>No reader was read: there is nothing to show.</summary>
    public bool NotConnected => Last is null && reader.Connecting is null;

    /// <summary>A change was sent but the read after it failed: read again before anything else.</summary>
    public bool IsStale => reader.IsStale;

    /// <summary>That a reader is connected, so it can be read again from the page's header.</summary>
    public bool IsConnected => reader.Port is not null;

    public bool IsBusy => reader.IsBusy;

    /// <summary>The reader the filters belong to: its model and firmware.</summary>
    public string? Subtitle => Last?.Device is { } d ? ReaderPageViewModel.Identity(d) : null;

    /// <summary>Why this page cannot change the reader's filters; null when it can, or no reader was read.</summary>
    public string? Note => Last is not { } r || reader.IsStale ? null : r switch
    {
        { Device.Model: null } => L["Reader_NoteUnknown"],
        { Capabilities.FilterWrite: FilterWriteKind.OpCodes } => null,
        { Capabilities.FilterWrite: FilterWriteKind.NotSupported } => L["Filters_ReadOnly"],
        { Params: null } => ReaderPageViewModel.ParamsNote(r),
        { Capabilities.FilterWrite: FilterWriteKind.Tlv } when ReadBlock is null => L["Filters_NotRead"],
        _ => null,
    };

    /// <summary>
    /// The filters as read, beside a page that cannot switch them one by one; not while the read may be out of date.
    /// </summary>
    public bool ShowsFiltersNow => NowSet is not null && !CanSwitch && !IsStale;

    /// <summary>
    /// Why no filters show though the read asked for them, where no note already says why: a refusal, which a CP-Z-2
    /// on older firmware (1.6.5) gives to every read in protected mode, or no usable reply (none, a broken one, or a
    /// block that cannot be decoded), which reading again may mend. Null otherwise.
    /// </summary>
    public string? FiltersMissing => Missing switch
    {
        null => null,
        BlockRead.Refused => L["Filters_Refused"],
        _ => L["Filters_NoAnswer"],
    };

    /// <summary>
    /// The reader's firmware refuses to give its filters, and this app can install another: the page offers the
    /// Firmware page, as reading again in protected mode is refused too (master mode: TESTPLAN L5).
    /// </summary>
    public bool OffersFirmware => Missing == BlockRead.Refused && reader.CanFlash;

    /// <summary>The filters did not come this time but may next time: the page offers to read again.</summary>
    public bool OffersReadAgain => Missing is { } m && m != BlockRead.Refused;

    /// <summary>The filters that are on, as read.</summary>
    public IReadOnlyList<string> On => Captions(on: true);

    /// <summary>The filters that are off, as read.</summary>
    public IReadOnlyList<string> Off => Captions(on: false);

    public bool HasOff => NowSet is { } s && !FilterFields.All.All(s.Get);

    /// <summary>The filters as read come from a model whose filter layout Gatesmith knows only by assumption.</summary>
    public bool FiltersUnsure => ShowsFiltersNow && Last is { Capabilities.ReadsFilters: false } && !AutoUnsure;

    /// <summary>No filter is on, as read.</summary>
    public bool NoneOn => NowSet is { } s && !FilterFields.All.Any(s.Get);

    /// <summary>A Z-2 desktop reader was read: the page makes parameters cards with it (<see cref="Card"/>).</summary>
    public bool IsCard =>
        (Note is null && Last is { } r && ReaderService.MakesCards(r.Device) && !IsStale) || Card.IsResult;

    /// <summary>The parameters card a Z-2 desktop reader makes.</summary>
    public ParametersCardViewModel Card { get; }

    /// <summary>The switches can be set one by one here: a review or a result is not shown.</summary>
    public bool IsEditing => CanSwitch && review is null && applied is null;

    public bool IsReviewing => review is not null;

    /// <summary>The result of the last change or automatic setup is shown.</summary>
    public bool IsResult => review is null && Result is not null;

    /// <summary>
    /// Automatic setup is this reader's way to set its filters, and no result of it is shown: Done comes first, so
    /// that Enter cannot send it again.
    /// </summary>
    public bool IsAuto => CanAutoSet && autoSet is null;

    /// <summary>What automatic setup does; without the filters read, that what it changes may not show.</summary>
    public string AutoIntro => L[NowSet is null ? "Filters_AutoIntroBlind" : "Filters_AutoIntro"];

    /// <summary>
    /// That it cannot be undone, and where what it changed shows: here and in History, or History only.
    /// </summary>
    public string AutoWarning => L[NowSet is null ? "Filters_AutoWarningBlind" : "Filters_AutoWarning"];

    /// <summary>What to do for automatic setup: master mode, then Start.</summary>
    public IReadOnlyList<HelpStep> AutoSteps { get; } = [new(1, "Filters_AutoStep1"), new(2, "Filters_AutoStep2")];

    /// <summary>The filter mode: Filter 1 or Filter 2.</summary>
    public IReadOnlyList<Choice> Modes { get; }

    public IReadOnlyList<FilterRow> Rows { get; }

    /// <summary>Some switch differs from what the reader holds.</summary>
    public bool HasChanges => edited is not null;

    /// <summary>The switches changed and not sent yet, or that nothing is sent before a review.</summary>
    public string PendingText => NotSentText(FilterFields.All.Where(IsChanged).Select(FilterTexts.Caption));

    /// <summary>Why no change can be made now: the session record or its log stopped.</summary>
    public string? RecordProblem => reader.NoRecord?.Text(preferences.Current.ShowTechnical);

    public bool CanReview => HasChanges && reader.RecordProblem is null && !reader.IsBusy;

    /// <summary>Automatic setup can start now.</summary>
    public bool CanStart => IsAuto && reader.RecordProblem is null && !reader.IsBusy;

    /// <summary>The switches the change under review sets.</summary>
    public IReadOnlyList<ChangeRow> Changes { get; private set; } = [];

    /// <summary>How the last change or automatic setup went, or null while none is shown.</summary>
    public ChangeResult? Result { get; private set; }

    /// <summary>The result's note; null while none shows (a binding through a null Result logs).</summary>
    public string? ResultNote => Result?.Note;

    /// <summary>The switches the read-back shows other than sent.</summary>
    public IReadOnlyList<ChangeRow> Differs { get; private set; } = [];

    public bool HasDiffers => Differs.Count > 0;

    /// <summary>The switches automatic setup changed, read before and after it.</summary>
    public IReadOnlyList<ChangeRow> AutoChanges { get; private set; } = [];

    public bool HasAutoChanges => AutoChanges.Count > 0;

    /// <summary>
    /// What automatic setup did to the filters when no switch is listed: nothing, a setting no switch shows (as it
    /// does on a CP-Z-2 MF-I, SPEC §8 row 19), or unknown.
    /// </summary>
    public string? AutoEffect => autoSet?.Write switch
    {
        { Before: null, After: not null } => L["Filters_BeforeUnknown"],
        { Before: { } b, After: { } a } when !(b.HasValidHeader && a.HasValidHeader) => L["Filters_NotDecoded"],
        { Before: { } b, After: { } a } when AutoChanges.Count == 0 =>
            b.Equals(a) ? L["Filters_NothingChanged"] : L["Filters_HiddenChanged"],
        _ => null,
    };

    /// <summary>
    /// The switches were read on a model whose filter block Gatesmith knows only by assumption (the original reads
    /// only models 1, 2, 15 and 16).
    /// </summary>
    public bool AutoUnsure => HasAutoChanges && autoSet?.Device is { } d && !CapabilitiesModule.Of(d).ReadsFilters;

    /// <summary>The bytes of the filter block automatic setup changed, with technical details on.</summary>
    public string? AutoBytes
    {
        get
        {
            if (!preferences.Current.ShowTechnical || autoSet?.Write is not { Before: { } b, After: { } a })
            {
                return null;
            }

            var (before, after) = (b.Raw, a.Raw);
            var changed = Enumerable.Range(0, before.Length).Where(i => before[i] != after[i])
                .Select(i => string.Create(CultureInfo.InvariantCulture, $"0x{i:X2} {before[i]:X2} → {after[i]:X2}"))
                .ToList();
            return changed.Count > 0 ? L.Format("Filters_Bytes", string.Join(", ", changed)) : null;
        }
    }

    /// <summary>A note about the last action, such as that another operation was running.</summary>
    public string? Notice => notice is { } key ? L[key] : null;

    public string? Problem => reader.Problem?.Text(preferences.Current.ShowTechnical);

    FilterSet? IFilterSwitches.Shown => Shown;

    /// <summary>The switches as the reader holds them, when it takes them one by one and they were read.</summary>
    internal FilterSet? Current => CanSwitch && ReadBlock is not null ? NowSet : null;

    /// <summary>The switches the page shows: as edited, or else as the reader holds them.</summary>
    internal FilterSet? Shown => edited ?? Current;

    private static Localizer L => Localizer.Instance;

    private ReadResult? Last => reader.Last;

    /// <summary>The filter block, when it was read in protected mode and reads as switches.</summary>
    private FilterBlock? ReadBlock =>
        Last is { FiltersReadByDefault: true, Filters: { HasValidHeader: true } f } ? f : null;

    private FilterSet? NowSet => FilterTexts.AsRead(Last);

    /// <summary>
    /// How the filter read went when it was asked for and gave no filters, where no note already says why; null
    /// otherwise.
    /// </summary>
    private BlockRead? Missing =>
        Last is { FiltersRead: not BlockRead.NotSent and var read } && NowSet is null && Note is null && !IsStale
            ? read
            : null;

    private bool CanSwitch => Note is null && Last is { Capabilities.FilterWrite: FilterWriteKind.Tlv } && !IsStale;

    private bool CanAutoSet =>
        Note is null && Last is { Capabilities.FilterWrite: FilterWriteKind.AutoOnly, Params: not null } && !IsStale;

    /// <summary>Gets a value indicating whether the last read is not the reader the edits were made for.</summary>
    private bool OtherReader => Last is not { } r || (editsFor is { } d && !d.Equals(r.Device));

    bool IFilterSwitches.Allows(FilterField field) => Allows(field);

    string? IFilterSwitches.Was(FilterField field) => IsChanged(field) && Current is { } c
        ? L.Format("Settings_Was", FilterTexts.Value(c.Get(field)))
        : null;

    void IFilterSwitches.Set(FilterField field, bool on) => Set(field, on);

    /// <summary>
    /// The other switches allow changing <paramref name="field"/> (B §5.3, except that Filter 2 also locks OTP 2 Plus,
    /// which B §5.3's rule 4 unlocks whenever OTP 2 is on).
    /// </summary>
    internal bool Allows(FilterField field) => Shown is { } s && field switch
    {
        FilterField.Filter2Exception => s.Filter2,
        FilterField.Zero or FilterField.Otp1 or FilterField.Otp2 or FilterField.Mf3 => !s.Filter2,
        FilterField.Otp2Plus => !s.Filter2 && s.Otp2,
        FilterField.CounterMake or FilterField.CounterDelete => s.Counter,
        _ => true,
    };

    internal bool IsChanged(FilterField field) => edited is { } e && Current is { } c && e.Get(field) != c.Get(field);

    /// <summary>
    /// Sets a switch while editing, then the interlocks: Filter 2 turns Filter 1 off, Filter 1 turns Filter 2
    /// exception off. Setting what the reader holds drops the edit.
    /// </summary>
    internal void Set(FilterField field, bool on)
    {
        if (!IsEditing || Current is not { } current || Shown is not { } shown || !Allows(field))
        {
            // The switch the user moved shows what the page holds again.
            RefreshRows();
            return;
        }

        var next = shown.With(field, on);
        if (field == FilterField.Filter2)
        {
            next = next.With(FilterField.Filter1, !on);
        }

        next = next.WithInterlocks();
        edited = next.Equals(current) ? null : next;
        notice = null;
        RefreshRows();
        Refresh();
    }

    private void ReaderChanged(string? property)
    {
        if (applying || property is not (nameof(ReaderService.Last) or nameof(ReaderService.Port) or null or ""))
        {
            // Busy, the record's state: the card's buttons follow them too.
            Card.Refresh();
            Refresh();
            return;
        }

        // A new read: a review stays only while the reader still holds what it was made against, and so does a notice.
        if (review is { } rv && !(reader.Holds(rv.Device, rv.Settings) && rv.Before.Equals(Last?.Filters)))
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
            (applied, autoSet, Result) = (null, null, null);
            ListResult();
        }

        Card.ReaderChanged();
        Rebuild();
    }

    /// <summary>Keeps the edits while they belong to the reader as last read and still change it.</summary>
    private void Rebuild()
    {
        if (OtherReader || Current is not { } current || (edited is { } e && e.Equals(current)))
        {
            edited = null;
        }

        editsFor = Last?.Device;
        RefreshRows();
        Refresh();
    }

    private void RefreshRows()
    {
        foreach (var row in Rows)
        {
            row.Refresh();
        }

        foreach (var mode in Modes)
        {
            mode.Refresh();
        }
    }

    private void Refresh() => OnPropertyChanged(string.Empty);

    /// <summary>The captions of the filters that are on, or off, as read.</summary>
    private IReadOnlyList<string> Captions(bool on) =>
        NowSet is { } s ? [.. FilterFields.All.Where(f => s.Get(f) == on).Select(FilterTexts.Caption)] : [];

    /// <summary>Lists what the last change's read-back or automatic setup shows.</summary>
    private void ListResult()
    {
        Differs = applied?.Write is { } w ? [.. w.Mismatches.Select(c => ChangeRow.Of(c))] : [];
        AutoChanges = [];
        if (autoSet is { Write: { Before: { } b, After: { } a } } && b.HasValidHeader && a.HasValidHeader)
        {
            var layout = CapabilitiesModule.Of(autoSet.Device).FilterLayout;
            AutoChanges =
                [.. FilterPlan.Changes(b.Decode(layout), a.Decode(layout)).Select(c => ChangeRow.Of(c))];
        }
    }

    [RelayCommand]
    private Task ReviewAsync()
    {
        if (IsEditing && CanReview && Last is { Params: { } settings } r && ReadBlock is { } before
            && edited is { } e)
        {
            review = new FilterReview(r.Device, settings, before, e);
            Changes = [.. ReaderService.FilterChanges(r.Device, before, e).Select(c => ChangeRow.Of(c))];
            notice = null;
            Refresh();
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task DiscardAsync()
    {
        edited = null;
        notice = null;
        RefreshRows();
        Refresh();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task BackAsync()
    {
        review = null;
        notice = null;
        Refresh();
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
        ChangeApply<FilterWriteResult>? result;
        try
        {
            result = await reader.ApplyFiltersAsync(rv.Device, rv.Settings, rv.Before, rv.Edited);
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

        applied = result;
        Result = ChangeResult.Of(
            result,
            () => preferences.Current.ShowTechnical,
            result.Outcome == WriteOutcome.Verified ? "Filters_Verified" : null);
        review = null;
        notice = null;

        // A change that went out is done with; one that was not sent stays, to review again.
        if (result.WasSent)
        {
            edited = null;
        }

        ListResult();
        Rebuild();
    }

    /// <summary>Runs automatic setup: the user put the reader into master mode and pressed Start.</summary>
    [RelayCommand]
    private async Task StartAsync()
    {
        if (!CanStart || Last is not { Params: { } settings } r)
        {
            return;
        }

        applying = true;
        ChangeApply<AutoSetResult>? result;
        try
        {
            result = await reader.AutoSetFiltersAsync(r.Device, settings);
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

        autoSet = result;
        var headline = result.Outcome switch
        {
            WriteOutcome.Applied => "Filters_AutoDone",
            WriteOutcome.Refused => "Filters_AutoRefused",
            WriteOutcome.NotVerified => "Filters_AutoNotReadBack",
            _ => null,
        };
        Result = ChangeResult.Of(result, () => preferences.Current.ShowTechnical, headline);
        notice = null;
        ListResult();
        Rebuild();
    }

    [RelayCommand]
    private Task DoneAsync()
    {
        (applied, autoSet, Result) = (null, null, null);
        notice = null;
        ListResult();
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

    [RelayCommand]
    private Task GoToFirmwareAsync()
    {
        showFirmware();
        return Task.CompletedTask;
    }

    /// <summary>A change fixed for review: the reader, its settings and filters, and the switches to send.</summary>
    private sealed record FilterReview(DeviceInfo Device, ParamBlock Settings, FilterBlock Before, FilterSet Edited);
}
