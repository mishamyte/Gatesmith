namespace Gatesmith.Device

open System
open System.Globalization
open System.IO
open System.IO.Compression
open System.Runtime.ExceptionServices
open System.Text
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Gatesmith.Protocol

/// What a step of a session records.
type StepKind =
    /// The session started: Text is the command; Technical holds the port and its USB id (VID:PID).
    | Opened = 0
    /// A reader was read: Reader names it; Technical holds its 28 data, and 2A and 2B when they were read.
    | ReaderRead = 1
    /// A backup was saved: File is its name in the session folder; Text says why it is unreadable, if it is (a
    /// copied-in backup).
    | BackupSaved = 2
    /// A write went out: Write says what it changes, Changes lists the plan, Technical holds the frame. Recorded once
    /// the write returned or ended unconfirmed, so Time is when it finished. Copied-in Sent steps have no Changes,
    /// and their Time is when the frame went out.
    | Sent = 3
    /// How the write ended: Write, Outcome; Changes lists fields not as expected; Text says why there is no
    /// read-back, or holds the error of an unconfirmed write; Technical holds the reply status and the read-back.
    | Result = 4
    /// Stopped before any write was sent: Text says why.
    | Refused = 5
    /// The session ended: ExitCode (none at the end of a copied-in log); Text holds the error that ended it, if any.
    | Closed = 6
    /// Copied in from an older Gatesmith's logs or backups folder: Text is the file (`logs/<name>` or
    /// `backups/<name>`).
    | Imported = 7

/// What a write changes, as the archive names it.
type WriteKind =
    /// `write`: parameters (1C).
    | Params = 0
    /// `restore`: parameters from a backup (1C).
    | Restore = 1
    /// `filters`: switches (2C TLV).
    | Filters = 2
    /// `filters --from`: switches from a backup (2C TLV).
    | FiltersRestore = 3
    /// `filters --auto`: automatic filter setup (2C 00).
    | FilterAutoSet = 4
    /// A write frame Gatesmith has no name for (only in copied-in logs).
    | Other = 5
    /// A firmware update (E0, records, E1).
    | Firmware = 6
    /// A Z-2 parameters card: 1F codes, one frame each. Its changes are the card's switches that differ from the
    /// factory defaults (FilterSet.Default), as the reader that takes the card holds them.
    | ParametersCard = 7

/// One field a write changes, or did not set as sent, as the session record keeps it: English text, so records of
/// every kind of write, and copied-in ones, read the same.
type StepChange =
    {
        Field: string
        Before: string
        After: string
    }

    static member Of(c: ParamChange) =
        {
            Field = c.Caption
            Before = c.BeforeText
            After = c.AfterText
        }

    static member Of(c: FilterChange) =
        {
            Field = c.Caption
            Before = c.BeforeText
            After = c.AfterText
        }

/// One step of a session. Empty strings and arrays stand for "none".
type SessionStep =
    {
        Time: DateTimeOffset
        Kind: StepKind
        Text: string
        /// The reader's model and firmware (ReaderRead).
        Reader: string
        /// What the write changes (Sent, Result).
        Write: Nullable<WriteKind>
        Changes: StepChange[]
        Outcome: Nullable<WriteOutcome>
        ExitCode: Nullable<int>
        /// A file in the session folder (BackupSaved).
        File: string
        /// Raw bytes, status codes, the port: shown only on request.
        Technical: string
    }

    /// A step with only a kind and a text.
    static member Of(time: DateTimeOffset, kind: StepKind, text: string) =
        {
            Time = time
            Kind = kind
            Text = text
            Reader = ""
            Write = Nullable()
            Changes = [||]
            Outcome = Nullable()
            ExitCode = Nullable()
            File = ""
            Technical = ""
        }

/// One line of the archive: a session, worked out from its steps.
type SessionSummary =
    {
        /// The folder name: when the session started and the command (`<backup>-backup` for a backup copied in on
        /// its own; `-2`, `-3` when names clash).
        Id: string
        Folder: string
        Started: DateTimeOffset
        /// When it closed, or when its last step was recorded.
        Ended: DateTimeOffset
        Command: string
        Readers: string[]
        /// Writes sent.
        Writes: int
        /// What the last write whose end was recorded changes.
        LastWrite: Nullable<WriteKind>
        /// How that write ended.
        Outcome: Nullable<WriteOutcome>
        /// A write was sent with no result or refusal after it, or a backup saved with nothing after it (never for a
        /// copied-in session): a write may have gone out. A session closes only once its write returned, so one that
        /// ended after a backup sent nothing (a CLI user who declined, a failure before sending).
        WriteInFlight: bool
        /// Null when the session never closed (killed or crashed) or was copied in.
        ExitCode: Nullable<int>
        Imported: bool
        /// Lines of the step record that could not be read.
        Unreadable: int
        /// Why the record could not be read at all, or "".
        Problem: string
    }

type SessionRecord =
    {
        Summary: SessionSummary
        Steps: SessionStep[]
    }

/// What a legacy import copied, or the old files it could not open (`<folder>/<name>: why`): then it copied nothing,
/// and the next import tries again.
type LegacyImport =
    {
        Sessions: int
        Backups: int
        Skipped: string[]
    }

    static member Nothing =
        {
            Sessions = 0
            Backups = 0
            Skipped = [||]
        }

[<RequireQualifiedAccess>]
module SessionFiles =

    [<Literal>]
    let Steps = "steps.jsonl"

    [<Literal>]
    let Traffic = "traffic.jsonl"

    /// Written once the old logs and backups folders were imported.
    [<Literal>]
    let ImportedMarker = "imported-legacy.txt"

    /// How a session folder and a backup name start: when they were made, to the millisecond.
    [<Literal>]
    let Stamp = "yyyyMMdd-HHmmss-fff"

    /// A session folder the import is still building; it gets its real name only when complete.
    [<Literal>]
    let Staging = ".importing"

