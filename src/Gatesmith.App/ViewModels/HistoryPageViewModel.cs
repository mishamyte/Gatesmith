namespace Gatesmith.App.ViewModels;

using CommunityToolkit.Mvvm.Input;
using Gatesmith.App.Localization;
using Gatesmith.App.Readers;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// What Gatesmith did: this run (every connection since the app opened, which the page calls this session) as the
/// changes it made, and the archive, every session this run did not start (earlier runs, the command line, copied-in
/// ones), one opened at a time as a timeline that can be exported. Read from the session store each time the page is
/// shown. A settings change can be set back: History checks the reader and stages the change on the Settings page,
/// for review there.
/// </summary>
public sealed partial class HistoryPageViewModel : PageViewModel
{
    private readonly ReaderService reader;
    private readonly PreferencesViewModel preferences;
    private readonly SettingsPageViewModel settings;
    private readonly Action showSettings;
    private bool archive;
    private DateTimeOffset? started;
    private IReadOnlyList<string> readers = [];
    private SessionSummary? opened;
    private string? exportedTo;
    private Problem? listProblem;
    private Problem? problem;
    private Problem? importProblem;
    private LegacyImport? imported;
    private string? notice;
    private (DeviceInfo From, ParamBlock Target)? pending;

    public HistoryPageViewModel(
        ReaderService reader, PreferencesViewModel preferences, SettingsPageViewModel settings, Action showSettings)
        : base("Nav_History")
    {
        this.reader = reader;
        this.preferences = preferences;
        this.settings = settings;
        this.showSettings = showSettings;
        Tabs =
        [
            new Choice(() => L["History_ThisSession"], () => !archive, () => ShowArchive(false)),
            new Choice(() => L["History_Archive"], () => archive, () => ShowArchive(true)),
        ];
        preferences.PropertyChanged += (_, _) =>
        {
            // Technical details on or off: the rows show their frames or not, the problem its cause or not.
            foreach (var row in Changes.Concat(Timeline))
            {
                row.Refresh();
            }

            Refresh();
        };
    }

    /// <summary>This session (this run), or the archive.</summary>
    public IReadOnlyList<Choice> Tabs { get; }

    public bool IsSession => !archive;

    public bool IsArchive => archive && opened is null;

    /// <summary>A session of the archive is open.</summary>
    public bool IsOpened => archive && opened is not null;

    /// <summary>What the tab shows.</summary>
    public string About => L[archive ? "History_ArchiveAbout" : "History_SessionAbout"];

    /// <summary>When this run's first connection started, or that none did yet.</summary>
    public string Started => started is { } t
        ? L.Format("History_Started", t.ToLocalTime().ToString("t", L.Culture))
        : L["History_NotStarted"];

    /// <summary>The readers this run read, by model.</summary>
    public string? Readers => readers.Count > 0 ? L.Format("History_Readers", string.Join(", ", readers)) : null;

    /// <summary>The changes this run made, newest first.</summary>
    public IReadOnlyList<HistoryRow> Changes { get; private set; } = [];

    public bool HasNoChanges => Changes.Count == 0;

    /// <summary>The sessions this run did not start, newest first.</summary>
    public IReadOnlyList<ArchiveRow> Sessions { get; private set; } = [];

    public bool HasNoSessions => Sessions.Count == 0;

    /// <summary>What was copied in from the folders an older Gatesmith kept, in this run.</summary>
    public string? Imported => imported is { Sessions: > 0 } i
        ? L.Format("History_Imported", i.Sessions, i.Backups)
        : null;

    /// <summary>
    /// The older Gatesmith's files that could not be read (or another Gatesmith was copying them in), so none were
    /// copied in yet.
    /// </summary>
    public string? ImportSkipped => imported is { Skipped.Length: > 0 } ? L["History_ImportSkipped"] : null;

    /// <summary>Those files, one a line, with why each could not be read.</summary>
    public string? SkippedFiles => imported is { Skipped: { Length: > 0 } files } ? string.Join("\n", files) : null;

    public string? ImportProblem => importProblem?.Text(preferences.Current.ShowTechnical);

    /// <summary>How many sessions the archive keeps.</summary>
    public string Kept => L.Format("History_Kept", Sessions.Count);

