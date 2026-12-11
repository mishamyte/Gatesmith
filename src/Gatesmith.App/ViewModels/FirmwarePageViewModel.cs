namespace Gatesmith.App.ViewModels;

using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The firmware page, in three steps: choose a file and see whether it is for the reader read last
/// (<see cref="Rom.Fit"/>, worked out each time it is shown); install it, with progress, time left and Stop; see how
/// that ended. Installing needs a flasher (<see cref="ReaderService.CanFlash"/>); without one the page checks files
/// only.
/// </summary>
public sealed partial class FirmwarePageViewModel : PageViewModel
{
    /// <summary>Far larger than any known image (about 110 kB).</summary>
    private const int MaxFileBytes = 4 * 1024 * 1024;

    private readonly ReaderService reader;
    private readonly PreferencesViewModel preferences;
    private readonly IPlatform platform;
    private readonly Action showReader;
    private string? fileName;
    private RomImage? image;
    private Problem? fileProblem;

    /// <summary>The reader the user said the file is for, when it may be for another one.</summary>
    private DeviceInfo? confirmedFor;
    private CancellationTokenSource? stop;
    private Task<FlashRun?>? flashing;
    private FlashProgress? progress;
    private FlashRun? run;

    /// <summary>How many reads had worked (<see cref="ReaderService.Reads"/>) as <see cref="run"/> ended.</summary>
    private int readsAtEnd;
    private string? notice;

    public FirmwarePageViewModel(
        ReaderService reader, PreferencesViewModel preferences, IPlatform platform, Action showReader)
        : base("Nav_Firmware")
    {
        this.reader = reader;
        this.preferences = preferences;
        this.platform = platform;
        this.showReader = showReader;
        Stages = [.. Enum.GetValues<FlashStage>().Select(s => new FlashStageRow(this, s))];
        reader.PropertyChanged += (_, _) => ReaderChanged();
        preferences.PropertyChanged += (_, _) => Refresh();
    }

    /// <summary>The reader read last: its product name and firmware.</summary>
    public string? Subtitle => reader.Last?.Device is { } d ? ReaderPageViewModel.Identity(d) : null;

    /// <summary>No reader was read, and no update is running or ended: there is nothing to check a file against.
    /// </summary>
    public bool NotConnected => reader.Last is null && reader.Connecting is null && !ShowsStages;

    /// <summary>Step 1: choosing a file and checking it.</summary>
    public bool IsChoosing => reader.Last is not null && !ShowsStages;

    /// <summary>Step 2: the update runs.</summary>
    public bool IsUpdating => stop is not null;

    /// <summary>Step 3: the update ended (done, stopped or failed).</summary>
    public bool IsFinished => !IsUpdating && run is { End: not null };

    /// <summary>The stages show while the update runs and after it ended.</summary>
    public bool ShowsStages => IsUpdating || IsFinished;

    /// <summary>That a reader is connected, so it can be read again from the page's header.</summary>
    public bool IsConnected => reader.Port is not null;

    public bool IsBusy => reader.IsBusy;

    /// <summary>The last read may not be what the reader runs: read it again before starting an update.</summary>
    public bool IsStale => IsChoosing && reader.State == ReaderState.Stale;

    /// <summary>The last update did not finish: the reader may wait in update mode, and one may start again.</summary>
    public bool InUpdateMode => IsChoosing && reader.State == ReaderState.UpdateMode;

    /// <summary>Why no update can start on this connection (the record or its log stopped), or null.</summary>
    public string? RecordProblem => IsChoosing && reader.RecordProblem is { } why
        ? new Problem("Settings_NoRecord", why).Text(Technical)
        : null;

    public string? Problem => (run is { End: null, Problem: { } refused } ? refused : reader.Problem)
        ?.Text(Technical);

    /// <summary>A note about the last action, such as that another operation was running.</summary>
    public string? Notice => notice is { } key ? L[key] : null;

    public string? FileName => fileName;

    /// <summary>A file was chosen: what it is, or why it is not firmware.</summary>
    public bool HasFile => fileName is not null || fileProblem is not null;

    /// <summary>Whether the file is for the reader, in one line.</summary>
    public string? Verdict => fileProblem is { } p ? p.Text(Technical) : Fit switch
    {
        RomFit.Fits => L["Firmware_Fits"],
        RomFit.Unsure => L["Firmware_Unsure"],
        RomFit.OtherProduct when MadeFor is { } other => L.Format("Firmware_ForOther", other),
        RomFit.NotYet => L["Firmware_NotYet"],
        null => null,
        _ => L["Firmware_Unknown"],
    };

    /// <summary>What to do about the verdict, when it is not a plain fit.</summary>
    public string? VerdictHelp => fileProblem is { } problem ? L[problem.Key switch
    {
        "Firmware_ReadFailed" => "Firmware_ReadFailedHelp",
        "Firmware_Damaged" => "Firmware_DamagedHelp",
        _ => "Firmware_UnknownHelp",
    }] : Fit switch
    {
        RomFit.Unsure => L.Format("Firmware_UnsureHelp", MadeFor ?? string.Empty),
        RomFit.OtherProduct when MadeFor is not null && reader.Last?.Device is { } d =>
            L.Format("Firmware_OtherHelp", ReaderPageViewModel.ModelText(d)),
        RomFit.NotYet => L["Firmware_NotYetHelp"],
        RomFit.Fits or null => null,
        _ => L["Firmware_UnknownHelp"],
    };