module internal StepJson =

    // The words on disk, indexed by enum value: each array follows its enum. Never rename or drop a word, or older
    // records lose that step or field; a test pins every word.
    let private kinds =
        [|
            "opened"
            "reader"
            "backup"
            "sent"
            "result"
            "refused"
            "closed"
            "imported"
        |]

    let private writes =
        [|
            "params"
            "restore"
            "filters"
            "filters-restore"
            "filter-auto-set"
            "other"
            "firmware"
            "parameters-card"
        |]

    let private outcomes =
        [|
            "verified"
            "applied"
            "not-verified"
            "refused"
            "refused-but-changed"
            "refused-unchecked"
            "unconfirmed"
        |]

    let private word (words: string[]) (i: int) =
        if i >= 0 && i < words.Length then words[i] else "unknown"

    let private index (words: string[]) (w: string) = Array.IndexOf(words, w)

    let write (s: SessionStep) : string =
        use ms = new MemoryStream()

        do
            use w = new Utf8JsonWriter(ms)

            let text (n: string) (v: string) =
                if v <> "" then
                    w.WriteString(n, v)

            w.WriteStartObject()
            w.WriteString("t", s.Time.ToString("O", CultureInfo.InvariantCulture))
            w.WriteString("kind", word kinds (int s.Kind))
            text "text" s.Text
            text "reader" s.Reader

            if s.Write.HasValue then
                w.WriteString("write", word writes (int s.Write.Value))

            if s.Changes.Length > 0 then
                w.WriteStartArray "changes"

                for c in s.Changes do
                    w.WriteStartObject()
                    w.WriteString("field", c.Field)
                    w.WriteString("before", c.Before)
                    w.WriteString("after", c.After)
                    w.WriteEndObject()

                w.WriteEndArray()

            if s.Outcome.HasValue then
                w.WriteString("outcome", word outcomes (int s.Outcome.Value))

            if s.ExitCode.HasValue then
                w.WriteNumber("exit", s.ExitCode.Value)

            text "file" s.File
            text "technical" s.Technical
            w.WriteEndObject()

        Encoding.UTF8.GetString(ms.ToArray())

    /// A step, or None for a line that is not one (cut short by a crash, or a kind this Gatesmith does not know).
    let tryRead (line: string) : SessionStep option =
        try
            use doc = JsonDocument.Parse line
            let r = doc.RootElement

            let text (e: JsonElement) (n: string) =
                match e.TryGetProperty n with
                | true, v when v.ValueKind = JsonValueKind.String -> v.GetString() |> string
                | _ -> ""

            let kind = index kinds (text r "kind")
            let write = index writes (text r "write")
            let outcome = index outcomes (text r "outcome")

            match DateTimeOffset.TryParse(text r "t", CultureInfo.InvariantCulture, DateTimeStyles.None) with
            | true, time when kind >= 0 ->
                Some
                    {
                        Time = time
                        Kind = enum<StepKind> kind
                        Text = text r "text"
                        Reader = text r "reader"
                        Write =
                            if write >= 0 then
                                Nullable(enum<WriteKind> write)
                            else
                                Nullable()
                        Changes =
                            match r.TryGetProperty "changes" with
                            | true, a when a.ValueKind = JsonValueKind.Array ->
                                [|
                                    for c in a.EnumerateArray() ->
                                        {
                                            Field = text c "field"
                                            Before = text c "before"
                                            After = text c "after"
                                        }
                                |]
                            | _ -> [||]
                        Outcome =
                            if outcome >= 0 then
                                Nullable(enum<WriteOutcome> outcome)
                            else
                                Nullable()
                        ExitCode =
                            match r.TryGetProperty "exit" with
                            | true, v when v.ValueKind = JsonValueKind.Number -> Nullable(v.GetInt32())
                            | _ -> Nullable()
                        File = text r "file"
                        Technical = text r "technical"
                    }
            | _ -> None
        with
        | :? JsonException
        | :? InvalidOperationException
        | :? FormatException -> None

    let summarize
        (folder: string)
        (steps: SessionStep[])
        (unreadable: int)
        (problem: string)
        (fallback: DateTimeOffset)
        =
        let started =
            match Array.tryHead steps with
            | Some s -> s.Time
            | None -> fallback

        let lastOf k =
            steps |> Array.tryFindBack (fun s -> s.Kind = k)

        let lastIndex (ks: StepKind list) =
            steps
            |> Array.tryFindIndexBack (fun s -> List.contains s.Kind ks)
            |> Option.defaultValue -1

        let closed = lastOf StepKind.Closed
        let result = lastOf StepKind.Result
        let imported = steps |> Array.exists (fun s -> s.Kind = StepKind.Imported)

        {
            Id = Path.GetFileName folder
            Folder = folder
            Started = started
            // The Closed step when there is one: a copied-in backup can carry a later time than the run's end.
            Ended =
                match closed, Array.tryLast steps with
                | Some s, _
                | None, Some s -> s.Time
                | None, None -> started
            Command =
                match steps |> Array.tryFind (fun s -> s.Kind = StepKind.Opened) with
                | Some s -> s.Text
                | None -> ""
            Readers =
                steps
                |> Array.filter (fun s -> s.Kind = StepKind.ReaderRead)
                |> Array.map _.Reader
                |> Array.distinct
            Writes = steps |> Array.sumBy (fun s -> if s.Kind = StepKind.Sent then 1 else 0)
            LastWrite =
                match result with
                | Some s -> s.Write
                | None -> Nullable()
            Outcome =
                match result with
                | Some s -> s.Outcome
                | None -> Nullable()
            WriteInFlight =
                not imported
                && (lastIndex [ StepKind.Sent ] > lastIndex [ StepKind.Result; StepKind.Refused ]
                    || lastIndex [ StepKind.BackupSaved ] >
                        lastIndex [ StepKind.Sent; StepKind.Result; StepKind.Refused; StepKind.Closed ])
            ExitCode =
                match closed with
                | Some s -> s.ExitCode
                | None -> Nullable()
            Imported = imported
            Unreadable = unreadable
            Problem = problem
        }

    /// The reader as the archive names it.
    let readerName (d: DeviceInfo) =
        let name =
            if d.Model.HasValue then
                ModelName.ofDevice d
            else
                $"unknown model {d.ModelByte}"

        $"{name}, firmware {d.Firmware}"