    /// <summary>The open session's day and span.</summary>
    public string? OpenedTitle => opened is { } s
        ? $"{s.Started.ToLocalTime().ToString("d MMM yyyy", L.Culture)}, {ArchiveRow.Format(s)}"
        : null;

    /// <summary>The readers the open session read, by model.</summary>
    public string? OpenedReaders => opened is { Readers.Length: > 0 } s
        ? L.Format("History_Readers", string.Join(", ", s.Readers.Select(RecordTexts.Model).Distinct()))
        : null;

    /// <summary>Every step of the open session.</summary>
    public IReadOnlyList<HistoryRow> Timeline { get; private set; } = [];

    /// <summary>Where the open session was exported to.</summary>
    public string? Exported => exportedTo is { } path ? L.Format("History_Exported", path) : null;

    /// <summary>What went wrong last: reading the history, or what the user asked for since.</summary>
    public string? Problem => (problem ?? listProblem)?.Text(preferences.Current.ShowTechnical);

    /// <summary>Why the settings before a change cannot be set back now.</summary>
    public string? Notice => notice is { } key ? L[key] : null;

    /// <summary>
    /// The reader does not hold what the change to set back left, or the record does not say what it left: going on
    /// needs the user's word.
    /// </summary>
    public bool IsConfirming => pending is not null;

    private static Localizer L => Localizer.Instance;

    /// <summary>
    /// Copies in what an older Gatesmith kept, until that is done, then reads the session store again: the page shows
    /// what it holds now. A question or notice from before is dropped: the reader may have changed since.
    /// </summary>
    internal override void OnShown()
    {
        (notice, pending, problem) = (null, null, null);
        var store = reader.Store;
        var own = reader.Sessions.ToHashSet();
        Import(store);
        try
        {
            var all = store.List();
            var mine = all.Where(s => own.Contains(s.Id)).OrderBy(s => s.Started).ToList();
            Sessions = [.. all.Where(s => !own.Contains(s.Id)).Select(s => new ArchiveRow(s, Open))];
            started = mine.FirstOrDefault()?.Started;
            readers = [.. mine.SelectMany(s => s.Readers).Select(RecordTexts.Model).Distinct()];
            Changes = HistoryRow.ThisRun(reader, Technical, Restore);
            listProblem = mine.FirstOrDefault(s => s.Problem.Length > 0) is { } bad
                ? new Problem("History_ListFailed", bad.Problem)
                : mine.Any(s => s.Unreadable > 0) ? new Problem("History_StepsUnreadable", null) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            listProblem = new Problem("History_ListFailed", e.Message);
        }

        Refresh();
    }

