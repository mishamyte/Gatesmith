namespace Gatesmith.Device

open System
open System.Globalization
open System.IO
open System.IO.Compression
open System.Text
open System.Text.Json
open Gatesmith.Protocol

/// What a step of a session records.
type StepKind =
    /// The session started: Text is the command, Technical the port and its USB id.
    | Opened = 0
    /// A reader was read: Reader names it; Technical holds its 28, 2A and 2B data.
    | ReaderRead = 1
    /// A backup was saved: File is its name in the session folder.
    | BackupSaved = 2
    /// A write went out after the confirmation: Text says what, Changes lists the plan, Technical holds the frame.
    | Sent = 3
    /// How the write ended: Outcome; Changes lists fields not as expected; Text says why there is no read-back;
    /// Technical holds the reply status and the read-back.
    | Result = 4
    /// Stopped before anything was sent: Text says why.
    | Refused = 5
    /// The session ended: ExitCode (none on a copied-in log); Text holds the error that ended it, if any.
    | Closed = 6
    /// Imported from an older Gatesmith's logs and backups folders: Text names the files.
    | Imported = 7

/// One step of a session. Empty strings and arrays stand for "none".
type SessionStep =
    {
        Time: DateTimeOffset
        Kind: StepKind
        Text: string
        /// The reader's model and firmware (ReaderRead).
        Reader: string
        Changes: ParamChange[]
        Outcome: Nullable<WriteOutcome>
        ExitCode: Nullable<int>
        /// A file in the session folder (BackupSaved).
        File: string
        /// Raw bytes and status codes: shown only on request.
        Technical: string
    }

    /// A step with only a kind and a text.
    static member Of(time: DateTimeOffset, kind: StepKind, text: string) =
        {
            Time = time
            Kind = kind
            Text = text
            Reader = ""
            Changes = [||]
            Outcome = Nullable()
            ExitCode = Nullable()
            File = ""
            Technical = ""
        }

/// One line of the archive: a session, worked out from its steps.
type SessionSummary =
    {
        /// The folder name: when the session started, and the command.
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
        /// Null when the session never closed (stopped or crashed) or was imported.
        ExitCode: Nullable<int>
        Imported: bool
        /// Lines of the step record that could not be read.
        Unreadable: int
    }

type SessionRecord =
    {
        Summary: SessionSummary
        Steps: SessionStep[]
    }

/// What a legacy import copied.
type LegacyImport = { Sessions: int; Backups: int }

[<RequireQualifiedAccess>]
module SessionFiles =

    [<Literal>]
    let Steps = "steps.jsonl"

    [<Literal>]
    let Traffic = "traffic.jsonl"

    /// Written once the old logs and backups folders were imported.
    [<Literal>]
    let ImportedMarker = "imported-legacy.txt"

module internal StepJson =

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

    let private outcomes =
        [|
            "verified"
            "not-verified"
            "refused"
            "refused-but-changed"
            "unconfirmed"
        |]

    let write (s: SessionStep) : string =
        use ms = new MemoryStream()

        do
            use w = new Utf8JsonWriter(ms)

            let text (n: string) (v: string) =
                if v <> "" then
                    w.WriteString(n, v)

            w.WriteStartObject()
            w.WriteString("t", s.Time.ToString("O", CultureInfo.InvariantCulture))
            w.WriteString("kind", kinds[int s.Kind])
            text "text" s.Text
            text "reader" s.Reader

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
                w.WriteString("outcome", outcomes[int s.Outcome.Value])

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

            let kind = Array.IndexOf(kinds, text r "kind")
            let outcome = Array.IndexOf(outcomes, text r "outcome")

            match DateTimeOffset.TryParse(text r "t", CultureInfo.InvariantCulture, DateTimeStyles.None) with
            | true, time when kind >= 0 ->
                Some
                    {
                        Time = time
                        Kind = enum<StepKind> kind
                        Text = text r "text"
                        Reader = text r "reader"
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

    let summarize (folder: string) (steps: SessionStep[]) (unreadable: int) (fallback: DateTimeOffset) =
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
            ExitCode =
                match Array.tryLast (ofKind StepKind.Closed) with
                | Some s -> s.ExitCode
                | None -> Nullable()
            Imported = (ofKind StepKind.Imported).Length > 0
            Unreadable = unreadable
        }

