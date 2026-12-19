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
public sealed partial class FiltersPageViewModel : ConnectedPageViewModel, IFilterSwitches
{
    /// <summary>
    /// How long Gatesmith waits for master mode, in seconds of the wait: time to reach the reader and show it its
    /// Object card. A read comes every <see cref="ReadEvery"/> seconds, the last at the end, so a card shown at any
    /// time in the wait is read well inside the about 15 s the reader stays in master mode.
    /// </summary>
    internal const int WaitSeconds = 30;

    /// <summary>Every how many seconds of the wait the reader is read: 10 reads in all.</summary>
    internal const int ReadEvery = 3;

    private readonly ReaderService reader;

    /// <summary>
    /// The wait for master mode while it runs, or once it ran out without the filters (until a read outside it, Stop,
    /// or another reader); null otherwise.
    /// </summary>
    private MasterWait? wait;

    private FilterSet? edited;
    private DeviceInfo? editsFor;
    private FilterReview? review;
    private ChangeApply<FilterWriteResult>? applied;
    private ChangeApply<AutoSetResult>? autoSet;
    private bool applying;

    public FiltersPageViewModel(
        ReaderService reader, PreferencesViewModel preferences, Action showReader, Action showFirmware)
        : base("Nav_Filters", reader, preferences, showReader, showFirmware)
    {
        this.reader = reader;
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
        Rows = [.. FilterTexts.Listed.Select(f => new FilterRow(this, f))];
        Presets =
        [
            new Choice(
                () => L["Filters_PresetFactory"],
                () => Shown is { } s && s.Equals(FilterSet.Default),
                () => SetAll(FilterSet.Default),
                FilterTexts.FactoryHelp),
            new Choice(
                () => L["Filters_PresetOff"],
                () => Shown is { } s && FilterTexts.Listed.All(f => !s.Get(f) || !Allows(s, f)),
                () => SetAll(Shown is { } s ? FilterTexts.AllOff(s, FilterTexts.Listed, Allows) : null),
                () => L[Shown is { Filter2: true } ? "Filters_PresetOffFilter2" : "Filters_PresetOffHelp"]),
        ];
        Card = new ParametersCardViewModel(reader, () => Technical);

        // A card's result stays on show after a failed read or a lost link: the page follows the card's state too.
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

    /// <summary>
    /// The reader's problem, or else why a read of the wait for master mode failed, kept while it waits and once it ran
    /// out: the next read clears the reader's, and a wait that ends without the filters may have missed them by it.
    /// </summary>
    public override string? Problem => (reader.Problem ?? wait?.Failed)?.Text(Technical);

    /// <summary>
    /// Why this page cannot change the reader's filters, and on models 1, 2, 15 and 16 why they are not shown; null
    /// when it can, when no reader was read, while the read may be out of date (a notice says so then), or when the
    /// reader gives them only in master mode (<see cref="MasterModeNote"/> says so, with the wait for it).
    /// </summary>
    public override string? ReadNote => Fresh is not { } r ? null : r switch
    {
        { Device.Model: null } => L["Reader_NoteUnknown"],
        { Capabilities.MakesCards: true } => null,
        { FiltersNeedMasterMode: true } => null,
        { Capabilities: { FilterWrite: FilterWriteKind.NotSupported, ReadsFilters: true } }
            when FilterTexts.AsRead(r) is null && FiltersNotShown(r) is { } why => $"{L["Filters_ReadOnly"]}\n{why}",
        { Capabilities.FilterWrite: FilterWriteKind.NotSupported } => L["Filters_ReadOnly"],
        { Capabilities.FilterWrite: not FilterWriteKind.Tlv } => ReaderPageViewModel.ParamsNote(r),
        _ => FiltersNotShown(r),
    };

    /// <summary>
    /// The reader refused its filters, which it gives only in master mode (<c>ReadResult.FiltersNeedMasterMode</c>,
    /// models 1, 2, 15 and 16 in protected mode): how to get them, or what to try after a wait that ended without
    /// them, under the note that the page cannot change the filters where it cannot; while Gatesmith waits for master
    /// mode, only how long it still waits. Null otherwise, and while the read may be out of date.
    /// </summary>
    public string? MasterModeNote => Fresh is not { FiltersNeedMasterMode: true } r ? null
        : wait is { Left: { } left } ? L.Format("Filters_Waiting", left)
        : (r.Capabilities.FilterWrite == FilterWriteKind.NotSupported ? $"{L["Filters_ReadOnly"]}\n" : string.Empty)
            + (wait is not null ? L.Format("Filters_WaitedOut", WaitSeconds) : L["Filters_MasterMode"]);

    /// <summary>
    /// Gatesmith waits for master mode, reading the reader every few seconds (<see cref="WaitTickAsync"/>).
    /// </summary>
    public bool IsWaiting => wait is { Left: not null };

    /// <summary>A wait for master mode may start: the reader answers, its read is up to date, nothing runs.</summary>
    public bool CanWait => !IsBusy && reader.State == ReaderState.Current;

    /// <summary>
    /// The filters as read, beside a page that cannot switch them one by one; not while the read may be out of date.
    /// </summary>
    public bool ShowsFiltersNow => Fresh is not null && NowSet is not null && !CanSwitch;

    /// <summary>
    /// Why no filters show though the read asked for them, where no note already says why: the firmware refuses them
    /// (<see cref="ReadResult.FirmwareRefusesFilters"/>), or no usable reply came, which reading again may mend.
    /// </summary>
    public string? FiltersMissing => FiltersAbsent ? L[FirmwareRefuses ? "Filters_Refused" : "Filters_NoAnswer"] : null;

    /// <summary>The firmware refuses the filters and this app installs firmware: it offers the Firmware page.</summary>
    public bool OffersFirmware => FirmwareRefuses && reader.CanFlash;

    /// <summary>The filters did not come this time but may next time: the page offers to read again.</summary>
    public bool OffersReadAgain => FiltersAbsent && !FirmwareRefuses;

    /// <summary>The filters that are on, as read.</summary>
    public IReadOnlyList<string> On => Captions(on: true);

    /// <summary>The filters that are off, as read.</summary>
    public IReadOnlyList<string> Off => Captions(on: false);

    public bool HasOff => NowSet is { } s && !FilterFields.All.All(s.Get);

    /// <summary>The filters as read come from a model whose filter layout Gatesmith knows only by assumption.</summary>
    public bool FiltersUnsure => ShowsFiltersNow && Last is { Capabilities.ReadsFilters: false } && !AutoUnsure;

    /// <summary>No filter is on, as read.</summary>
    public bool NoneOn => NowSet is { } s && !FilterFields.All.Any(s.Get);

    /// <summary>
    /// The page shows the parameters card (<see cref="Card"/>): a Z-2 that makes cards (model 10 or 11) was read and is
    /// up to date, or a card's result shows, which stays until Done, or until another reader is read (after a failed
    /// read or a lost link too).
    /// </summary>
    public bool IsCard =>
        (!Noted && Fresh is { Capabilities.MakesCards: true }) || Card.IsResult;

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

    /// <summary>
    /// Every switch at once: the factory settings, or every switch but the filter mode off (those the filter mode
    /// locks stay). Picked while the switches match it. Nothing is sent before a review.
    /// </summary>
    public IReadOnlyList<Choice> Presets { get; }

    public IReadOnlyList<FilterRow> Rows { get; }

    /// <summary>Some switch differs from what the reader holds.</summary>
    public bool HasChanges => edited is not null;

    /// <summary>The switches changed and not sent yet, or that nothing is sent before a review.</summary>
    public string PendingText => NotSentText(FilterFields.All.Where(IsChanged).Select(FilterTexts.Caption));

    public bool CanReview => HasChanges && reader.MayChange;

    /// <summary>Automatic setup can start now.</summary>
    public bool CanStart => IsAuto && reader.MayChange;

    /// <summary>The switches the change under review sets.</summary>
    public IReadOnlyList<ChangeRow> Changes { get; private set; } = [];

    /// <summary>How the last change or automatic setup went, or null while none is shown.</summary>
    public ChangeResult? Result { get; private set; }

    /// <summary>The result's note; null while none shows (a binding through a null Result logs).</summary>
    public string? ResultNote => Result?.Note;

    /// <summary>The switches the read-back shows other than sent.</summary>
    public IReadOnlyList<ChangeRow> Differs { get; private set; } = [];

    /// <summary>The switches automatic setup changed, read before and after it.</summary>
    public IReadOnlyList<ChangeRow> AutoChanges { get; private set; } = [];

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
    public bool AutoUnsure =>
        AutoChanges.Count > 0 && autoSet?.Device is { } d && !CapabilitiesModule.Of(d).ReadsFilters;

    /// <summary>The bytes of the filter block automatic setup changed, with technical details on.</summary>
    public string? AutoBytes
    {
        get
        {
            if (!Technical || autoSet?.Write is not { Before: { } b, After: { } a })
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

    FilterSet? IFilterSwitches.Shown => Shown;

    /// <summary>The switches as the reader holds them, when it takes them one by one and they were read.</summary>
    internal FilterSet? Current => CanSwitch && ReadBlock is not null ? NowSet : null;

    /// <summary>The switches the page shows: as edited, or else as the reader holds them.</summary>
    internal FilterSet? Shown => edited ?? Current;

    private static Localizer L => Localizer.Instance;

    private ReadResult? Last => reader.Last;

    private ReadResult? Fresh => reader.Fresh;

    /// <summary>The filter block, when it was read in protected mode and reads as switches.</summary>
    private FilterBlock? ReadBlock =>
        Last is { FiltersReadByDefault: true, Filters: { HasValidHeader: true } f } ? f : null;

    private FilterSet? NowSet => FilterTexts.AsRead(Last);

    /// <summary>
    /// The filters were asked for and did not come, and no note shows. Only models 1, 2, 4, 15 and 16 are asked, in
    /// protected mode (nothing probes), and 1, 2, 15 and 16 then always get a note that says why: this is a CP-Z-2
    /// MF-I, where a refusal is the firmware's (<see cref="FirmwareRefuses"/>).
    /// </summary>
    private bool FiltersAbsent =>
        Fresh is { FiltersRead: not BlockRead.NotSent } && NowSet is null && !Noted;

    /// <summary>
    /// The firmware refuses the filters, so they are missing; it refuses automatic setup too (TESTPLAN L6).
    /// </summary>
    private bool FirmwareRefuses => Fresh is { FirmwareRefusesFilters: true };

    private bool CanSwitch => Fresh is { Capabilities.FilterWrite: FilterWriteKind.Tlv } && !Noted;

    /// <summary>
    /// <see cref="ReadNote"/> or <see cref="MasterModeNote"/> shows: the page offers no switches, card or setup.
    /// </summary>
    private bool Noted => ReadNote is not null || Fresh is { FiltersNeedMasterMode: true };

    /// <summary>
    /// Automatic setup is offered where it is the only way to set the filters, unless the firmware refuses them.
    /// </summary>
    private bool CanAutoSet =>
        Fresh is { Capabilities.FilterWrite: FilterWriteKind.AutoOnly, Params: not null, FirmwareRefusesFilters: false }
        && !Noted;

    /// <summary>Gets a value indicating whether the last read is not the reader the edits were made for.</summary>
    private bool OtherReader => Last is not { } r || (editsFor is { } d && !d.Equals(r.Device));

    bool IFilterSwitches.Allows(FilterField field) => Allows(field);

    string? IFilterSwitches.Was(FilterField field) => IsChanged(field) && Current is { } c
        ? L.Format("Settings_Was", FilterTexts.Value(c.Get(field)))
        : null;

    void IFilterSwitches.Set(FilterField field, bool on) => Set(field, on);

    /// <summary>
    /// Whether <paramref name="s"/> allows changing <paramref name="field"/>: B §5.3's interlocks, except that Filter 2
    /// also locks OTP 2 Plus, which B §5.3's rule 4 unlocks whenever OTP 2 is on.
    /// </summary>
    internal static bool Allows(FilterSet s, FilterField field) => field switch
    {
        FilterField.Filter2Exception => s.Filter2,
        FilterField.Zero or FilterField.Otp1 or FilterField.Otp2 or FilterField.Mf3 => !s.Filter2,
        FilterField.Otp2Plus => !s.Filter2 && s.Otp2,
        FilterField.CounterMake or FilterField.CounterDelete => s.Counter,
        _ => true,
    };

    /// <summary>The switches shown allow changing <paramref name="field"/> (see the static overload).</summary>
    internal bool Allows(FilterField field) => Shown is { } s && Allows(s, field);

    internal bool IsChanged(FilterField field) => edited is { } e && Current is { } c && e.Get(field) != c.Get(field);

    /// <summary>
    /// Sets a switch while editing, then the interlocks: Filter 2 turns Filter 1 off, Filter 1 turns Filter 2
    /// exception off. Setting what the reader holds drops the edit.
    /// </summary>
    internal void Set(FilterField field, bool on)
    {
        if (!IsEditing || Shown is not { } shown || !Allows(field))
        {
            // The switch the user moved shows what the page holds again.
            RefreshRows();
            return;
        }

        var next = shown.With(field, on);
        SetAll(field == FilterField.Filter2 ? next.With(FilterField.Filter1, !on) : next);
    }

    /// <summary>
    /// One second of the wait for master mode, from the app's timer (<c>PortWatch</c>): every
    /// <see cref="ReadEvery"/> seconds it reads the reader, as Read again does. The wait ends once a read no longer
    /// finds the filters refused (they came, by its read or another), after <see cref="WaitSeconds"/>, or when it
    /// cannot go on: the page is not shown, the connection closed, another reader was read, or the read is not up to
    /// date and answering (stale, not answering, being updated or in update mode). While its read runs, the seconds do
    /// not count down, so a slow read neither overlaps the next nor cuts the wait short. Reads only.
    /// </summary>
    internal async Task WaitTickAsync()
    {
        if (wait is not { Left: { } left } running)
        {
            return;
        }

        if (!IsShown || reader.Last is not { FiltersNeedMasterMode: true })
        {
            EndWait(timedOut: false);
            return;
        }

        // A read runs (the wait's own, the header's refresh, or the idle check's, which marks the read stale
        // meanwhile): its outcome decides, and the wait stands still until it ends, so its own reads, the last too,
        // all come, and never two at once.
        if (reader.IsBusy)
        {
            return;
        }

        if (reader.State != ReaderState.Current)
        {
            EndWait(timedOut: false);
            return;
        }

        wait = running = running with { Left = --left };
        if (left % ReadEvery == 0 && await reader.ReadAsync() is { } failed && wait is not null)
        {
            // An idle check's 28 does not make the reader busy: the read waits for the session meanwhile.
            wait = running = running with { Failed = failed };
        }

        if (wait is null)
        {
            // Stopped, or another reader read, while the read ran.
            return;
        }

        if (reader.Last is not { FiltersNeedMasterMode: true })
        {
            EndWait(timedOut: false);
        }
        else if (left == 0)
        {
            EndWait(timedOut: true);
        }
        else
        {
            OnPropertyChanged(nameof(MasterModeNote));
        }
    }

    /// <summary>
    /// Sets every switch to <paramref name="target"/> while editing (a preset, or one switch through Set), then the
    /// interlocks. Setting what the reader holds drops the edit.
    /// </summary>
    private void SetAll(FilterSet? target)
    {
        if (IsEditing && Current is { } current && target is { } t)
        {
            var next = t.WithInterlocks();
            edited = next.Equals(current) ? null : next;
            NoticeKey = null;
        }

        // Refreshed even when nothing was set: the presets follow the switches, never the click.
        RefreshRows();
        Refresh();
    }

    /// <summary>
    /// Why the filters are not shown on a model the original reads them from (1, 2, 15 and 16); null when they are.
    /// Not for a refusal, which would read as Filters_Unreadable here: <see cref="ReadNote"/> leaves it to
    /// <see cref="MasterModeNote"/> before it asks.
    /// </summary>
    private string? FiltersNotShown(ReadResult r) => r switch
    {
        { Params: null } => ReaderPageViewModel.ParamsNote(r),
        { FiltersReadByDefault: false } => L["Filters_NotRead"],
        { Filters: not { HasValidHeader: true } } => L["Filters_Unreadable"],
        _ => null,
    };

    private void ReaderChanged(string? property)
    {
        // A read outside a wait for master mode (Read again, or the idle check's) says no more that a wait ran out.
        if (wait is { Left: null } && property is nameof(ReaderService.Reads))
        {
            wait = null;
        }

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
            NoticeKey = null;
        }

        // Another reader, or none, drops the last result and the wait for master mode too (Rebuild drops the edits).
        if (OtherReader)
        {
            (applied, autoSet, Result, wait) = (null, null, null, null);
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

        foreach (var choice in Modes.Concat(Presets))
        {
            choice.Refresh();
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

    /// <summary>Ends the wait: what it found stays once it ran out (<paramref name="timedOut"/>).</summary>
    private void EndWait(bool timedOut)
    {
        wait = timedOut ? wait! with { Left = null } : null;
        Refresh();
    }

    /// <summary>
    /// Waits for the reader to go into master mode (<see cref="WaitTickAsync"/>): the user shows it its Object card
    /// meanwhile, with no click needed once the filters come.
    /// </summary>
    [RelayCommand]
    private Task WaitAsync()
    {
        if (!IsWaiting && CanWait && Fresh is { FiltersNeedMasterMode: true })
        {
            wait = new MasterWait(WaitSeconds, null);
            Refresh();
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task StopWaitAsync()
    {
        if (IsWaiting)
        {
            EndWait(timedOut: false);
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task ReviewAsync()
    {
        if (IsEditing && CanReview && Last is { Params: { } settings } r && ReadBlock is { } before
            && edited is { } e)
        {
            review = new FilterReview(r.Device, settings, before, e);
            Changes = [.. ReaderService.FilterChanges(r.Device, before, e).Select(c => ChangeRow.Of(c))];
            NoticeKey = null;
            Refresh();
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task DiscardAsync()
    {
        edited = null;
        NoticeKey = null;
        RefreshRows();
        Refresh();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task BackAsync()
    {
        review = null;
        NoticeKey = null;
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
            NoticeKey = "Settings_Busy";
            Refresh();
            return;
        }

        applied = result;
        Result = ChangeResult.Of(
            result,
            () => Technical,
            result.Outcome == WriteOutcome.Verified ? "Filters_Verified" : null);
        review = null;
        NoticeKey = null;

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
            NoticeKey = "Settings_Busy";
            Refresh();
            return;
        }

        autoSet = result;
        var headline = result.Outcome switch
        {
            WriteOutcome.Applied => "Filters_AutoDone",
            WriteOutcome.Refused when FirmwareRefuses => "Filters_AutoRefusedFirmware",
            WriteOutcome.Refused => "Filters_AutoRefused",
            WriteOutcome.NotVerified => "Filters_AutoNotReadBack",
            _ => null,
        };
        Result = ChangeResult.Of(result, () => Technical, headline);
        NoticeKey = null;
        ListResult();
        Rebuild();
    }

    [RelayCommand]
    private Task DoneAsync()
    {
        (applied, autoSet, Result) = (null, null, null);
        NoticeKey = null;
        ListResult();
        Rebuild();
        return Task.CompletedTask;
    }

    /// <summary>A change fixed for review: the reader, its settings and filters, and the switches to send.</summary>
    private sealed record FilterReview(DeviceInfo Device, ParamBlock Settings, FilterBlock Before, FilterSet Edited);

    /// <summary>
    /// A wait for master mode: the seconds it has left (null once it ran out), and why a read of it failed, if one did.
    /// </summary>
    private sealed record MasterWait(int? Left, Problem? Failed);
}