    /// <summary>
    /// Exports to <paramref name="path"/>; a file there is replaced (the user agreed to that), but only once the new
    /// one is complete.
    /// </summary>
    private static void Export(SessionStore store, string id, string path)
    {
        if (!File.Exists(path))
        {
            store.Export(id, path);
            return;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var fresh = Path.Combine(folder, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.zip");
        store.Export(id, fresh);
        try
        {
            File.Move(fresh, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(fresh);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Left behind: a dot file next to the one chosen. Why the replace failed is what the user sees.
            }

            throw;
        }
    }

    private bool Technical() => preferences.Current.ShowTechnical;

    /// <summary>
    /// Copies the older Gatesmith's logs and backups folders in, as the command line does: their files stay where they
    /// are, and nothing is copied while one cannot be read (the next time the page is shown tries again).
    /// </summary>
    private void Import(SessionStore store)
    {
        try
        {
            var result = store.ImportLegacy();
            if (result.Sessions > 0 || result.Skipped.Length > 0)
            {
                imported = result;
            }

            importProblem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // ArgumentException: an old log names a time out of range.
            importProblem = new Problem("History_ImportFailed", e.Message);
        }
    }

    private void ShowArchive(bool on)
    {
        (notice, pending) = (null, null);
        archive = on;
        opened = null;
        Timeline = [];
        exportedTo = null;
        foreach (var tab in Tabs)
        {
            tab.Refresh();
        }

        Refresh();
    }

    /// <summary>
    /// Sets back the settings saved before <paramref name="row"/>'s change: only to a reader of the model and
    /// firmware they were saved from, and, unless the change's read-back shows it still holds what the change left,
    /// only once the user says to go on. The change goes to the Settings page, for review.
    /// </summary>
    private void Restore(HistoryRow row)
    {
        (notice, pending, problem) = (null, null, null);
        notice = Blocker(null);
        if (notice is null && Load(row) is { } saved)
        {
            notice = Blocker(saved.From);
            if (notice is null && row.After is { } after && after.AsSpan().SequenceEqual(reader.Last!.Params!.Raw))
            {
                Stage(saved.From, saved.Target);
                return;
            }

            pending = notice is null ? saved : null;
        }

        Refresh();
    }

    /// <summary>
    /// Why settings saved from <paramref name="from"/> cannot be set back on the reader now (any reader when null);
    /// null when they can.
    /// </summary>
    private string? Blocker(DeviceInfo? from) => reader switch
    {
        { Last: not { Params: not null } } or { IsStale: true } or { IsBusy: true } => "History_RestoreConnect",
        { Last.Device: var now } when from is not null && !from.Equals(now) => "History_RestoreOtherReader",
        _ => null,
    };

    /// <summary>
    /// The reader and settings of the backup saved before <paramref name="row"/>'s change; null (and a problem) if
    /// unreadable.
    /// </summary>
    private (DeviceInfo From, ParamBlock Target)? Load(HistoryRow row)
    {
        try
        {
            var backup = Backup.OfJson(File.ReadAllText(row.BackupPath!));
            return (backup.Device, new ParamBlock(backup.Params));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException
            or ArgumentException or NotSupportedException or System.Text.Json.JsonException)
        {
            problem = new Problem("History_RestoreUnreadable", e.Message);
            return null;
        }
    }

    /// <summary>Stages the restore on the Settings page and goes there, if the page takes it for this reader.</summary>
    private void Stage(DeviceInfo from, ParamBlock target)
    {
        (notice, pending) = (null, null);
        if (settings.StageRestore(from, target))
        {
            Refresh();
            showSettings();
            return;
        }

        notice = "History_RestoreNotHere";
        Refresh();
    }

    /// <summary>Opens <paramref name="row"/>'s session as a timeline, saying when any of it is unreadable.</summary>
    private void Open(ArchiveRow row)
    {
        try
        {
            var record = reader.Store.Load(row.Summary.Id);
            opened = record.Summary;
            Timeline = HistoryRow.Of(record, false, Technical, Restore);
            exportedTo = null;
            problem = record.Summary switch
            {
                { Problem.Length: > 0 } s => new Problem("History_LoadFailed", s.Problem),
                { Unreadable: > 0 } => new Problem("History_StepsUnreadable", null),
                _ => null,
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            problem = new Problem("History_LoadFailed", e.Message);
        }

        Refresh();
    }

    private void Refresh() => OnPropertyChanged(string.Empty);

    /// <summary>
    /// Sets back the settings asked about, although the reader may hold something else now: checked again, as the
    /// reader may have changed since the question.
    /// </summary>
    [RelayCommand]
    private Task GoOnAsync()
    {
        if (pending is { } saved)
        {
            pending = null;
            notice = Blocker(saved.From);
            if (notice is null)
            {
                Stage(saved.From, saved.Target);
            }
            else
            {
                Refresh();
            }
        }

        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task CancelAsync()
    {
        pending = null;
        Refresh();
        return Task.CompletedTask;
    }

    [RelayCommand]
    private Task BackAsync()
    {
        ShowArchive(true);
        return Task.CompletedTask;
    }

    /// <summary>Saves the open session (steps, backups, diagnostic log) as one zip file, where the user says.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (opened is not { } session)
        {
            return;
        }

        var choice = await preferences.Platform.PickZipToSaveAsync($"gatesmith-{session.Id}.zip");
        if (choice is null)
        {
            return;
        }

        if (choice.Path is not { } path)
        {
            (exportedTo, problem) = (null, new Problem("History_ExportNotLocal", null));
            Refresh();
            return;
        }

        try
        {
            Export(reader.Store, session.Id, path);
            (exportedTo, problem) = (path, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            (exportedTo, problem) = (null, new Problem("History_ExportFailed", e.Message));
        }

        Refresh();
    }
}