    public bool FitsReader => Fit == RomFit.Fits;

    public bool MayFit => Fit == RomFit.Unsure;

    public bool DoesNotFit => fileProblem is not null || Fit is RomFit.OtherProduct or RomFit.NotYet or RomFit.Unknown;

    /// <summary>The products the file is made for, or may be, by name.</summary>
    public string? MadeFor => image is { } i && Rom.MadeFor(i) is { Length: > 0 } names
        ? string.Join(", ", names)
        : null;

    /// <summary>When the file was built, as its banner says.</summary>
    public string? Built => image?.Built is { } at ? at.ToString("d MMM yyyy", L.Culture) : null;

    /// <summary>The file's build banner, with technical details on.</summary>
    public string? Banner => Technical ? image?.Banner : null;

    /// <summary>The file's size and record count, with technical details on.</summary>
    public string? SizeText => Technical && image is { } i ? L.Format("Firmware_SizeValue", i.Size, i.Records) : null;

    /// <summary>The user says the file that may be for another reader is for this one, the reader read last.</summary>
    public bool Confirmed
    {
        get => confirmedFor is { } d && d.Equals(reader.Last?.Device);
        set => FromView.Apply(() =>
        {
            confirmedFor = value ? reader.Last?.Device : null;
            Refresh();
        });
    }

    /// <summary>Gets a value indicating whether this app installs firmware, or only checks files.</summary>
    public bool CanInstall => reader.CanFlash;

    /// <summary>
    /// About how long sending the file takes (<see cref="Rom.Estimate"/>), rounded up to whole minutes and at least 1,
    /// for a file that fits or may fit.
    /// </summary>
    public string? Estimate => (FitsReader || MayFit) && image is { Records: > 0 } i
        ? L.Format("Firmware_KeepPlugged", Math.Max(1, (int)Math.Ceiling(Rom.Estimate(i).TotalMinutes)))
        : null;

    /// <summary>The update would start: <see cref="ReaderService.WhyNotFlash"/> finds nothing against it.</summary>
    public bool CanStart => IsChoosing && !reader.IsBusy && image is { } i && reader.Last is { } l
        && reader.WhyNotFlash(l.Device, i, Confirmed) is null;

    /// <summary>Stop has an effect: the update has not got past sending.</summary>
    public bool CanStop => IsUpdating && At <= FlashStage.Send;

    /// <summary>The stage the update is at, as a headline.</summary>
    public string? StageText => IsUpdating ? Stages[(int)At].Label : null;

    /// <summary>How much of the firmware went out, 0 to 100.</summary>
    public double Percent => progress is { Total: > 0 } p ? 100.0 * p.Sent / p.Total : 0;

    public string PercentText => L.Format("Firmware_Percent", (int)Percent);

    public string? PartText => progress is { Total: > 0 } p ? L.Format("Firmware_Part", p.Sent, p.Total) : null;

    public string? ElapsedText => progress is { } p ? L.Format("Firmware_Elapsed", Clock(p.Elapsed)) : null;

    /// <summary>About how long sending the rest takes; estimating for the first records.</summary>
    public string? TimeLeftText => progress is not { Stage: FlashStage.Send } p ? null
        : FlashProgressModule.TimeLeft(p) is { } left ? L.Format("Firmware_TimeLeft", Clock(left))
        : L["Firmware_Estimating"];

    /// <summary>The records and the time per record, with technical details on.</summary>
    public string? RecordsText => Technical && progress is { Sent: > 0 } p && image is { } i
        ? L.Format(
            "Firmware_RecordsTech",
            p.Sent,
            p.Total,
            i.Mode == BootMode.Old ? Rom.OldRecord : Rom.NewRecord,
            (p.Elapsed.TotalSeconds / p.Sent).ToString("0.00", L.Culture))
        : null;

    public IReadOnlyList<FlashStageRow> Stages { get; }

    /// <summary>
    /// After an update that did not finish, the file can be started again, unless the reader may wait in update mode
    /// and no update can start on it here (the connection closed or its record stopped): then back to the reader.
    /// </summary>
    public bool CanAgain => IsFinished && !IsDone && reader.State != ReaderState.UpdateModeStuck;

    public string? ResultTitle => IsFinished ? L[run?.End switch
    {
        FlashEnd.Done => "Firmware_Done",
        FlashEnd.Stopped => "Firmware_Stopped",
        _ => "Firmware_Failed",
    }] : null;

    /// <summary>What the reader runs now, or that it may still be in update mode.</summary>
    public string? ResultText => run is not { } r || !IsFinished ? null
        : IsDone ? r.After is { } after ? L.Format("Firmware_DoneVersion", after.Firmware) : L["Firmware_DoneReadAgain"]
        : reader.State switch
        {
            ReaderState.UpdateMode => L["Firmware_BootMode"],
            ReaderState.UpdateModeStuck => L["Firmware_BootModeStuck"],
            _ => L["Firmware_NothingSent"],
        };

