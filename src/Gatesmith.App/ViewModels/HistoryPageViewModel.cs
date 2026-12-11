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
/// shown, and this run's changes again when an operation ends. A settings change can be set back: History checks the
/// reader and stages the change on the Settings page, for review there.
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
    private Problem? storeProblem;
    private Problem? thisRunProblem;
    private Problem? openedProblem;
    private Problem? problem;
    private Problem? importProblem;
    private LegacyImport? imported;
    private string? notice;
    private (DeviceInfo From, ParamBlock Target, bool NoReadBack)? pending;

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

        // A write that ran while the page was shown is listed once it ends (a hidden page lists when shown).
        reader.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ReaderService.IsBusy) && !reader.IsBusy && IsShown)
            {
                ListThisRun();
                Refresh();
            }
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
    public string? Readers => readers.Count > 0 ? L.Format("History_Readers", RecordTexts.Models(readers)) : null;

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
    /// copied in yet: one a line, with why each could not be read.
    /// </summary>
    public string? SkippedFiles => imported is { Skipped: { Length: > 0 } files } ? string.Join("\n", files) : null;

    public string? ImportProblem => importProblem?.Text(preferences.Current.ShowTechnical);

    /// <summary>How many sessions the archive keeps.</summary>
    public string Kept => L.Format("History_Kept", Sessions.Count);

    /// <summary>The open session's day and span.</summary>
    public string? OpenedTitle => opened is { } s
        ? $"{ArchiveRow.Day(s)}, {ArchiveRow.Format(s)}"
        : null;

    /// <summary>The readers the open session read, by model.</summary>
    public string? OpenedReaders => opened is { Readers.Length: > 0 } s
        ? L.Format("History_Readers", RecordTexts.Models(s.Readers))
        : null;

    /// <summary>Every step of the open session.</summary>
    public IReadOnlyList<HistoryRow> Timeline { get; private set; } = [];

    /// <summary>Where the open session was exported to.</summary>
    public string? Exported => exportedTo is { } path ? L.Format("History_Exported", path) : null;

    /// <summary>
    /// What went wrong: what the user last asked for, else reading what the tab shows (this run's records, or the open
    /// session's), else reading the session store.
    /// </summary>
    public string? Problem =>
        (problem ?? (IsOpened ? openedProblem : IsSession ? thisRunProblem : null) ?? storeProblem)
            ?.Text(preferences.Current.ShowTechnical);

    /// <summary>Why the settings before a change cannot be set back now.</summary>
    public string? Notice => notice is { } key ? L[key] : null;

    /// <summary>
    /// The reader does not hold what the change to set back left, or the record does not say what it left: going on
    /// needs the user's word.
    /// </summary>
    public bool IsConfirming => pending is not null;

    /// <summary>Why going on needs the user's word.</summary>
    public string ConfirmText =>
        L[pending is { NoReadBack: true } ? "History_RestoreNotKnown" : "History_RestoreDiffers"];

    private static Localizer L => Localizer.Instance;

    /// <summary>
    /// Copies in what an older Gatesmith kept, until that is done, then reads the session store again: the page shows
    /// what it holds now, an open session too. A question, notice or problem from before is dropped: the reader may
    /// have changed since.
    /// </summary>
    internal override void OnShown()
    {
        (notice, pending, problem) = (null, null, null);
        var store = reader.Store;
        var own = reader.Sessions.ToHashSet();
        Import(store);
        ListThisRun();
        try
        {
            var all = store.List();
            var mine = all.Where(s => own.Contains(s.Id)).OrderBy(s => s.Started).ToList();

            // Every session but the open one, this run's ended ones too: a phone app is rarely restarted, and a
            // session leaves the device only through its export.
            Sessions = [.. all.Where(s => s.Id != reader.OpenSession).Select(s => new ArchiveRow(s, Open))];
            started = mine.FirstOrDefault()?.Started;
            readers = [.. mine.SelectMany(s => s.Readers)];
            storeProblem = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            storeProblem = new Problem("History_ListFailed", e.Message);
        }

        if (opened is { } session)
        {
            Open(session);
        }

        Refresh();
    }

    private bool Technical() => preferences.Current.ShowTechnical;

    /// <summary>Lists this run's changes, and what kept any of them from being read.</summary>
    private void ListThisRun() => (Changes, thisRunProblem) = HistoryRow.ThisRun(reader, Technical, Restore);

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
        (notice, pending, problem) = (null, null, null);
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
        (pending, problem) = (null, null);
        notice = settings.RestoreBlocker(null);
        if (notice is null && Load(row) is { } saved)
        {
            notice = settings.RestoreBlocker(saved.From);
            if (notice is null && row.After is { } after && after.AsSpan().SequenceEqual(reader.Last!.Params!.Raw))
            {
                Stage(saved.From, saved.Target);
                return;
            }

            pending = notice is null ? (saved.From, saved.Target, row.After is null) : null;
        }

        Refresh();
    }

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

    /// <summary>
    /// Stages the restore on the Settings page and goes there, if the page takes it for this reader; while another
    /// operation runs, a question asked stays.
    /// </summary>
    private void Stage(DeviceInfo from, ParamBlock target)
    {
        notice = settings.StageRestore(from, target);
        pending = notice == "Settings_Busy" ? pending : null;
        Refresh();
        if (notice is null)
        {
            showSettings();
        }
    }

    private void Open(ArchiveRow row)
    {
        problem = null;
        Open(row.Summary);
        Refresh();
    }

    /// <summary>
    /// Opens <paramref name="session"/> as a timeline, read again from its record, saying when any of it is
    /// unreadable.
    /// </summary>
    private void Open(SessionSummary session)
    {
        exportedTo = null;
        try
        {
            var record = reader.Store.Load(session.Id);
            opened = record.Summary;
            Timeline = HistoryRow.Of(record, false, Technical, Restore);
            openedProblem = RecordTexts.Problem(record.Summary, "History_LoadFailed");
        }
        catch (ArgumentException e)
        {
            // The folder is gone.
            (opened, Timeline, openedProblem) = (session, [], new Problem("History_LoadFailed", e.Message));
        }
    }

    private void Refresh() => OnPropertyChanged(string.Empty);

    /// <summary>
    /// Sets back the settings asked about, although the reader may hold something else now: checked again, as the
    /// reader may have changed since the question. While another operation runs on a reader still read, the question
    /// stays.
    /// </summary>
    [RelayCommand]
    private Task GoOnAsync()
    {
        if (pending is { } saved)
        {
            Stage(saved.From, saved.Target);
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

        (string? Name, Problem? Failed) export = choice switch
        {
            SaveChoice.Local local => (local.Path, ExportTo(session.Id, local.Path)),
            SaveChoice.Document document => (document.Name, await ExportToAsync(session.Id, document)),
            _ => (null, new Problem("History_ExportNotLocal", null)),
        };
        exportedTo = export.Failed is null ? export.Name : null;
        problem = export.Failed;
        Refresh();
    }

    /// <summary>Exports a session to a local path, replacing a file there only once the new one is whole.</summary>
    /// <returns>Null when it was exported; otherwise why not.</returns>
    private Problem? ExportTo(string id, string path)
    {
        try
        {
            reader.Store.Export(id, path, replace: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new Problem("History_ExportFailed", e.Message);
        }
    }

    /// <summary>
    /// Exports a session to a place with no local path: the zip is made in the temp folder, then copied in. A failed
    /// export discards the document (an untouched file the user chose to replace stays); if it cannot, the problem
    /// says the unfinished file is left where the user chose.
    /// </summary>
    /// <returns>Null when it was exported; otherwise why not.</returns>
    private async Task<Problem?> ExportToAsync(string id, SaveChoice.Document document)
    {
        var zip = Path.Combine(Path.GetTempPath(), $"gatesmith-export-{Guid.NewGuid():N}.zip");
        var opened = false;
        try
        {
            reader.Store.Export(id, zip);
            await using var input = File.OpenRead(zip);
            await using (var output = await document.OpenWrite())
            {
                opened = true;
                await input.CopyToAsync(output);
            }

            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            var gone = await document.Discard(opened);
            return new Problem(gone ? "History_ExportFailed" : "History_ExportLeftover", e.Message);
        }
        finally
        {
            try
            {
                File.Delete(zip);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A leftover in the temp folder: the system clears it.
            }
        }
    }
}