/// Records one session in its folder: the steps (a line each, appended as they happen), the traffic log and the
/// backups. Recording never stops the session: the first failure stops the record, and Failure says why.
[<Sealed>]
type SessionRecorder internal (folder: string, time: TimeProvider) =
    let gate = obj ()
    let stepsPath = Path.Combine(folder, SessionFiles.Steps)
    let mutable failure: exn | null = null

    let now () = time.GetLocalNow()

    let record (step: SessionStep) =
        let line = StepJson.write step + "\n"

        lock gate (fun () ->
            if isNull failure then
                try
                    File.AppendAllText(stepsPath, line)
                with e when (e :? IOException) || (e :? UnauthorizedAccessException) ->
                    failure <- e)

    let result outcome (changes: ParamChange list) (status: byte) (after: byte[] | null) (problem: string | null) =
        let readBack =
            match after with
            | null -> "no read-back"
            | a -> $"read back {Hex.format a}"

        record
            { SessionStep.Of(now (), StepKind.Result, (if isNull problem then "" else string problem)) with
                Outcome = Nullable outcome
                Changes = Array.ofList changes
                Technical = $"reply {status:X2}; {readBack}"
            }

    member _.Folder = folder

    member _.Id = Path.GetFileName folder

    /// Where the session's traffic log goes, unless the user named another file.
    member _.TrafficLogPath = Path.Combine(folder, SessionFiles.Traffic)

    /// Why the record stopped, or null while it works.
    member _.Failure = failure

    member _.Record(step: SessionStep) = record step

    member _.ReaderRead(r: ReadResult) =
        let d = r.Device

        let name =
            if d.IsKnownModel then
                ModelName.code d.Model
            else
                $"unknown model {d.ModelByte:X2}"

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
                Reader = $"{name}, firmware {d.Firmware}"
                Technical = technical
            }

    /// Saves `b` in the session folder (never over another file), records it and returns its path. Throws when it
    /// cannot be saved: the caller then sends nothing.
    member _.SaveBackup(b: Backup) : string =
        let stamp =
            b.Created.ToLocalTime().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)

        let path = Path.Combine(folder, $"{stamp}-model{b.Device.ModelByte}.json")

        do
            use stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write)
            use writer = new StreamWriter(stream)
            writer.Write(Backup.toJson b)

        record
            { SessionStep.Of(now (), StepKind.BackupSaved, "") with
                File = Path.GetFileName path
            }

        path

    /// A write is about to go out: `what` it changes, the planned `changes` and the `frame`.
    member _.Sent(what: string, changes: ParamChange seq, frame: byte[]) =
        record
            { SessionStep.Of(now (), StepKind.Sent, what) with
                Changes = Array.ofSeq changes
                Technical = Hex.format frame
            }

    member _.Result(w: ParamWriteResult) =
        let after =
            match w.After with
            | null -> null
            | a -> a.Raw

        result w.Outcome (w.Mismatches @ w.ChangedElsewhere) w.ReplyStatus after w.ReadBackProblem

    member _.Result(w: FilterWriteResult) =
        let after =
            match w.After with
            | null -> null
            | a -> a.Raw

        result w.Outcome w.Mismatches w.ReplyStatus after w.ReadBackProblem

    member _.Result(a: AutoSetResult) =
        let after =
            match a.After with
            | null -> null
            | f -> f.Raw

        result a.Outcome [] a.ReplyStatus after a.ReadBackProblem

    /// A write went out with no confirmed reply.
    member _.Unconfirmed(message: string) =
        record
            { SessionStep.Of(now (), StepKind.Result, message) with
                Outcome = Nullable WriteOutcome.Unconfirmed
            }

    member _.Refused(why: string) =
        record (SessionStep.Of(now (), StepKind.Refused, why))

    member _.Closed(exitCode: int, error: string | null) =
        record
            { SessionStep.Of(now (), StepKind.Closed, (if isNull error then "" else string error)) with
                ExitCode = Nullable exitCode
            }