/// Records one session's steps in its folder (a line each, appended as they happen) and saves its backups there; the
/// session's traffic log usually goes there too (`TrafficLogPath`). Recording never throws into the session: the
/// first failure while a step is made or written, whatever it is (a full disk or a bug), stops the record, Failure
/// says why and OnStopped tells it. SaveBackup is the exception: it throws when the backup cannot be saved or the
/// record has stopped (before or while saving it), so no write starts without both.
[<Sealed>]
type SessionRecorder internal (folder: string, time: TimeProvider, initialFailure: exn | null) =
    let gate = obj ()
    let stepsPath = Path.Combine(folder, SessionFiles.Steps)
    let mutable failure = initialFailure
    let stopped = Event<exn>()

    let now () = time.GetLocalNow()

    /// Appends one line. A file another program holds for a moment (a virus scanner, a backup tool) is tried a few
    /// more times; the stream is shared, so the archive can read a session while it is being recorded.
    let rec append (line: byte[]) (tries: int) =
        try
            use stream =
                new FileStream(stepsPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite ||| FileShare.Delete)

            stream.Write(line, 0, line.Length)
        with e when e.GetType() = typeof<IOException> && tries > 1 ->
            Thread.Sleep 25
            append line (tries - 1)

    /// Makes a step and writes it, unless the record stopped: the one way a step is recorded. The first failure,
    /// whatever it is (a full disk, or a bug while the step is made or written), stops the record instead of reaching
    /// the caller, whose write may have gone out, and is told (OnStopped) outside the lock.
    let record (make: unit -> SessionStep) =
        let stops: exn | null =
            lock gate (fun () ->
                if not (isNull failure) then
                    null
                else
                    try
                        append (Encoding.UTF8.GetBytes(StepJson.write (make ()) + "\n")) 5
                        null
                    with e ->
                        failure <- e
                        e)

        match stops with
        | null -> ()
        | e -> stopped.Trigger e

    /// What failure SaveBackup throws once the record stopped (`f` why), with `more` after it.
    let recordStopped (f: exn) (more: string) =
        IOException($"the session record stopped ({ErrorText.short f}){more}", f)

    let sent (kind: WriteKind) (changes: StepChange seq) (frame: byte[]) =
        { SessionStep.Of(now (), StepKind.Sent, "") with
            Write = Nullable kind
            Changes = Array.ofSeq changes
            Technical = Hex.format frame
        }

    let result kind outcome (changes: StepChange seq) (status: byte) (after: byte[] option) (problem: string | null) =
        let readBack =
            match after with
            | None -> "no read-back"
            | Some a -> $"read back {Hex.format a}"

        { SessionStep.Of(now (), StepKind.Result, string problem) with
            Write = Nullable kind
            Outcome = Nullable outcome
            Changes = Array.ofSeq changes
            Technical = $"reply {status:X2}; {readBack}"
        }

    /// Awaits the write, then records it as sent (`sentOf` its result: what went out, `changes` what it changes) and
    /// its result (`ended`). A write that ended unconfirmed is recorded as sent (`unconfirmed` its exception: what went
    /// out) with an Unconfirmed result, and its exception rethrown; one that stopped before sending (the reader
    /// changed, a failed re-read, a model without that write, a stopped record or traffic log, cancellation) records
    /// nothing here. Recording throws nothing: each step, `changes` included, is made inside record.
    let recordWrite
        kind
        (changes: unit -> StepChange seq)
        (sentOf: 'T -> byte[])
        (unconfirmed: DeviceException -> byte[])
        (write: Task<'T>)
        (ended: 'T -> SessionStep)
        =
        task {
            try
                let! r = write
                record (fun () -> sent kind (changes ()) (sentOf r))
                record (fun () -> ended r)
                return r
            with :? DeviceException as e when e.Code = ErrorCode.WriteUnconfirmed ->
                record (fun () -> sent kind (changes ()) (unconfirmed e))

                record (fun () ->
                    { SessionStep.Of(now (), StepKind.Result, e.Message) with
                        Write = Nullable kind
                        Outcome = Nullable WriteOutcome.Unconfirmed
                    })

                ExceptionDispatchInfo.Throw e
                return Unchecked.defaultof<'T>
        }

    /// recordWrite for a write of one frame, which went out whether it was confirmed or not.
    let recordFrame kind changes (frame: byte[]) write ended =
        recordWrite kind changes (fun _ -> frame) (fun _ -> frame) write ended

    member _.Folder = folder

    member _.Id = Path.GetFileName folder

    /// Where the session's traffic log goes, unless the user named another file or wants none.
    member _.TrafficLogPath = Path.Combine(folder, SessionFiles.Traffic)

    /// Why the record stopped (or never started: the folder could not be made), or null while it works.
    member _.Failure = failure

    /// Tells `tell` why the record stopped, once: at once when it stopped already, else as it stops, on the thread
    /// that recorded the step. `tell` must not throw: recording never throws.
    member internal _.OnStopped(tell: exn -> unit) =
        let already: exn | null =
            lock gate (fun () ->
                if isNull failure then
                    stopped.Publish.Add tell
                    null
                else
                    failure)

        match already with
        | null -> ()
        | f -> tell f

    /// The clock the record's steps are stamped by.
    member internal _.Clock = time

    member internal _.Opened(command: string, port: string) =
        record (fun () ->
            { SessionStep.Of(now (), StepKind.Opened, command) with
                Technical = port
            })

    member _.ReaderRead(r: ReadResult) =
        record (fun () ->
            let d = r.Device

            let technical =
                [
                    yield $"28 {Hex.format d.Raw}"
                    match r.Params with
                    | null -> ()
                    | p -> yield $"2A {Hex.format p.Raw}"
                    match r.Filters with
                    | null -> ()
                    | f -> yield $"2B {Hex.format f.Raw}"
                ]
                |> String.concat "; "

            { SessionStep.Of(now (), StepKind.ReaderRead, "") with
                Reader = StepJson.readerName d
                Technical = technical
            })

    /// Saves `b` in the session folder (never over another file), records it and returns its path. Throws when it
    /// cannot be saved (leaving no partial file) or when the record has stopped: the caller then sends nothing.
    member _.SaveBackup(b: Backup) : string =
        match failure with
        | null -> ()
        | f -> raise (recordStopped f "")

        let stamp =
            b.Created.ToLocalTime().ToString(SessionFiles.Stamp, CultureInfo.InvariantCulture)

        // A second backup in the same millisecond gets -2, and so on.
        let path =
            Seq.initInfinite (fun n -> if n = 0 then "" else $"-{n + 1}")
            |> Seq.map (fun more -> Path.Combine(folder, $"{stamp}-model{b.Device.ModelByte}{more}.json"))
            |> Seq.find (File.Exists >> not)

        let notSaved (e: exn) =
            IOException($"the backup could not be saved ({e.Message})", e)

        // CreateNew throws when the file appeared meanwhile; that file is not ours to remove.
        let stream =
            try
                new FileStream(path, FileMode.CreateNew, FileAccess.Write)
            with DiskError e ->
                raise (notSaved e)

        try
            use writer = new StreamWriter(stream)
            writer.Write(Backup.toJson b)
        with e ->
            stream.Dispose()
            tryDelete path

            match e with
            | DiskError e -> raise (notSaved e)
            | _ -> reraise ()

        record (fun () ->
            { SessionStep.Of(now (), StepKind.BackupSaved, "") with
                File = Path.GetFileName path
            })

        // The backup is kept, but a write that starts now would not be recorded.
        match failure with
        | null -> path
        | f -> raise (recordStopped f $"; the backup was kept: {path}")

    /// Awaits a parameter write the caller started and records it: Sent and Result once it returned, Sent and an
    /// Unconfirmed result when it ended unconfirmed (rethrown), nothing when it stopped before sending.
    member _.RecordWriteAsync
        (kind: WriteKind, changes: ParamChange seq, frame: byte[], write: Task<ParamWriteResult>)
        : Task<ParamWriteResult> =
        let changes () =
            changes |> Seq.map (fun (c: ParamChange) -> StepChange.Of c)

        recordFrame kind changes frame write (fun w ->
            let after = w.After |> Option.ofObj |> Option.map _.Raw

            let wrong =
                Array.append w.Mismatches w.ChangedElsewhere
                |> Array.map (fun (c: ParamChange) -> StepChange.Of c)

            result kind w.Outcome wrong w.ReplyStatus after w.ReadBackProblem)

    /// As above, for a TLV filter write.
    member _.RecordWriteAsync
        (kind: WriteKind, changes: FilterChange seq, frame: byte[], write: Task<FilterWriteResult>)
        : Task<FilterWriteResult> =
        let changes () =
            changes |> Seq.map (fun (c: FilterChange) -> StepChange.Of c)

        recordFrame kind changes frame write (fun w ->
            let after = w.After |> Option.ofObj |> Option.map _.Raw

            result
                kind
                w.Outcome
                (w.Mismatches |> Array.map (fun (c: FilterChange) -> StepChange.Of c))
                w.ReplyStatus
                after
                w.ReadBackProblem)

    /// As above, for automatic filter setup.
    member _.RecordWriteAsync(frame: byte[], write: Task<AutoSetResult>) : Task<AutoSetResult> =
        recordFrame WriteKind.FilterAutoSet (fun () -> []) frame write (fun a ->
            let after = a.After |> Option.ofObj |> Option.map _.Raw
            result WriteKind.FilterAutoSet a.Outcome [] a.ReplyStatus after a.ReadBackProblem)

    /// As above, for a parameters card: the frames that went out are recorded together (when unconfirmed, those
    /// ParametersCardUnconfirmedException.Sent lists, a code that got no answer included), with how many codes were
    /// accepted; no read-back follows.
    member _.RecordWriteAsync(write: Task<ParametersCardResult>, card: FilterSet) : Task<ParametersCardResult> =
        let changes () =
            FilterPlan.cardChanges card
            |> Seq.map (fun (c: FilterChange) -> StepChange.Of c)

        let unconfirmed (e: DeviceException) =
            match e with
            | :? ParametersCardUnconfirmedException as c -> Array.concat c.Sent
            | _ -> FilterWrite.cardFrames card |> Array.concat

        recordWrite WriteKind.ParametersCard changes (fun c -> Array.concat c.Sent) unconfirmed write (fun c ->
            let accepted = $"{c.Accepted} of {c.Codes.Length} codes accepted"

            let problem =
                if c.Armed then
                    null
                elif c.NeedsObjectCard then
                    $"{accepted}: the Z-2 has no Object card registered"
                else
                    $"{accepted}: the Z-2 refused code {c.RefusedCode.Value:X2}"

            result WriteKind.ParametersCard c.Outcome [] c.ReplyStatus None problem)

    member _.Refused(why: string) =
        record (fun () -> SessionStep.Of(now (), StepKind.Refused, why))

    /// Records that a firmware update of `device` with `image` started (`resuming` an unfinished one): its first stage
    /// was reported, so the reader may have been sent a write. A file that may be for another reader (`RomFit.Unsure`,
    /// installed on the user's Start or yes alone) names the readers whose images share its banner.
    member _.FlashStarted(device: DeviceInfo, image: RomImage, resuming: bool) =
        record (fun () ->
            let resumed = if resuming then "; resumed" else ""

            let shared =
                if Rom.fit device image = RomFit.Unsure then
                    let readers = String.Join(", ", Rom.madeFor image)
                    $"; images for {readers} share its banner"
                else
                    ""

            { SessionStep.Of(now (), StepKind.Sent, "") with
                Reader = StepJson.readerName device
                Write = Nullable WriteKind.Firmware
                Technical = $"{image.Records} records; banner {image.Banner}{shared}{resumed}"
            })

    /// Records how a firmware update that started ended: Applied when the reader confirmed the end, else Unconfirmed
    /// (it may wait in update mode), with why it failed, or "stopped".
    member _.FlashEnded(result: FlashResult) =
        record (fun () ->
            let text =
                if result.End = FlashEnd.Stopped then
                    "stopped"
                else
                    string result.Problem

            { SessionStep.Of(now (), StepKind.Result, text) with
                Write = Nullable WriteKind.Firmware
                Outcome =
                    Nullable(
                        if result.End = FlashEnd.Done then
                            WriteOutcome.Applied
                        else
                            WriteOutcome.Unconfirmed
                    )
            })

    member _.Closed(exitCode: int, error: string | null) =
        record (fun () ->
            { SessionStep.Of(now (), StepKind.Closed, string error) with
                ExitCode = Nullable exitCode
            })

/// The traffic log a session is given: `traffic`, which also stops writes once the session record stopped, so no
/// write goes out that the record would miss. Why the record stopped is written whole into it as it stops: the record
/// cannot write it down, and the app and the CLI show only its short text. Its Failure is the record's first, the
/// cause when one full disk stops both.
[<Sealed>]
type RecordedTrafficLog(traffic: ITrafficLog, steps: SessionRecorder) =
    do
        steps.OnStopped(fun f ->
            // A log that throws breaks its contract (ITrafficLog.Write): the record's Failure still refuses writes.
            try
                traffic.Write
                    {
                        Time = steps.Clock.GetUtcNow()
                        Direction = TrafficDirection.Note
                        Command = 0uy
                        Hex = ""
                        Note = ErrorText.whole "the session record stopped" f
                    }
            with _ ->
                ())

    interface ITrafficLog with
        member _.Write entry = traffic.Write entry

        member _.Failure =
            match steps.Failure with
            | null -> traffic.Failure
            | f -> f

/// The progress a firmware update reports through: it records the update's start on the first report (until then
/// nothing but a read went out) and passes each report on at once; `Ended` records how a started update ended.
[<Sealed>]
type RecordedFlash
    (steps: SessionRecorder, device: DeviceInfo, image: RomImage, resuming: bool, onReport: Action<FlashProgress>) =
    let mutable last = Nullable<FlashProgress>()

    /// The last report; null while nothing but a read went out.
    member _.Last = last

    /// Records how the update ended, once it started; nothing when it did not.
    member _.Ended(result: FlashResult) =
        if last.HasValue then
            steps.FlashEnded result

    interface IProgress<FlashProgress> with
        member _.Report p =
            if not last.HasValue then
                steps.FlashStarted(device, image, resuming)

            last <- Nullable p
            onReport.Invoke p

/// Copies what an older Gatesmith kept in `logs` and `backups` into session folders. A log file is one run, or
/// several when they started in the same second (the earliest names had no milliseconds, and the log appends).
module internal Legacy =

    type private Run =
        {
            File: string
            Id: string
            Command: string
            Port: string
            Lines: ResizeArray<string>
            Steps: ResizeArray<SessionStep>
            Backups: ResizeArray<string>
            mutable First: DateTimeOffset option
            mutable Last: DateTimeOffset option
            mutable ReaderSeen: bool
            /// A 5E request went out: from then on, every reply of the run may hold key bytes.
            mutable KeysAsked: bool
            mutable Notes: string list
        }

    let private str (e: JsonElement) (n: string) =
        if e.ValueKind <> JsonValueKind.Object then
            ""
        else
            match e.TryGetProperty n with
            | true, v when v.ValueKind = JsonValueKind.String -> v.GetString() |> string
            | _ -> ""

    let private tryHex (s: string) =
        Hex.tryParse s |> Option.defaultValue [||]

    /// A request line: requests carry no key bytes.
    let private isTx (line: string) = line.Contains "\"dir\":\"tx\""

    let private keyReply =
        Regex(@"\b02 [0-9A-F]{2} [0-9A-F]{2} 5E [0-9A-F]{2}((?: (?:[0-9A-F]{2}|\*\*))+)", RegexOptions.CultureInvariant)

    /// Masks the key bytes of any 5E reply in a copied line, as the session log does: earlier builds could log a
    /// late one in the clear. Requests carry no key bytes and are kept as they are.
    let private maskKeys (line: string) =
        if isTx line then
            line
        else
            keyReply.Replace(
                line,
                fun m ->
                    let keys = m.Groups[1]

                    m.Value.Substring(0, keys.Index - m.Index)
                    + Regex.Replace(keys.Value, "[0-9A-F]{2}", "**")
            )

    let private keyRequest =
        Regex("\"hex\":\"02 [0-9A-F]{2} [0-9A-F]{2} 5E", RegexOptions.CultureInvariant)

    let private hexField =
        Regex("\"hex\":\"([0-9A-F* ]*)", RegexOptions.CultureInvariant)

    /// Masks a reply line of a run that asked for keys. Only a complete frame with a valid checksum stays readable: a
    /// 28 reply (the reader's identity) whole, any other its header. A loose piece of a key reply has no header to
    /// find it by, and may even start with 02.
    let private maskReplies (line: string) =
        if isTx line then
            line
        else
            hexField.Replace(
                line,
                fun m ->
                    let tokens = m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    let bytes = tryHex m.Groups[1].Value

                    let shown =
                        match Frame.parse bytes bytes.Length with
                        | ParseResult.Frame(reply, length) when length = tokens.Length ->
                            if reply.Command = Command.Version then length else 5
                        | _ -> 0

                    let masked =
                        tokens
                        |> Array.mapi (fun i t -> if i < shown then t else "**")
                        |> String.concat " "

                    $"\"hex\":\"{masked}"
            )

    let private kindOf (frame: byte[]) =
        match frame[3] with
        | Command.WriteParams -> WriteKind.Params
        | Command.WriteFilters when frame.Length = 7 && frame[4] = 0uy -> WriteKind.FilterAutoSet
        | Command.WriteFilters -> WriteKind.Filters
        | _ -> WriteKind.Other

    /// Splits one log file into runs (a meta line starts each) and turns their frames into steps. Every line is kept
    /// in its run's traffic (key bytes masked), also the ones that cannot be read.
    let private runsOf (path: string) (lines: string[]) =
        let file = Path.GetFileName path
        let stem = Path.GetFileNameWithoutExtension path
        let runs = ResizeArray<Run>()

        let start (meta: JsonElement option) =
            let field n =
                match meta with
                | Some m -> str m n
                | None -> ""

            let command =
                match field "command" with
                | "" -> stem.Substring(stem.LastIndexOf '-' + 1)
                | c -> c

            runs.Add
                {
                    File = file
                    Id = (if runs.Count = 0 then stem else $"{stem}-{runs.Count + 1}")
                    Command = command
                    Port = $"""{field "port"} {field "usb"}""".Trim()
                    Lines = ResizeArray()
                    Steps = ResizeArray()
                    Backups = ResizeArray()
                    First = None
                    Last = None
                    ReaderSeen = false
                    KeysAsked = false
                    Notes = []
                }

        let current () =
            if runs.Count = 0 then
                start None

            runs[runs.Count - 1]

        let entry (run: Run) (e: JsonElement) =
            match DateTimeOffset.TryParse(str e "t", CultureInfo.InvariantCulture, DateTimeStyles.None) with
            | true, t ->
                if run.First.IsNone then
                    run.First <- Some t

                run.Last <- Some t
                let bytes = tryHex (str e "hex")

                match str e "dir" with
                | "tx" when bytes.Length >= 6 ->
                    match Requests.riskOf bytes[3] with
                    | Risk.ConfigWrite
                    | Risk.Disruptive ->
                        run.Steps.Add
                            { SessionStep.Of(t, StepKind.Sent, "") with
                                Write = Nullable(kindOf bytes)
                                Technical = Hex.format bytes
                            }
                    | _ -> ()
                | "rx" when not run.ReaderSeen ->
                    // Only one whole 28 reply with a valid checksum names the reader, never a piece that looks like one.
                    match Frame.parse bytes bytes.Length with
                    | ParseResult.Frame(reply, length) when
                        length = bytes.Length && reply.Command = Command.Version && reply.IsOk
                        ->
                        match DeviceInfo.tryDecode reply.Data with
                        | Some d ->
                            run.ReaderSeen <- true

                            run.Steps.Add
                                { SessionStep.Of(t, StepKind.ReaderRead, "") with
                                    Reader = StepJson.readerName d
                                    Technical = $"28 {Hex.format d.Raw}"
                                }
                        | None -> ()
                    | _ -> ()
                | "note" -> run.Notes <- str e "note" :: run.Notes
                | _ -> ()
            | _ -> ()

        let keep (run: Run) (line: string) =
            // Told from the raw line, so a request line too broken to read still marks the run.
            if isTx line && keyRequest.IsMatch line then
                run.KeysAsked <- true

            run.Lines.Add(if run.KeysAsked then maskReplies line else line)

        for line in lines |> Array.map maskKeys do
            if line.Trim() <> "" then
                let parsed =
                    try
                        Some(JsonDocument.Parse line)
                    with :? JsonException ->
                        None

                match parsed with
                | Some doc ->
                    use doc = doc
                    let e = doc.RootElement

                    // A line that is valid JSON but not an object is kept and otherwise ignored.
                    let meta =
                        if e.ValueKind = JsonValueKind.Object then
                            match e.TryGetProperty "meta" with
                            | true, m -> Some m
                            | _ -> None
                        else
                            None

                    match meta with
                    | Some m ->
                        start (if m.ValueKind = JsonValueKind.Object then Some m else None)
                        keep (current ()) line
                    | None ->
                        let run = current ()
                        entry run e
                        keep run line
                | None -> keep (current ()) line

        runs

    /// Copies the old folders into session folders, then writes `marker`; when an old file cannot be opened it copies
    /// nothing, and the next import tries again. The old files stay where they are. Each session is built under a
    /// staging name and renamed when complete, so an interrupted import leaves no half-made session in the archive
    /// (List skips staging folders); the next import removes them and builds those sessions again.
    let import (sessions: string) (logs: string) (backups: string) (marker: string) : LegacyImport =
        for d in Directory.GetDirectories(sessions, "*" + SessionFiles.Staging) do
            try
                Directory.Delete(d, true)
            with DiskError e ->
                raise (IOException($"an unfinished import in {d} could not be removed ({e.Message})", e))

        let skipped = ResizeArray<string>()

        // Every old file is read before any is parsed: one that cannot be opened stops the import at once.
        let readAll (dir: string) pattern (load: string -> 'T) =
            if Directory.Exists dir then
                Directory.GetFiles(dir, pattern)
                |> Array.sort
                |> Array.choose (fun p ->
                    try
                        Some(p, load p)
                    with DiskError e ->
                        skipped.Add $"{Path.GetFileName dir}/{Path.GetFileName p}: {e.Message}"
                        None)
            else
                [||]

        let logFiles = readAll logs "*.jsonl" (fun p -> File.ReadAllLines p)
        let backupFiles = readAll backups "*.json" (fun p -> File.ReadAllText p)

        // All or nothing: with an old file unreadable, a backup could land in the wrong session or twice.
        if skipped.Count > 0 then
            { LegacyImport.Nothing with
                Skipped = skipped.ToArray()
            }
        else
            let runs = logFiles |> Array.collect (fun (p, lines) -> (runsOf p lines).ToArray())
            let orphans = ResizeArray<string * DateTimeOffset * string>()

            for path, text in backupFiles do
                let name = Path.GetFileName path

                // A backup that cannot be parsed is still copied, with a note.
                let created, problem =
                    try
                        (Backup.ofJson text).Created, ""
                    with :? FormatException as e ->
                        DateTimeOffset(File.GetLastWriteTime path), $"not readable: {e.Message}"

                // The run whose log names the backup; otherwise the one running when it was saved.
                let run =
                    runs
                    |> Array.tryFind (fun r -> r.Notes |> List.exists (fun n -> n.Contains name))
                    |> Option.orElseWith (fun () ->
                        runs
                        |> Array.tryFindBack (fun r ->
                            match r.First, r.Last with
                            | Some a, Some b -> created >= a.AddSeconds -1.0 && created <= b.AddSeconds 5.0
                            | _ -> false))

                match run with
                | Some r ->
                    r.Backups.Add path

                    r.Steps.Add
                        { SessionStep.Of(created, StepKind.BackupSaved, problem) with
                            File = name
                        }
                | None -> orphans.Add(path, created, problem)

            /// Builds one session; false when it exists already (a folder under its real name is complete: it was
            /// moved there only after everything was copied).
            let write (id: string) (lines: string seq) (steps: SessionStep seq) (copies: string seq) =
                let final = Path.Combine(sessions, id)

                if Directory.Exists final then
                    false
                else
                    let staging = final + SessionFiles.Staging
                    Directory.CreateDirectory staging |> ignore

                    for c in copies do
                        File.Copy(c, Path.Combine(staging, Path.GetFileName c))

                    if not (Seq.isEmpty lines) then
                        File.WriteAllLines(Path.Combine(staging, SessionFiles.Traffic), lines)

                    let ordered = steps |> Seq.sortBy _.Time |> Seq.map StepJson.write
                    File.WriteAllLines(Path.Combine(staging, SessionFiles.Steps), ordered)
                    Directory.Move(staging, final)
                    true

            let mutable sessionsMade = 0
            let mutable backupsCopied = 0

            for r in runs do
                let started =
                    r.First
                    |> Option.defaultValue (DateTimeOffset(File.GetLastWriteTime(Path.Combine(logs, r.File))))

                let steps =
                    [
                        SessionStep.Of(started, StepKind.Imported, $"logs/{r.File}")
                        { SessionStep.Of(started, StepKind.Opened, r.Command) with
                            Technical = r.Port
                        }
                        yield! r.Steps
                        // The end of the copied log; the run's exit code was not recorded then.
                        SessionStep.Of(r.Last |> Option.defaultValue started, StepKind.Closed, "")
                    ]

                if write r.Id r.Lines steps r.Backups then
                    sessionsMade <- sessionsMade + 1
                    backupsCopied <- backupsCopied + r.Backups.Count

            for path, created, problem in orphans do
                let name = Path.GetFileName path

                let steps =
                    [
                        SessionStep.Of(created, StepKind.Imported, $"backups/{name}")
                        { SessionStep.Of(created, StepKind.BackupSaved, problem) with
                            File = name
                        }
                    ]

                if write $"{Path.GetFileNameWithoutExtension path}-backup" [] steps [ path ] then
                    sessionsMade <- sessionsMade + 1
                    backupsCopied <- backupsCopied + 1

            File.WriteAllText(
                marker,
                $"Imported {DateTimeOffset.Now:O} from {logs} and {backups}; the originals were kept.\n"
            )

            {
                Sessions = sessionsMade
                Backups = backupsCopied
                Skipped = [||]
            }

/// One folder per session under `root/sessions`. `root` is Gatesmith's own folder in the platform's per-user data
/// folder: `DefaultRoot` for the CLI and the app.
[<Sealed>]
type SessionStore(root: string, time: TimeProvider) =
    let sessions = Path.Combine(root, "sessions")

    /// Shared with a recorder that is still appending.
    let readLines (path: string) =
        if File.Exists path then
            use stream =
                new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite ||| FileShare.Delete)

            use reader = new StreamReader(stream)

            reader.ReadToEnd().Split('\n')
            |> Array.map _.TrimEnd('\r')
            |> Array.filter (fun l -> l.Trim() <> "")
        else
            [||]

    let read (folder: string) =
        let fallback =
            try
                DateTimeOffset(Directory.GetCreationTime folder)
            with DiskError _ ->
                time.GetLocalNow()

        try
            let lines = readLines (Path.Combine(folder, SessionFiles.Steps))
            let steps = lines |> Array.choose StepJson.tryRead

            {
                Summary = StepJson.summarize folder steps (lines.Length - steps.Length) "" fallback
                Steps = steps
            }
        with DiskError e ->
            {
                Summary = StepJson.summarize folder [||] 0 e.Message fallback
                Steps = [||]
            }

    new(root: string) = SessionStore(root, TimeProvider.System)

    /// Gatesmith's folder in the user's local application data (`%LOCALAPPDATA%\Gatesmith`, `~/.local/share/Gatesmith`
    /// on Linux): `sessions`, the app's `preferences.json`, and the `logs` and `backups` an older Gatesmith kept.
    /// Creates the parent folder when a fresh account has none. Throws an IOException when it cannot, or when the
    /// system names no such folder (DirectoryNotFoundException), rather than fall back to a path relative to the
    /// current folder.
    static member DefaultRoot =
        let data =
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.Create
            )

        if not (Path.IsPathRooted data) then
            raise (DirectoryNotFoundException "the system names no local application data folder (is HOME set?)")

        Path.Combine(data, "Gatesmith")

    /// The folder that holds one folder per session.
    member _.Folder = sessions

    /// Creates the folder of a new session and records that it opened. Never throws for the disk: when the folder
    /// cannot be made, the recorder starts with Failure set (reads can go on without its traffic log; a write is
    /// refused, as its backup cannot be saved). `command` names the folder: letters, digits and '-' only.
    member _.Start(command: string, port: string) : SessionRecorder =
        if
            command = ""
            || command |> Seq.exists (fun c -> not (Char.IsAsciiLetterOrDigit c || c = '-'))
        then
            raise (ArgumentException $"'{command}' cannot name a session: use letters, digits and '-'")

        let name =
            $"""{time.GetLocalNow().ToString(SessionFiles.Stamp, CultureInfo.InvariantCulture)}-{command}"""

        let folder =
            Seq.initInfinite (fun n -> if n = 0 then name else $"{name}-{n + 1}")
            |> Seq.map (fun id -> Path.Combine(sessions, id))
            |> Seq.find (Directory.Exists >> not)

        let recorder =
            try
                Directory.CreateDirectory folder |> ignore
                SessionRecorder(folder, time, null)
            with DiskError e ->
                SessionRecorder(folder, time, e)

        recorder.Opened(command, port)

        recorder

    /// Every session, newest first. A session whose record cannot be read is listed with its Problem.
    member _.List() : SessionSummary[] =
        if Directory.Exists sessions then
            Directory.GetDirectories sessions
            |> Array.filter (fun f -> not (f.EndsWith SessionFiles.Staging))
            |> Array.map (fun f -> (read f).Summary)
            |> Array.sortByDescending _.Started
        else
            [||]

    /// One session. ArgumentException when there is no session `id`.
    member _.Load(id: string) : SessionRecord =
        let folder = Path.GetFullPath(Path.Combine(sessions, id))

        // The id must name a folder right inside `sessions`, exactly: no path parts, nothing the OS trims away.
        let valid =
            id.IndexOfAny([| '/'; '\\'; ':' |]) < 0
            && Path.GetFileName folder = id
            && Path.GetDirectoryName folder = Path.GetFullPath sessions

        if not valid || not (Directory.Exists folder) then
            raise (ArgumentException $"no session '{id}' in {sessions}")

        read folder

    /// The session folder (steps, traffic log, backups) as one zip file, also while the session runs. Never
    /// overwrites a file; when it fails, it removes its partial zip if it can.
    member this.Export(id: string, zipPath: string) = this.Export(id, zipPath, false)

    /// As Export, but with `replace` a file at `zipPath` is replaced (the user agreed to that), only once the new zip
    /// is complete: it stays as it was when the export fails.
    member this.Export(id: string, zipPath: string, replace: bool) =
        let target = Path.GetFullPath zipPath

        if not replace && File.Exists target then
            raise (IOException $"{zipPath} exists already")

        let dir =
            match Path.GetDirectoryName target with
            | null -> "."
            | d -> d

        let partial =
            Path.Combine(dir, $".{Path.GetFileName target}.{Guid.NewGuid():N}.partial")

        try
            do
                use stream = new FileStream(partial, FileMode.CreateNew)
                this.Export(id, stream)

            File.Move(partial, target, replace)
        with _ ->
            tryDelete partial
            reraise ()

    /// The session folder as a zip written into `target`, which stays open, also while the session runs.
    member this.Export(id: string, target: Stream) =
        let source = (this.Load id).Summary.Folder
        use zip = new ZipArchive(target, ZipArchiveMode.Create, true)

        for file in Directory.GetFiles source |> Array.sort do
            // Shared, so a session that is still running (its traffic log open) can be exported.
            use input =
                new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite ||| FileShare.Delete)

            use output = zip.CreateEntry(Path.GetFileName file).Open()
            input.CopyTo output

    /// Imports the `logs` and `backups` folders an older Gatesmith kept next to `sessions`, once every old file can be
    /// opened (a marker file then says it is done): one session per run, each backup in the run that names or saved
    /// it, and a session of its own for a backup no run claims. Key bytes are masked in the copies; the old files stay
    /// where they are. Returns Nothing while another Gatesmith imports.
    member _.ImportLegacy() : LegacyImport =
        let logs = Path.Combine(root, "logs")
        let backups = Path.Combine(root, "backups")
        let marker = Path.Combine(sessions, SessionFiles.ImportedMarker)

        if File.Exists marker || not (Directory.Exists logs || Directory.Exists backups) then
            LegacyImport.Nothing
        else
            Directory.CreateDirectory sessions |> ignore

            // One import at a time: a Gatesmith importing now holds this file, and this one leaves it to that.
            let held =
                try
                    Ok(
                        new FileStream(
                            Path.Combine(sessions, ".import.lock"),
                            FileMode.OpenOrCreate,
                            FileAccess.ReadWrite,
                            FileShare.None,
                            1,
                            FileOptions.DeleteOnClose
                        )
                    )
                with DiskError e ->
                    // Most likely another Gatesmith importing now; reported rather than hidden, in case it is not.
                    Error $"sessions/.import.lock: {e.Message}"

            match held with
            | Error why ->
                { LegacyImport.Nothing with
                    Skipped = [| why |]
                }
            | Ok held ->
                use _ = held

                if File.Exists marker then
                    LegacyImport.Nothing
                else
                    Legacy.import sessions logs backups marker