namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;

/// <summary>
/// A page that works on the reader read last (Settings, Filters, Firmware): its header (the reader, a read-again
/// button), the notices <c>Views/ReaderNoticesView</c> shows (connect a reader, read it again, finish an update), its
/// problem lines and its notice, all from the shared connection. <paramref name="showFirmware"/> leads to the update
/// page; null on that page.
/// </summary>
public abstract partial class ConnectedPageViewModel(
    string titleKey,
    ReaderService reader,
    PreferencesViewModel preferences,
    Action showReader,
    Action? showFirmware)
    : PageViewModel(titleKey)
{
    private string? noticeKey;

    /// <summary>Gets a value indicating whether no reader was read or is connecting: the page asks for one.</summary>
    public virtual bool NotConnected => reader.Last is null && reader.Connecting is null;

    /// <summary>
    /// Gets a value indicating whether the last read may not be what the reader holds: a change was sent and the read
    /// after it failed, or a firmware update started and no read worked since. Read again before anything else.
    /// </summary>
    public virtual bool IsStale => reader.IsStale;

    /// <summary>
    /// Gets a value indicating whether the read-again notice shows: the last read may be out of date, and no update was
    /// left unfinished (<see cref="UpdateModeNote"/> says that, as reading again may not help).
    /// </summary>
    public bool ShowsStale => IsStale && UpdateModeNote is null;

    /// <summary>
    /// Gets what an update that did not finish left: the reader may wait in update mode, and whether the update can
    /// start again here. Null when none was left.
    /// </summary>
    public virtual string? UpdateModeNote => reader.State switch
    {
        ReaderState.UpdateMode => Localizer.Instance["Reader_NoteUpdateMode"],
        ReaderState.UpdateModeStuck => Localizer.Instance["Firmware_BootModeStuck"],
        _ => null,
    };

    /// <summary>Gets a value indicating whether the update-mode notice leads to the Firmware page, to start it again.
    /// </summary>
    public bool OffersUpdate => showFirmware is not null && reader.State == ReaderState.UpdateMode;

    /// <summary>Gets what the read lacks for this page, such as settings the reader refused to give; null for nothing.
    /// </summary>
    public virtual string? ReadNote => null;

    /// <summary>Gets a value indicating whether a reader is connected, so the header can read it again.</summary>
    public bool IsConnected => reader.Port is not null;

    public bool IsBusy => reader.IsBusy;

    /// <summary>Gets the reader read last: its model and firmware.</summary>
    public string? Subtitle => reader.Last?.Device is { } d ? ReaderPageViewModel.Identity(d) : null;

    public virtual string? Problem => reader.Problem?.Text(Technical);

    /// <summary>Gets why no change can be made now: the session record or its log stopped.</summary>
    public virtual string? RecordProblem => reader.NoRecord?.Text(Technical);

    /// <summary>Gets a note about the last action, such as that another operation was running.</summary>
    public string? Notice => NoticeKey is { } key ? Localizer.Instance[key] : null;

    /// <summary>Gets or sets the string key of <see cref="Notice"/>; none when null.</summary>
    protected string? NoticeKey
    {
        get => noticeKey;
        set
        {
            noticeKey = value;
            OnPropertyChanged(nameof(Notice));
        }
    }

    /// <summary>Gets a value indicating whether problems and results show their technical details.</summary>
    protected bool Technical => preferences.Current.ShowTechnical;

    /// <summary>Shows the Reader page.</summary>
    protected void ShowReader() => showReader();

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
        showFirmware?.Invoke();
        return Task.CompletedTask;
    }
}
