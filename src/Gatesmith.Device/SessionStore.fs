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
        Changes: ParamChange[]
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
        /// How the last write ended, if one was sent and its end recorded.
        Outcome: Nullable<WriteOutcome>
        /// A backup was saved or a write sent, and no result or refusal came after it (never for a copied-in
        /// session). In a session that never closed, a write may have gone out.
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

        let ofKind k =
            steps |> Array.filter (fun s -> s.Kind = k)

        {
            Id = Path.GetFileName folder
            Folder = folder
            Started = started
            // The Closed step when there is one: a copied-in backup can carry a later time than the run's end.
            Ended =
                match Array.tryLast (ofKind StepKind.Closed), Array.tryLast steps with
                | Some s, _
                | None, Some s -> s.Time
                | None, None -> started
            Command =
                match Array.tryHead (ofKind StepKind.Opened) with
                | Some s -> s.Text
                | None -> ""
            Readers = ofKind StepKind.ReaderRead |> Array.map _.Reader |> Array.distinct
            Writes = (ofKind StepKind.Sent).Length
            Outcome =
                match Array.tryLast (ofKind StepKind.Result) with
                | Some s -> s.Outcome
                | None -> Nullable()
            WriteInFlight =
                let last (ks: StepKind list) =
                    steps
                    |> Array.tryFindIndexBack (fun s -> List.contains s.Kind ks)
                    |> Option.defaultValue -1

                last [ StepKind.Imported ] < 0
                && last [ StepKind.BackupSaved; StepKind.Sent ] > last [ StepKind.Result; StepKind.Refused ]
            ExitCode =
                match Array.tryLast (ofKind StepKind.Closed) with
                | Some s -> s.ExitCode
                | None -> Nullable()
            Imported = (ofKind StepKind.Imported).Length > 0
            Unreadable = unreadable
            Problem = problem
        }

    /// The reader as the archive names it.
    let readerName (d: DeviceInfo) =
        let name =
            if d.IsKnownModel then
                ModelName.code d.Model
            else
                $"unknown model {d.ModelByte}"

        $"{name}, firmware {d.Firmware}"

