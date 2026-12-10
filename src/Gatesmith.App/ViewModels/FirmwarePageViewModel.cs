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
    private bool confirmed;
    private CancellationTokenSource? stop;
    private FlashProgress? progress;
    private FlashRun? run;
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
        reader.PropertyChanged += (_, _) => Refresh();
        preferences.PropertyChanged += (_, _) => Refresh();
    }

    /// <summary>The reader read last: its product name and firmware.</summary>
    public string? Subtitle => reader.Last?.Device is { } d ? ReaderPageViewModel.Identity(d) : null;

    /// <summary>No reader was read, and no update is running or ended: there is nothing to check a file against.
    /// </summary>
    public bool NotConnected => reader.Last is null && !IsUpdating && !IsFinished;

    /// <summary>Step 1: choosing a file and checking it.</summary>
    public bool IsChoosing => !NotConnected && !IsUpdating && !IsFinished;

    /// <summary>Step 2: the update runs.</summary>
    public bool IsUpdating => stop is not null;

    /// <summary>Step 3: the update ended (done, stopped or failed).</summary>
    public bool IsFinished => !IsUpdating && run is { End: not null };

    /// <summary>The stages show while the update runs and after it ended.</summary>
    public bool ShowsStages => IsUpdating || IsFinished;

    public bool IsBusy => reader.IsBusy;

    /// <summary>The last read may not be what the reader runs: read it again before choosing.</summary>
    public bool IsStale => IsChoosing && reader.IsStale && !reader.InUpdateMode;

    /// <summary>The last update did not finish: the reader waits in update mode for one to start again.</summary>
    public bool InUpdateMode => IsChoosing && reader.InUpdateMode;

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
    public string? VerdictHelp => fileProblem is not null ? L["Firmware_UnknownHelp"] : Fit switch
    {
        RomFit.Unsure => L.Format("Firmware_UnsureHelp", MadeFor ?? string.Empty),
        RomFit.OtherProduct when MadeFor is not null && reader.Last?.Device is { } d =>
            L.Format("Firmware_OtherHelp", ReaderPageViewModel.ModelText(d)),
        RomFit.NotYet => L["Firmware_NotYetHelp"],
        RomFit.Fits or null => null,
        _ => L["Firmware_UnknownHelp"],
    };

    public bool FitsReader => fileProblem is null && Fit == RomFit.Fits;

    public bool MayFit => fileProblem is null && Fit == RomFit.Unsure;

    public bool DoesNotFit => fileProblem is not null || Fit is RomFit.OtherProduct or RomFit.NotYet or RomFit.Unknown;

    /// <summary>The products the file is made for, by name.</summary>
    public string? MadeFor => image is { } i && Rom.MadeFor(i) is { Length: > 0 } names
        ? string.Join(", ", names)
        : null;

    /// <summary>When the file was built, as its banner says.</summary>
    public string? Built => image?.Built is { } at ? at.ToString("d MMM yyyy", L.Culture) : null;

    /// <summary>The file's build banner, with technical details on.</summary>
    public string? Banner => Technical ? image?.Banner : null;

    /// <summary>What is sent, with technical details on.</summary>
    public string? SizeText => Technical && image is { } i ? L.Format("Firmware_SizeValue", i.Size, i.Records) : null;

    /// <summary>The user says the file that may be for another reader is for this one.</summary>
    public bool Confirmed
    {
        get => confirmed;
        set => FromView.Apply(() =>
        {
            confirmed = value;
            Refresh();
        });
    }

    /// <summary>Gets a value indicating whether this app installs firmware, or only checks files.</summary>
    public bool CanInstall => reader.CanFlash;

    /// <summary>About how long the update takes, in whole minutes, for a file that may be installed.</summary>
    public string? Estimate => (FitsReader || MayFit) && image is { Records: > 0 } i
        ? L.Format("Firmware_KeepPlugged", Math.Max(1, (int)Math.Ceiling(Rom.Estimate(i).TotalMinutes)))
        : null;

    public bool CanStart => IsChoosing && reader.CanFlash && !reader.IsBusy
        && (!reader.IsStale || reader.InUpdateMode) && (FitsReader || (MayFit && confirmed));

    /// <summary>The stage the update is at, as a headline.</summary>
    public string? StageText => IsUpdating ? Stages[(int)(progress?.Stage ?? FlashStage.EnterUpdateMode)].Label : null;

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

    public bool IsDone => IsFinished && run?.End == FlashEnd.Done;

    public string? ResultTitle => IsFinished ? L[run?.End switch
    {
        FlashEnd.Done => "Firmware_Done",
        FlashEnd.Stopped => "Firmware_Stopped",
        _ => "Firmware_Failed",
    }] : null;

    /// <summary>What the reader runs now, or that it waits in update mode.</summary>
    public string? ResultText => !IsFinished ? null
        : !IsDone ? L["Firmware_BootMode"]
        : !reader.IsStale && reader.Last?.Device is { } d ? L.Format("Firmware_DoneVersion", d.Firmware)
        : L["Firmware_DoneReadAgain"];

    public string? ResultProblem => IsFinished ? run?.Problem?.Text(Technical) : null;

    private static Localizer L => Localizer.Instance;

    private bool Technical => preferences.Current.ShowTechnical;

    private RomFit? Fit => image is { } i && reader.Last?.Device is { } d ? Rom.Fit(d, i) : null;

    /// <summary>
    /// How far the update got at <paramref name="stage"/>: done, failed there, not reached, or null while it is there
    /// now.
    /// </summary>
    internal StepState? StageOf(FlashStage stage)
    {
        if (run?.End == FlashEnd.Done)
        {
            return StepState.Done;
        }

        var at = progress?.Stage ?? FlashStage.EnterUpdateMode;
        return stage < at ? StepState.Done
            : stage > at ? StepState.NotReached
            : IsUpdating ? null
            : StepState.Failed;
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
        try
        {
            file = await platform.PickFirmwareAsync(MaxFileBytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            (fileName, image, fileProblem) = (null, null, new Problem("Firmware_ReadFailed", e.Message));
            (confirmed, run, notice) = (false, null, null);
            Refresh();
            return;
        }

        if (file is null)
        {
            return;
        }

        var read = Rom.Read(file.Bytes);
        (fileName, image) = (file.Name, read.Image);
        fileProblem = read.Image is null ? new Problem("Firmware_NotFirmware", read.Problem.ToString()) : null;
        (confirmed, run, notice) = (false, null, null);
        Refresh();
    }

    [RelayCommand]
    private async Task StartAsync()
    {
        if (!CanStart || image is not { } i || reader.Last?.Device is not { } d)
        {
            return;
        }

        (progress, run, notice) = (null, null, null);
        stop = new CancellationTokenSource();
        Refresh();
        try
        {
            run = await reader.FlashAsync(d, i, new Progress<FlashProgress>(Report), stop.Token);
        }
        finally
        {
            stop.Dispose();
            stop = null;
        }

        notice = run is null ? "Settings_Busy" : null;
        Refresh();
    }

    /// <summary>Asks the update to stop after the record on the wire; the reader stays in update mode.</summary>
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
        (fileName, image, fileProblem, confirmed) = (null, null, null, false);
        (progress, run, notice) = (null, null, null);
        Refresh();
        return Task.CompletedTask;
    }

    /// <summary>After an update that did not finish: back to the same file, to start it again.</summary>
    [RelayCommand]
    private Task AgainAsync()
    {
        (progress, run, confirmed, notice) = (null, null, false, null);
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