/// Copies what an older Gatesmith kept in `logs` (one file per run) and `backups` into session folders.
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
            mutable Notes: string list
        }

    let private str (e: JsonElement) (n: string) =
        match e.TryGetProperty n with
        | true, v when v.ValueKind = JsonValueKind.String -> v.GetString() |> string
        | _ -> ""

    let private sentWhat (frame: byte[]) =
        match frame[3] with
        | 0x1Cuy -> "parameters"
        | 0x2Cuy when frame.Length = 7 && frame[4] = 0uy -> "automatic filter setup"
        | 0x2Cuy -> "filters"
        | 0x1Fuy -> "Z-2 parameters"
        | 0x1Euy -> "restart"
        | _ -> "firmware mode"

    /// Splits one log file into runs (a meta line starts each) and turns their frames into steps.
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
                    Notes = []
                }

        for line in File.ReadAllLines path do
            if line.Trim() <> "" then
                try
                    use doc = JsonDocument.Parse line
                    let e = doc.RootElement

                    match e.TryGetProperty "meta" with
                    | true, m -> start (Some m)
                    | _ ->
                        if runs.Count = 0 then
                            start None

                    let run = runs[runs.Count - 1]
                    run.Lines.Add line

                    match DateTimeOffset.TryParse(str e "t", CultureInfo.InvariantCulture, DateTimeStyles.None) with
                    | true, t ->
                        if run.First.IsNone then
                            run.First <- Some t

                        run.Last <- Some t

                        let bytes =
                            try
                                Hex.parse (str e "hex")
                            with :? FormatException ->
                                [||]

                        match str e "dir" with
                        | "tx" when bytes.Length >= 7 ->
                            match Requests.riskOf bytes[3] with
                            | Risk.ConfigWrite
                            | Risk.Disruptive ->
                                run.Steps.Add
                                    { SessionStep.Of(t, StepKind.Sent, sentWhat bytes) with
                                        Technical = Hex.format bytes
                                    }
                            | _ -> ()
                        | "rx" when bytes.Length >= 7 && bytes[3] = Command.Version && not run.ReaderSeen ->
                            match DeviceInfo.tryDecode bytes[5 .. bytes.Length - 3] with
                            | Some d when bytes[4] = Status.Ok ->
                                run.ReaderSeen <- true

                                let name =
                                    if d.IsKnownModel then
                                        ModelName.code d.Model
                                    else
                                        $"unknown model {d.ModelByte:X2}"

                                run.Steps.Add
                                    { SessionStep.Of(t, StepKind.ReaderRead, "") with
                                        Reader = $"{name}, firmware {d.Firmware}"
                                        Technical = $"28 {Hex.format d.Raw}"
                                    }
                            | _ -> ()
                        | "note" -> run.Notes <- str e "note" :: run.Notes
                        | _ -> ()
                    | _ -> ()
                with :? JsonException ->
                    if runs.Count > 0 then
                        runs[runs.Count - 1].Lines.Add line

        runs

    /// Copies the old folders into session folders, then writes `marker`. The old files stay where they are.
    let import (sessions: string) (logs: string) (backups: string) (marker: string) : LegacyImport =
        let files (dir: string) pattern =
            if Directory.Exists dir then
                Directory.GetFiles(dir, pattern) |> Array.sort
            else
                [||]

        let runs = files logs "*.jsonl" |> Array.collect (fun p -> (runsOf p).ToArray())
        let orphans = ResizeArray<string * DateTimeOffset>()

        for path in files backups "*.json" do
            let name = Path.GetFileName path

            let created =
                try
                    (Backup.ofJson (File.ReadAllText path)).Created
                with :? FormatException ->
                    DateTimeOffset(File.GetLastWriteTime path)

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
                    { SessionStep.Of(created, StepKind.BackupSaved, "") with
                        File = name
                    }
            | None -> orphans.Add(path, created)

        let write (id: string) (lines: string seq) (steps: SessionStep seq) (copies: string seq) =
            let folder = Path.Combine(sessions, id)

            // A folder that exists already came from an earlier, interrupted import.
            if Directory.Exists folder then
                0
            else
                Directory.CreateDirectory folder |> ignore

                if not (Seq.isEmpty lines) then
                    File.WriteAllLines(Path.Combine(folder, SessionFiles.Traffic), lines)

                let ordered = steps |> Seq.sortBy _.Time |> Seq.map StepJson.write
                File.WriteAllLines(Path.Combine(folder, SessionFiles.Steps), ordered)

                for c in copies do
                    File.Copy(c, Path.Combine(folder, Path.GetFileName c))

                1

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

        for path, created in orphans do
            let name = Path.GetFileName path

            let steps =
                [
                    SessionStep.Of(created, StepKind.Imported, $"backups/{name}")
                    { SessionStep.Of(created, StepKind.BackupSaved, "") with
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
        }

/// One folder per session under `root/sessions`. `root` is the platform's per-user data folder.
[<Sealed>]
type SessionStore(root: string, time: TimeProvider) =
    let sessions = Path.Combine(root, "sessions")

    let read (folder: string) =
        let path = Path.Combine(folder, SessionFiles.Steps)

        let lines =
            if File.Exists path then
                File.ReadAllLines path |> Array.filter (fun l -> l.Trim() <> "")
            else
                [||]

        let steps = lines |> Array.choose StepJson.tryRead
        let fallback = DateTimeOffset(Directory.GetCreationTime folder)

        {
            Summary = StepJson.summarize folder steps (lines.Length - steps.Length) fallback
            Steps = steps
        }

    new(root: string) = SessionStore(root, TimeProvider.System)

    member _.Root = root

    /// The folder that holds one folder per session.
    member _.Folder = sessions

    /// Creates the folder of a new session and records that it opened.
    member _.Start(command: string, port: string) : SessionRecorder =
        let name =
            $"""{time.GetLocalNow().ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}-{command}"""

        let folder =
            Seq.initInfinite (fun n -> if n = 0 then name else $"{name}-{n + 1}")
            |> Seq.map (fun id -> Path.Combine(sessions, id))
            |> Seq.find (Directory.Exists >> not)

        Directory.CreateDirectory folder |> ignore
        let recorder = SessionRecorder(folder, time)

        recorder.Record
            { SessionStep.Of(time.GetLocalNow(), StepKind.Opened, command) with
                Technical = port
            }

        recorder

    /// Every session, newest first.
    member _.List() : SessionSummary[] =
        if Directory.Exists sessions then
            Directory.GetDirectories sessions
            |> Array.map (fun f -> (read f).Summary)
            |> Array.sortByDescending _.Started
        else
            [||]

    /// One session. ArgumentException when there is no session `id`.
    member _.Load(id: string) : SessionRecord =
        let folder = Path.Combine(sessions, id)

        let valid =
            id <> "" && id <> "." && id <> ".." && id.IndexOfAny([| '/'; '\\'; ':' |]) < 0

        if not valid || not (Directory.Exists folder) then
            raise (ArgumentException $"no session '{id}' (see 'gatesmith archive')")

        read folder

    /// The session folder (steps, traffic log, backups) as one zip file. Never overwrites a file.
    member this.Export(id: string, zipPath: string) =
        ZipFile.CreateFromDirectory((this.Load id).Summary.Folder, zipPath)

    /// Imports the `logs` and `backups` folders an older Gatesmith kept next to `sessions`, once: one session per
    /// run, each backup in the run that saved it. The old files stay where they are.
    member _.ImportLegacy() : LegacyImport =
        let logs = Path.Combine(root, "logs")
        let backups = Path.Combine(root, "backups")
        let marker = Path.Combine(sessions, SessionFiles.ImportedMarker)

        if File.Exists marker || not (Directory.Exists logs || Directory.Exists backups) then
            { Sessions = 0; Backups = 0 }
        else
            Directory.CreateDirectory sessions |> ignore
            Legacy.import sessions logs backups marker