/// Records one session's steps in its folder (a line each, appended as they happen) and saves its backups there; the
/// session's traffic log usually goes there too (`TrafficLogPath`). Recording never stops the session: the first
/// failure stops the record, and Failure says why. SaveBackup is the exception: it throws when the backup cannot be
/// saved or the record has stopped (before or while saving it), so no write starts without both.
[<Sealed>]
type SessionRecorder internal (folder: string, time: TimeProvider, initialFailure: exn | null) =
    let gate = obj ()
    let stepsPath = Path.Combine(folder, SessionFiles.Steps)
    let mutable failure = initialFailure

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

    let record (step: SessionStep) =
        let line = Encoding.UTF8.GetBytes(StepJson.write step + "\n")

        lock gate (fun () ->
            if isNull failure then
                try
                    append line 5
                with e when (e :? IOException) || (e :? UnauthorizedAccessException) ->
                    failure <- e)

    let sent (kind: WriteKind) (changes: ParamChange seq) (frame: byte[]) =
        record
            { SessionStep.Of(now (), StepKind.Sent, "") with
                Write = Nullable kind
                Changes = Array.ofSeq changes
                Technical = Hex.format frame
            }

    let result kind outcome (changes: ParamChange list) (status: byte) (after: byte[] | null) (problem: string | null) =
        let readBack =
            match after with
            | null -> "no read-back"
            | a -> $"read back {Hex.format a}"

        record
            { SessionStep.Of(now (), StepKind.Result, (if isNull problem then "" else string problem)) with
                Write = Nullable kind
                Outcome = Nullable outcome
                Changes = Array.ofList changes
                Technical = $"reply {status:X2}; {readBack}"
            }

    /// Awaits the write, then records it as sent and its result. A write that ended unconfirmed is recorded as sent
    /// with an Unconfirmed result, and its exception rethrown; one that stopped before sending (the reader changed,
    /// a failed re-read, a model without that write, a stopped traffic log, cancellation) records nothing here.
    let recordWrite (kind: WriteKind) (changes: ParamChange seq) (frame: byte[]) (write: Task<'T>) (ended: 'T -> unit) =
        task {
            try
                let! r = write
                sent kind changes frame
                ended r
                return r
            with :? DeviceException as e when e.Code = ErrorCode.WriteUnconfirmed ->
                sent kind changes frame

                record
                    { SessionStep.Of(now (), StepKind.Result, e.Message) with
                        Write = Nullable kind
                        Outcome = Nullable WriteOutcome.Unconfirmed
                    }

                ExceptionDispatchInfo.Throw e
                return Unchecked.defaultof<'T>
        }

    member _.Folder = folder

    member _.Id = Path.GetFileName folder

    /// Where the session's traffic log goes, unless the user named another file or wants none.
    member _.TrafficLogPath = Path.Combine(folder, SessionFiles.Traffic)

    /// Why the record stopped (or never started: the folder could not be made), or null while it works.
    member _.Failure = failure

    member internal _.Record(step: SessionStep) = record step

    member _.ReaderRead(r: ReadResult) =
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

        record
            { SessionStep.Of(now (), StepKind.ReaderRead, "") with
                Reader = StepJson.readerName d
                Technical = technical
            }

    /// Saves `b` in the session folder (never over another file), records it and returns its path. Throws when it
    /// cannot be saved (leaving no partial file) or when the record has stopped: the caller then sends nothing.
    member _.SaveBackup(b: Backup) : string =
        match failure with
        | null -> ()
        | f -> raise (IOException($"the session record stopped ({f.Message})", f))

        let stamp =
            b.Created.ToLocalTime().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)

        let path = Path.Combine(folder, $"{stamp}-model{b.Device.ModelByte}.json")
        // CreateNew throws when the file exists; that file is not ours to remove.
        let stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)

        try
            use writer = new StreamWriter(stream)
            writer.Write(Backup.toJson b)
        with _ ->
            stream.Dispose()

            try
                File.Delete path
            with
            | :? IOException
            | :? UnauthorizedAccessException -> ()

            reraise ()

        record
            { SessionStep.Of(now (), StepKind.BackupSaved, "") with
                File = Path.GetFileName path
            }

        // The backup is kept, but a write that starts now would not be recorded.
        match failure with
        | null -> path
        | f -> raise (IOException($"the session record stopped ({f.Message}); the backup was kept: {path}", f))

    /// Awaits a parameter write the caller started and records it: Sent and Result once it returned, Sent and an
    /// Unconfirmed result when it ended unconfirmed (rethrown), nothing when it stopped before sending.
    member _.RecordWriteAsync
        (kind: WriteKind, changes: ParamChange seq, frame: byte[], write: Task<ParamWriteResult>)
        : Task<ParamWriteResult> =
        recordWrite kind changes frame write (fun w ->
            let after =
                match w.After with
                | null -> null
                | a -> a.Raw

            result kind w.Outcome (w.Mismatches @ w.ChangedElsewhere) w.ReplyStatus after w.ReadBackProblem)

    /// As above, for a TLV filter write.
    member _.RecordWriteAsync
        (kind: WriteKind, changes: ParamChange seq, frame: byte[], write: Task<FilterWriteResult>)
        : Task<FilterWriteResult> =
        recordWrite kind changes frame write (fun w ->
            let after =
                match w.After with
                | null -> null
                | a -> a.Raw

            result kind w.Outcome w.Mismatches w.ReplyStatus after w.ReadBackProblem)

    /// As above, for automatic filter setup.
    member _.RecordWriteAsync(frame: byte[], write: Task<AutoSetResult>) : Task<AutoSetResult> =
        recordWrite WriteKind.FilterAutoSet [] frame write (fun a ->
            let after =
                match a.After with
                | null -> null
                | f -> f.Raw

            result WriteKind.FilterAutoSet a.Outcome [] a.ReplyStatus after a.ReadBackProblem)

    member _.Refused(why: string) =
        record (SessionStep.Of(now (), StepKind.Refused, why))

    member _.Closed(exitCode: int, error: string | null) =
        record
            { SessionStep.Of(now (), StepKind.Closed, (if isNull error then "" else string error)) with
                ExitCode = Nullable exitCode
            }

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
        try
            Hex.parse s
        with
        | :? FormatException
        | :? ArgumentException -> [||]

    let private keyReply =
        Regex(@"\b02 [0-9A-F]{2} [0-9A-F]{2} 5E [0-9A-F]{2}((?: (?:[0-9A-F]{2}|\*\*))+)", RegexOptions.CultureInvariant)

    /// Masks the key bytes of any 5E reply in a copied line, as the session log does: earlier builds could log a
    /// late one in the clear. Requests carry no key bytes and are kept as they are.
    let internal maskKeys (line: string) =
        if line.Contains "\"dir\":\"tx\"" then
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
    let internal maskReplies (line: string) =
        if line.Contains "\"dir\":\"tx\"" then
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
        | 0x1Cuy -> WriteKind.Params
        | 0x2Cuy when frame.Length = 7 && frame[4] = 0uy -> WriteKind.FilterAutoSet
        | 0x2Cuy -> WriteKind.Filters
        | _ -> WriteKind.Other

    /// Splits one log file into runs (a meta line starts each) and turns their frames into steps. Every line is kept
    /// in its run's traffic (key bytes masked), also the ones that cannot be read.
    let private runsOf (path: string) =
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
            if line.Contains "\"dir\":\"tx\"" && keyRequest.IsMatch line then
                run.KeysAsked <- true

            run.Lines.Add(if run.KeysAsked then maskReplies line else line)

        for line in File.ReadAllLines path |> Array.map maskKeys do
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
    /// staging name and
    /// renamed when complete, so an interrupted import leaves no half-made session in the archive (List skips
    /// staging folders); the next import removes them and builds those sessions again.
    let import (sessions: string) (logs: string) (backups: string) (marker: string) : LegacyImport =
        for d in Directory.GetDirectories(sessions, "*" + SessionFiles.Staging) do
            try
                Directory.Delete(d, true)
            with e when (e :? IOException) || (e :? UnauthorizedAccessException) ->
                raise (IOException($"an unfinished import in {d} could not be removed ({e.Message})", e))

        let files (dir: string) pattern =
            if Directory.Exists dir then
                Directory.GetFiles(dir, pattern) |> Array.sort
            else
                [||]

        let skipped = ResizeArray<string>()

        let runs =
            files logs "*.jsonl"
            |> Array.collect (fun p ->
                try
                    (runsOf p).ToArray()
                with e when (e :? IOException) || (e :? UnauthorizedAccessException) ->
                    skipped.Add $"logs/{Path.GetFileName p}: {e.Message}"
                    [||])

        // A backup that cannot be parsed is copied with a note; one that cannot be opened stops this import.
        let found =
            files backups "*.json"
            |> Array.choose (fun path ->
                try
                    try
                        Some(path, (Backup.ofJson (File.ReadAllText path)).Created, "")
                    with :? FormatException as e ->
                        Some(path, DateTimeOffset(File.GetLastWriteTime path), $"not readable: {e.Message}")
                with e when (e :? IOException) || (e :? UnauthorizedAccessException) ->
                    skipped.Add $"backups/{Path.GetFileName path}: {e.Message}"
                    None)

        let orphans = ResizeArray<string * DateTimeOffset * string>()

        for path, created, problem in found do
            let name = Path.GetFileName path

            // The run whose log names the backup; otherwise the one running when it was saved.
            let named =
                runs
                |> Array.tryFind (fun r -> r.Notes |> List.exists (fun n -> n.Contains name))

            let during =
                runs
                |> Array.tryFindBack (fun r ->
                    match r.First, r.Last with
                    | Some a, Some b -> created >= a.AddSeconds -1.0 && created <= b.AddSeconds 5.0
                    | _ -> false)

            match Option.orElse during named with
            | Some r ->
                r.Backups.Add path

                r.Steps.Add
                    { SessionStep.Of(created, StepKind.BackupSaved, problem) with
                        File = name
                    }
            | None -> orphans.Add(path, created, problem)

        let write (id: string) (lines: string seq) (steps: SessionStep seq) (copies: string seq) =
            let final = Path.Combine(sessions, id)

            // A folder under its real name is complete: it was moved there only after everything was copied.
            if Directory.Exists final then
                0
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
                1

        // All or nothing: with an old file unreadable, a backup could land in the wrong session or twice.
        if skipped.Count > 0 then
            { LegacyImport.Nothing with
                Skipped = skipped.ToArray()
            }
        else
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

                if write r.Id r.Lines steps r.Backups = 1 then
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

                if write $"{Path.GetFileNameWithoutExtension path}-backup" [] steps [ path ] = 1 then
                    sessionsMade <- sessionsMade + 1
                    backupsCopied <- backupsCopied + 1

            File.WriteAllText(
                marker,
                $"Imported {DateTimeOffset.Now:O} from {logs} and {backups}; the originals were kept.\n"
            )

            {
                Sessions = sessionsMade
                Backups = backupsCopied
                Skipped = skipped.ToArray()
            }