    public string? ResultProblem => IsFinished ? run?.Problem?.Text(Technical) : null;

    private static Localizer L => Localizer.Instance;

    private bool Technical => preferences.Current.ShowTechnical;

    private bool IsDone => run is { End: FlashEnd.Done } && IsFinished;

    /// <summary>The stage the update is at, or got to.</summary>
    private FlashStage At => progress?.Stage ?? FlashStage.EnterUpdateMode;

    private RomFit? Fit => image is { } i && reader.Last?.Device is { } d ? Rom.Fit(d, i) : null;

    /// <summary>
    /// How far the update got at <paramref name="stage"/>: done, where it ended unfinished (failed or stopped), not
    /// reached, or null while it is there now. After a finished update every stage is done, but the read after it
    /// when that failed.
    /// </summary>
    internal StepState? StageOf(FlashStage stage)
    {
        if (run is { End: FlashEnd.Done } done)
        {
            return stage == FlashStage.ReadAgain && done.After is null ? StepState.Failed : StepState.Done;
        }

        return stage < At ? StepState.Done
            : stage > At ? StepState.NotReached
            : IsUpdating ? null
            : StepState.Failed;
    }

    /// <summary>
    /// Stops the update, if one runs, and waits until it ended: stopped between records, or finished when it was past
    /// sending them. Its own command reports how it ended (and any error).
    /// </summary>
    internal async Task StopAndWaitAsync()
    {
        stop?.Cancel();
        if (flashing is { } running)
        {
            await ((Task)running).ConfigureAwait(
                ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }
    }

    private static string Clock(TimeSpan t) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalMinutes}:{t.Seconds:00}");

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        foreach (var row in Stages)
        {
            row.Refresh();
        }
    }

    /// <summary>
    /// A run for another reader than the one read last no longer shows, nor one that did not finish once a read worked
    /// since (the reader answers, so it is not in update mode).
    /// </summary>
    private void ReaderChanged()
    {
        if (!IsUpdating && run is { } r && reader.Last is { } l
            && (!l.Device.Equals(r.After ?? r.Device) || (r.End is not FlashEnd.Done && reader.Reads != readsAtEnd)))
        {
            ForgetRun();
        }

        Refresh();
    }

    private void ForgetRun() => (progress, run, notice) = (null, null, null);

    private void Report(FlashProgress p)
    {
        progress = p;
        Refresh();
    }

    [RelayCommand]
    private async Task ChooseFileAsync()
    {
        if (IsUpdating)
        {
            return;
        }

        PickedFile? file;
        Problem? failed = null;
        try
        {
            file = await platform.PickFirmwareAsync(MaxFileBytes);
        }
        catch (InvalidDataException e)
        {
            (file, failed) = (null, new Problem("Firmware_NotFirmware", e.Message));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (file, failed) = (null, new Problem("Firmware_ReadFailed", e.Message));
        }

        if (IsUpdating || (file is null && failed is null))
        {
            return;
        }

        var read = file is null ? null : Rom.Read(file.Bytes);
        (fileName, image) = (file?.Name, read?.Image);
        fileProblem = failed ?? read?.Problem switch
        {
            RomProblem.None or null => null,
            RomProblem.BadLength => new Problem("Firmware_Damaged", "BadLength"),
            { } p => new Problem("Firmware_NotFirmware", p.ToString()),
        };
        confirmedFor = null;
        ForgetRun();
        Refresh();
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        if (!CanStart || image is not { } i || reader.Last?.Device is not { } d)
        {
            return;
        }

        ForgetRun();
        stop = new CancellationTokenSource();
        Refresh();
        try
        {
            flashing = reader.FlashAsync(d, i, Confirmed, new Progress<FlashProgress>(Report), stop.Token);
            run = await flashing;
            readsAtEnd = reader.Reads;
        }
        finally
        {
            stop.Dispose();
            stop = null;
            flashing = null;
        }

        notice = run is null ? "Settings_Busy" : null;
        Refresh();
    }

    /// <summary>Asks the flasher to stop (<see cref="IFlasher"/> says when); the page then shows the end.</summary>
    [RelayCommand]
    private Task StopAsync()
    {
        stop?.Cancel();
        return Task.CompletedTask;
    }

    /// <summary>Leaves the file: back to choosing one.</summary>
    [RelayCommand]
    private Task ClearAsync()
    {
        (fileName, image, fileProblem, confirmedFor) = (null, null, null, null);
        ForgetRun();
        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>After an update that did not finish: back to the same file, to start it again.</summary>
    [RelayCommand]
    private Task AgainAsync()
    {
        confirmedFor = null;
        ForgetRun();
        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>After a finished update: done with the file, back to the reader.</summary>
    [RelayCommand]
    private async Task BackToReaderAsync()
    {
        await ClearAsync();
        showReader();
    }

    [RelayCommand]
    private Task ReadAgainAsync() => reader.ReadAsync();

    [RelayCommand]
    private Task GoToReaderAsync()
    {
        showReader();
        return Task.CompletedTask;
    }
}