/// One folder per session under `root/sessions`. `root` is Gatesmith's own folder in the platform's per-user data
/// folder (the CLI uses LocalApplicationData/Gatesmith).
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
        let fallback = DateTimeOffset(Directory.GetCreationTime folder)

        try
            let lines = readLines (Path.Combine(folder, SessionFiles.Steps))
            let steps = lines |> Array.choose StepJson.tryRead

            {
                Summary = StepJson.summarize folder steps (lines.Length - steps.Length) "" fallback
                Steps = steps
            }
        with e when (e :? IOException) || (e :? UnauthorizedAccessException) ->
            {
                Summary = StepJson.summarize folder [||] 0 e.Message fallback
                Steps = [||]
            }

    new(root: string) = SessionStore(root, TimeProvider.System)

    member _.Root = root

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
            $"""{time.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-{command}"""

        let folder =
            Seq.initInfinite (fun n -> if n = 0 then name else $"{name}-{n + 1}")
            |> Seq.map (fun id -> Path.Combine(sessions, id))
            |> Seq.find (Directory.Exists >> not)

        let recorder =
            try
                Directory.CreateDirectory folder |> ignore
                SessionRecorder(folder, time, null)
            with e when (e :? IOException) || (e :? UnauthorizedAccessException) ->
                SessionRecorder(folder, time, e)

        recorder.Record
            { SessionStep.Of(time.GetLocalNow(), StepKind.Opened, command) with
                Technical = port
            }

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
    member this.Export(id: string, zipPath: string) =
        let source = (this.Load id).Summary.Folder
        let target = Path.GetFullPath zipPath

        if File.Exists target then
            raise (IOException $"{zipPath} exists already")

        let dir =
            match Path.GetDirectoryName target with
            | null -> "."
            | d -> d

        let partial =
            Path.Combine(dir, $".{Path.GetFileName target}.{Guid.NewGuid():N}.partial")

        try
            do
                use zip = ZipFile.Open(partial, ZipArchiveMode.Create)

                for file in Directory.GetFiles source |> Array.sort do
                    // Shared, so a session that is still running (its traffic log open) can be exported.
                    use input =
                        new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite ||| FileShare.Delete)

                    use output = zip.CreateEntry(Path.GetFileName file).Open()
                    input.CopyTo output

            File.Move(partial, target)
        with _ ->
            try
                File.Delete partial
            with
            | :? IOException
            | :? UnauthorizedAccessException -> ()

            reraise ()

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
                with e when (e :? IOException) || (e :? UnauthorizedAccessException) ->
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