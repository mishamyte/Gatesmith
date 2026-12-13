/// Session store: one folder per session, the steps it records, the archive's summary, and the one-time import of
/// the logs and backups folders an older Gatesmith kept.
module Gatesmith.Device.Tests.SessionStoreTests

open System
open System.IO
open System.IO.Compression
open System.Text.Json
open System.Threading.Tasks
open Microsoft.Extensions.Time.Testing
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink
open Gatesmith.Device.Tests.WriteTests

let private start = DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero)

/// A fresh data folder, deleted afterwards.
let private withRoot (f: string -> unit) =
    let root = Path.Combine(Path.GetTempPath(), $"gatesmith-store-{Guid.NewGuid():N}")
    Directory.CreateDirectory root |> ignore

    try
        f root
    finally
        Directory.Delete(root, true)

/// A Matrix-II read in protected mode that refused its filters (2B), as one can be.
let private matrix2Read: ReadResult =
    {
        Device = Matrix2.info
        Capabilities = Capabilities.ofDevice Matrix2.info
        ParamsRead = BlockRead.Read
        ParamsStatus = Nullable 0x55uy
        Params = Matrix2.block
        FiltersRead = BlockRead.Refused
        FiltersStatus = Nullable 0x02uy
        Filters = null
    }

/// A Matrix-II backup made at `at`.
let private backupAt (at: DateTimeOffset) =
    Backup.create Matrix2.info Matrix2.block null "t" at

let private kinds (r: SessionRecord) =
    r.Steps |> Array.map _.Kind |> List.ofArray

let private frame = hex "02 0B 09 1C 00 00 00 32 00"

let private change: ParamChange =
    {
        Field = ParamField.OpenTime
        Before = Nullable 100
        After = Nullable 3000
    }

let private written (after: ParamBlock | null) : ParamWriteResult =
    {
        Frame = frame
        ReplyStatus = Status.Ok
        ReplyFrameType = 0x0Buy
        Before = Matrix2.block
        Expected = Matrix2.block
        After = after
        Mismatches = [||]
        ChangedElsewhere = [||]
        ReadBackProblem = null
    }

/// The code of the DeviceException a write ended with, or None when it returned.
let private endedWith (write: Task<ParamWriteResult>) =
    try
        write.GetAwaiter().GetResult() |> ignore
        None
    with :? DeviceException as e ->
        Some e.Code

[<Fact>]
let ``a session records its steps in order, and the archive sums them up`` () =
    withRoot (fun root ->
        let time = FakeTimeProvider start
        let store = SessionStore(root, time)
        let s = store.Start("write", "COM11 0403:1237")
        s.ReaderRead matrix2Read
        let backup = s.SaveBackup(backupAt start)
        time.Advance(TimeSpan.FromSeconds 2.0)

        let w =
            s.RecordWriteAsync(WriteKind.Params, [ change ], frame, Task.FromResult(written Matrix2.block)).Result

        s.Closed(0, null)

        let record = store.Load s.Id
        let sum = record.Summary
        let sent = record.Steps[3]
        let result = record.Steps[4]

        test
            <@
                kinds record =
                    [
                        StepKind.Opened
                        StepKind.ReaderRead
                        StepKind.BackupSaved
                        StepKind.Sent
                        StepKind.Result
                        StepKind.Closed
                    ]
            @>

        test <@ File.Exists backup && Path.GetDirectoryName backup = s.Folder @>

        test
            <@
                w.Verified
                && sent.Changes = [| StepChange.Of change |]
                && sent.Technical = "02 0B 09 1C 00 00 00 32 00"
            @>

        test
            <@
                sent.Write = Nullable WriteKind.Params
                && result.Write = Nullable WriteKind.Params
            @>

        test
            <@
                result.Changes = [||]
                && result.Technical = $"reply 55; read back {Hex.format Matrix2.block.Raw}"
            @>

        test
            <@
                sum.Command = "write"
                && sum.Readers = [| $"MatrixII_MFI, firmware {Matrix2.info.Firmware}" |]
            @>

        test
            <@
                sum.Writes = 1
                && sum.LastWrite = Nullable WriteKind.Params
                && sum.Outcome = Nullable WriteOutcome.Verified
                && sum.ExitCode = Nullable 0
            @>

        test
            <@
                sum.Ended - sum.Started = TimeSpan.FromSeconds 2.0
                && not sum.Imported
                && sum.Unreadable = 0
            @>

        test <@ store.List() |> Array.map _.Id = [| s.Id |] @>)

[<Fact>]
let ``a write that ended unconfirmed is recorded as sent, and its error passes on`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("write", "COM11")

        let failed =
            Task.FromException<ParamWriteResult>(DeviceException(ErrorCode.WriteUnconfirmed, "no reply to 1C"))

        let code =
            endedWith (s.RecordWriteAsync(WriteKind.Restore, [ change ], frame, failed))

        let record = store.Load s.Id
        let result = record.Steps[2]
        test <@ code = Some ErrorCode.WriteUnconfirmed @>
        test <@ kinds record = [ StepKind.Opened; StepKind.Sent; StepKind.Result ] @>

        test
            <@
                result.Outcome = Nullable WriteOutcome.Unconfirmed
                && result.Text = "no reply to 1C"
            @>

        test <@ result.Write = Nullable WriteKind.Restore && record.Summary.Writes = 1 @>)

[<Fact>]
let ``a write that stopped before sending records nothing, and its error passes on`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("write", "COM11")

        let stopped =
            Task.FromException<ParamWriteResult>(DeviceException(ErrorCode.ReaderChanged, "changed"))

        let code =
            endedWith (s.RecordWriteAsync(WriteKind.Params, [ change ], frame, stopped))

        let record = store.Load s.Id
        test <@ code = Some ErrorCode.ReaderChanged && kinds record = [ StepKind.Opened ] @>)

[<Fact>]
let ``every step kind, write kind and outcome reads back as written`` () =
    let steps =
        [
            for k in Enum.GetValues<StepKind>() -> SessionStep.Of(start, k, "t")
            for w in Enum.GetValues<WriteKind>() ->
                { SessionStep.Of(start, StepKind.Sent, "") with
                    Write = Nullable w
                }
            for o in Enum.GetValues<WriteOutcome>() ->
                { SessionStep.Of(start, StepKind.Result, "") with
                    Outcome = Nullable o
                }
        ]

    let back = steps |> List.map (StepJson.write >> StepJson.tryRead)
    test <@ back = List.map Some steps @>

[<Fact>]
let ``a step is written as this exact line`` () =
    let step =
        { SessionStep.Of(start, StepKind.Result, "no read-back") with
            Write = Nullable WriteKind.FiltersRestore
            Changes = [| StepChange.Of change |]
            Outcome = Nullable WriteOutcome.RefusedUnchecked
            ExitCode = Nullable 3
            File = "b.json"
            Technical = "reply 00"
        }

    let line = StepJson.write step

    test
        <@
            line =
                "{\"t\":\"2026-12-10T12:00:00.0000000\\u002B00:00\",\"kind\":\"result\",\"text\":\"no read-back\","
                + "\"write\":\"filters-restore\",\"changes\":[{\"field\":\"Open time\",\"before\":\"100 ms\","
                + "\"after\":\"3000 ms\"}],\"outcome\":\"refused-unchecked\",\"exit\":3,\"file\":\"b.json\","
                + "\"technical\":\"reply 00\"}"
        @>

[<Fact>]
let ``a command name that is not a plain word cannot name a session`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)

        for command in [ ""; "../x"; "a b"; "read." ] do
            raises<ArgumentException> <@ store.Start(command, "COM11") @>)

[<Fact>]
let ``a session whose folder cannot be made still runs, records nothing and cannot save a backup`` () =
    withRoot (fun root ->
        File.WriteAllText(Path.Combine(root, "sessions"), "a file where the folder goes")
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("read", "COM11")
        s.Closed(0, null)
        let failure = s.Failure
        test <@ not (isNull failure) @>
        raises<IOException> <@ s.SaveBackup(backupAt start) @>)

/// A recorder in a folder no path can name (it holds a NUL): it starts working, and its first step fails by
/// ArgumentException, not a disk's failure.
let private unmakeableAt (time: TimeProvider) =
    SessionRecorder("no\000folder", time, null)

let private unmakeable () = unmakeableAt (FakeTimeProvider start)

[<Fact>]
let ``a step that fails for any reason, not only the disk, stops the record instead of throwing`` () =
    let s = unmakeable ()
    s.Refused "nothing sent"
    s.Closed(0, null)
    let failure = s.Failure
    test <@ failure :? ArgumentException @>
    raises<IOException> <@ s.SaveBackup(backupAt start) @>

/// A filter write the reader refused (reply 00), with no read-back: RefusedUnchecked.
let private filtersWritten: FilterWriteResult =
    let block = FilterBlock(Array.init 32 byte)

    {
        Frame = frame
        ReplyStatus = 0x00uy
        Before = block
        Expected = block.Decode FilterLayout.Standard
        After = null
        Mismatches = [||]
        ReadBackProblem = "no reply"
    }

/// A change with no caption: making a step that holds it throws.
let private unnamed: FilterChange =
    {
        Field = enum<FilterField> 99
        Before = false
        After = true
    }

/// A filter write recorded in a new session of `root`, with `changes`, that ended with `write`; then the session's
/// end. Returns why the record stopped, what the write gave and the kinds of the steps kept.
let private recordFilters root (changes: FilterChange list) (write: Task<FilterWriteResult>) =
    let store = SessionStore(root, FakeTimeProvider start)
    let s = store.Start("filters", "COM11")

    let r =
        try
            Ok(s.RecordWriteAsync(WriteKind.Filters, changes, frame, write).GetAwaiter().GetResult())
        with e ->
            Error e

    s.Closed(0, null)
    s.Failure, r, kinds (store.Load s.Id)

[<Fact>]
let ``a step that cannot be made stops the record for good, and the write's result still comes back`` () =
    withRoot (fun root ->
        let failure, r, kept =
            recordFilters root [ unnamed ] (Task.FromResult filtersWritten)
        // Closed comes after on a disk that works: the record stays stopped.
        test
            <@
                r = Ok filtersWritten
                && failure :? ArgumentException
                && kept = [ StepKind.Opened ]
            @>)

[<Fact>]
let ``a result step that cannot be made stops the record after Sent, and the write's result still comes back`` () =
    withRoot (fun root ->
        let mismatched =
            { filtersWritten with
                Mismatches = [| unnamed |]
            }

        let failure, r, kept = recordFilters root [] (Task.FromResult mismatched)
        test <@ r = Ok mismatched && failure :? ArgumentException @>
        test <@ kept = [ StepKind.Opened; StepKind.Sent ] @>)

[<Fact>]
let ``a step that cannot be made does not replace a write that ended unconfirmed`` () =
    withRoot (fun root ->
        let e = DeviceException(ErrorCode.WriteUnconfirmed, "no reply to the write")

        let failure, r, kept =
            recordFilters root [ unnamed ] (Task.FromException<FilterWriteResult> e)

        test
            <@
                r = Error(e :> exn)
                && failure :? ArgumentException
                && kept = [ StepKind.Opened ]
            @>)

[<Fact>]
let ``the traffic log gets why the record stopped, whole, as it stops`` () =
    let time = FakeTimeProvider start
    let s = unmakeableAt time
    let traffic = MemoryTrafficLog()
    let log: ITrafficLog = RecordedTrafficLog(traffic, s)

    let line =
        {
            Time = start
            Direction = TrafficDirection.Tx
            Command = 0x28uy
            Hex = "28"
            Note = ""
        }

    log.Write line
    time.Advance(TimeSpan.FromSeconds 1.0)
    s.Refused "nothing sent"
    // Nothing was logged since: a session that ends here keeps why all the same.
    let atStop = traffic.Entries |> Array.map (fun e -> e.Direction, e.Time)
    s.Closed(0, null)
    log.Write line

    let directions = traffic.Entries |> Array.map _.Direction

    let stopped =
        [| TrafficDirection.Tx, start; TrafficDirection.Note, start.AddSeconds 1.0 |]

    let noted =
        notedWhole traffic "the session record stopped" "System.ArgumentException"

    test
        <@
            atStop = stopped
            && directions = [| TrafficDirection.Tx; TrafficDirection.Note; TrafficDirection.Tx |]
            && noted
        @>

[<Fact>]
let ``a record that stopped before its traffic log was given is noted at once, and its failure comes first`` () =
    let s = unmakeable ()
    s.Refused "nothing sent"
    let traffic = MemoryTrafficLog()
    let log: ITrafficLog = RecordedTrafficLog(traffic, s)

    let both: ITrafficLog =
        RecordedTrafficLog(FailedTrafficLog(IOException "disk full"), s)

    let noted =
        notedWhole traffic "the session record stopped" "System.ArgumentException"

    let first = both.Failure
    test <@ noted && traffic.Entries.Length = 1 && first :? ArgumentException @>

/// A traffic log with a bug: every line it is given throws.
let private throwing () =
    ScriptedLog(fun _ _ -> invalidOp "a bug in the log")

[<Fact>]
let ``a traffic log that throws at the note makes no step throw, and writes stay refused`` () =
    let s = unmakeable ()
    let log: ITrafficLog = RecordedTrafficLog(throwing (), s)

    let r =
        s.RecordWriteAsync(WriteKind.Filters, [], frame, Task.FromResult filtersWritten).GetAwaiter().GetResult()

    // Told at once, as the record stopped already.
    let late: ITrafficLog = RecordedTrafficLog(throwing (), s)
    let failure, lateFailure = log.Failure, late.Failure

    test
        <@
            r = filtersWritten
            && failure :? ArgumentException
            && lateFailure :? ArgumentException
        @>

[<Fact>]
let ``a traffic log that throws at the note does not replace a write that ended unconfirmed`` () =
    let s = unmakeable ()
    RecordedTrafficLog(throwing (), s) |> ignore
    let e = DeviceException(ErrorCode.WriteUnconfirmed, "no reply to the write")

    let r =
        try
            Ok(
                s
                    .RecordWriteAsync(WriteKind.Filters, [], frame, Task.FromException<FilterWriteResult> e)
                    .GetAwaiter()
                    .GetResult()
            )
        with x ->
            Error x

    test <@ r = Error(e :> exn) @>

[<Fact>]
let ``the archive reads a session while it is recorded, and lists one it cannot read with why`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let live = store.Start("read", "COM11")
        let liveSteps = Path.Combine(live.Folder, SessionFiles.Steps)

        do
            // The archive reading the record while the session appends to it.
            use _reading =
                new FileStream(liveSteps, FileMode.Open, FileAccess.Read, FileShare.ReadWrite ||| FileShare.Delete)

            live.Refused "while it was read"

            // The session appending while the archive reads.
            use _appending =
                new FileStream(liveSteps, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)

            test <@ kinds (store.Load live.Id) = [ StepKind.Opened; StepKind.Refused ] @>

        let liveFailure = live.Failure
        test <@ isNull liveFailure @>

        let locked = store.Start("keys", "COM11")

        use _held =
            new FileStream(
                Path.Combine(locked.Folder, SessionFiles.Steps),
                FileMode.Open,
                FileAccess.ReadWrite,
                FileShare.None
            )

        let listed =
            store.List() |> Array.map (fun x -> x.Id, x.Problem <> "") |> Array.sort

        test <@ listed = Array.sort [| live.Id, false; locked.Id, true |] @>)

[<Fact>]
let ``an export that fails leaves no zip behind`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("read", "COM11")
        let out = Directory.CreateDirectory(Path.Combine(root, "out")).FullName

        use _held =
            new FileStream(Path.Combine(s.Folder, "held.bin"), FileMode.Create, FileAccess.Write, FileShare.None)

        raises<IOException> <@ store.Export(s.Id, Path.Combine(out, "s.zip")) @>
        test <@ Directory.GetFiles out = [||] @>)

[<Fact>]
let ``two sessions started in the same millisecond get their own folders`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let a = store.Start("read", "COM11")
        let b = store.Start("read", "COM11")
        test <@ a.Folder <> b.Folder && b.Id = a.Id + "-2" @>)

[<Fact>]
let ``lines of the record that cannot be read are skipped and counted`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("read", "COM11")
        s.Closed(0, null)

        File.AppendAllLines(
            Path.Combine(s.Folder, SessionFiles.Steps),
            [
                "{\"t\":"
                "not json"
                "{\"t\":\"2026-12-10T12:00:00Z\",\"kind\":\"from-the-future\"}"
            ]
        )

        let record = store.Load s.Id

        test
            <@
                kinds record = [ StepKind.Opened; StepKind.Closed ]
                && record.Summary.Unreadable = 3
            @>)

[<Fact>]
let ``a session id with path parts, or one that does not exist, is refused`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        store.Start("read", "COM11") |> ignore

        for id in [ ".."; "../x"; "a\\b"; "C:"; ""; "missing"; "..."; ". "; " .." ] do
            raises<ArgumentException> <@ store.Load id @>)

[<Fact>]
let ``a record that cannot be written stops quietly and says why`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("read", "COM11")
        let steps = Path.Combine(s.Folder, SessionFiles.Steps)
        File.Delete steps
        Directory.CreateDirectory steps |> ignore
        s.Refused "first"
        s.Refused "second"
        let failure = s.Failure
        test <@ not (isNull failure) @>
        // Once the record stopped, no backup is saved, so no write can go out unrecorded.
        raises<IOException> <@ s.SaveBackup(backupAt start) @>
        test <@ Directory.GetFiles(s.Folder, "*.json") = [||] @>)

[<Fact>]
let ``a backup never overwrites a file: a second one in the same millisecond gets its own name`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("write", "COM11")
        let b = backupAt start
        let first = s.SaveBackup b
        let before = File.ReadAllText first
        let second = s.SaveBackup b

        let saved =
            (store.Load s.Id).Steps
            |> Array.filter (fun x -> x.Kind = StepKind.BackupSaved)
            |> Array.map _.File

        test <@ second = first.Replace(".json", "-2.json") && File.ReadAllText first = before @>
        test <@ saved = [| Path.GetFileName first; Path.GetFileName second |] @>)

[<Fact>]
let ``a session exports as one zip file, never over an existing one`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("read", "COM11")
        s.Closed(0, null)
        let zip = Path.Combine(root, "out.zip")
        store.Export(s.Id, zip)

        let names =
            using (ZipFile.OpenRead zip) (fun z -> z.Entries |> Seq.map _.FullName |> List.ofSeq)

        test <@ names = [ SessionFiles.Steps ] @>
        raises<IOException> <@ store.Export(s.Id, zip) @>)

[<Fact>]
let ``an export asked to replace a file does so only once its zip is complete`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("read", "COM11")
        s.Closed(0, null)
        let zip = Path.Combine(root, "out.zip")
        File.WriteAllText(zip, "not a zip")

        // A file in use cannot be replaced (Windows says access is denied).
        let failed =
            use _locked = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.None)

            try
                store.Export(s.Id, zip, true)
                false
            with
            | :? IOException
            | :? UnauthorizedAccessException -> true

        test <@ failed @>

        let kept = File.ReadAllText zip
        store.Export(s.Id, zip, true)

        let names =
            using (ZipFile.OpenRead zip) (fun z -> z.Entries |> Seq.map _.FullName |> List.ofSeq)

        test <@ kept = "not a zip" && names = [ SessionFiles.Steps ] @>
        test <@ Directory.GetFiles(root) = [| zip |] @>)

[<Fact>]
let ``a backup whose step cannot be recorded is kept, but no write may start`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("write", "COM11")

        let saved =
            // Another program holds the record: appends fail after their retries.
            use _held =
                new FileStream(
                    Path.Combine(s.Folder, SessionFiles.Steps),
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read
                )

            try
                s.SaveBackup(backupAt start) |> Ok
            with :? IOException as e ->
                Error e.Message

        let failure = s.Failure
        let kept = Directory.GetFiles(s.Folder, "*.json")
        test <@ not (isNull failure) && kept.Length = 1 @>

        let why = ErrorText.short (nonNull failure)
        let expected = $"the session record stopped ({why}); the backup was kept: {kept[0]}"

        test <@ saved = Error expected @>)

[<Fact>]
let ``a session still running can be exported`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("read", "COM11")
        // Held open for writing, as the traffic log of a running session is.
        use _log =
            new FileStream(s.TrafficLogPath, FileMode.Append, FileAccess.Write, FileShare.Read)

        let zip = Path.Combine(root, "live.zip")
        store.Export(s.Id, zip)

        let names =
            using (ZipFile.OpenRead zip) (fun z -> z.Entries |> Seq.map _.FullName |> List.ofSeq)

        test <@ names = [ SessionFiles.Steps; SessionFiles.Traffic ] @>)

[<Fact>]
let ``a session that ends after its backup, with no result, shows a write in flight`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("write", "COM11")
        s.SaveBackup(backupAt start) |> ignore
        let flying = (store.Load s.Id).Summary.WriteInFlight

        s.RecordWriteAsync(WriteKind.Params, [ change ], frame, Task.FromResult(written Matrix2.block)).Result
        |> ignore

        let landed = (store.Load s.Id).Summary.WriteInFlight
        test <@ flying && not landed @>)

[<Fact>]
let ``a session that closes after its backup, as when the user declines, has no write in flight`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("write", "COM11")
        s.SaveBackup(backupAt start) |> ignore
        s.Closed(130, null)
        test <@ not (store.Load s.Id).Summary.WriteInFlight @>)

[<Fact>]
let ``a parameter write that is not verified records the fields that differ`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("write", "COM11")

        let elsewhere: ParamChange =
            {
                Field = ParamField.Mode
                Before = Nullable 1
                After = Nullable 0
            }

        let w =
            { written Matrix2.block with
                Mismatches = [| change |]
                ChangedElsewhere = [| elsewhere |]
            }

        s.RecordWriteAsync(WriteKind.Params, [ change ], frame, Task.FromResult w).Result
        |> ignore

        let result = (store.Load s.Id).Steps |> Array.last
        test <@ result.Outcome = Nullable WriteOutcome.NotVerified @>
        test <@ result.Changes = [| StepChange.Of change; StepChange.Of elsewhere |] @>)

[<Fact>]
let ``filter writes and automatic setup are recorded with their own kinds`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("filters", "COM11")
        let block = filtersWritten.Before

        let applied: AutoSetResult =
            {
                Frame = hex "02 0B 07 2C 00 00 00"
                ReplyStatus = Status.Ok
                Before = block
                After = block
                ReadBackProblem = null
            }

        s.RecordWriteAsync(WriteKind.FiltersRestore, [], frame, Task.FromResult filtersWritten).Result
        |> ignore

        s.RecordWriteAsync(applied.Frame, Task.FromResult applied).Result |> ignore

        let results =
            (store.Load s.Id).Steps
            |> Array.filter (fun x -> x.Kind = StepKind.Result)
            |> Array.map (fun x -> x.Write, x.Outcome, x.Text, x.Technical)

        test
            <@
                results =
                    [|
                        Nullable WriteKind.FiltersRestore,
                        Nullable WriteOutcome.RefusedUnchecked,
                        "no reply",
                        "reply 00; no read-back"
                        Nullable WriteKind.FilterAutoSet,
                        Nullable WriteOutcome.Applied,
                        "",
                        $"reply 55; read back {Hex.format block.Raw}"
                    |]
            @>)

[<Fact>]
let ``a parameters card is recorded with the frames that went out and the switches not at the factory settings`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("filters", "COM14")

        let card =
            { FilterSet.Default with
                Otp1 = false
                Otp2 = false
            }

        let frames = FilterWrite.cardFrames card

        let refused: ParametersCardResult =
            {
                Card = card
                Accepted = 0
                ReplyStatus = Status.CardMustBeRegistered
            }

        s
            .RecordWriteAsync(
                Task.FromResult
                    { refused with
                        Accepted = frames.Length
                        ReplyStatus = Status.Ok
                    },
                card
            )
            .Result
        |> ignore

        s.RecordWriteAsync(Task.FromResult refused, card).Result |> ignore

        s
            .RecordWriteAsync(
                Task.FromResult
                    { refused with
                        Accepted = 2
                        ReplyStatus = 0x02uy
                    },
                card
            )
            .Result
        |> ignore

        let steps = (store.Load s.Id).Steps
        let sents = steps |> Array.filter (fun x -> x.Kind = StepKind.Sent)
        let sent = sents[0]

        let results =
            steps
            |> Array.filter (fun x -> x.Kind = StepKind.Result)
            |> Array.map (fun x -> x.Write, x.Outcome, x.Text, x.Technical)

        // OTP 2 off takes OTP 2 Plus with it on the reader, so the record shows it off too.
        test <@ sent.Write = Nullable WriteKind.ParametersCard @>
        test <@ sent.Changes |> Array.map _.Field = [| "OTP 1"; "OTP 2"; "OTP 2 Plus" |] @>
        test <@ sent.Technical = (frames |> Array.map Hex.format |> String.concat " ") @>
        test <@ sents[1].Technical = Hex.format frames[0] @>
        test <@ sents[2].Technical = (frames[..2] |> Array.map Hex.format |> String.concat " ") @>

        test
            <@
                results =
                    [|
                        Nullable WriteKind.ParametersCard, Nullable WriteOutcome.Applied, "", "reply 55; no read-back"
                        Nullable WriteKind.ParametersCard,
                        Nullable WriteOutcome.Refused,
                        "0 of 8 codes accepted: the Z-2 has no Object card registered",
                        "reply 20; no read-back"
                        Nullable WriteKind.ParametersCard,
                        Nullable WriteOutcome.RefusedUnchecked,
                        "2 of 8 codes accepted: the Z-2 refused code 05",
                        "reply 02; no read-back"
                    |]
            @>)

[<Fact>]
let ``an unconfirmed parameters card is recorded with only the frames that went out`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("filters", "COM14")
        let card = { FilterSet.Default with Otp1 = false }
        let frames = FilterWrite.cardFrames card

        let e =
            ParametersCardUnconfirmedException("1 of 8 codes accepted, then no reply", frames[..1], exn "no reply")

        let write = s.RecordWriteAsync(Task.FromException<ParametersCardResult> e, card)

        let thrown =
            Assert.Throws<ParametersCardUnconfirmedException>(fun () -> write.GetAwaiter().GetResult() |> ignore)

        let steps = (store.Load s.Id).Steps
        let sent = steps |> Array.find (fun x -> x.Kind = StepKind.Sent)
        let result = steps |> Array.find (fun x -> x.Kind = StepKind.Result)

        test <@ obj.ReferenceEquals(thrown, e) @>
        test <@ sent.Technical = (frames[..1] |> Array.map Hex.format |> String.concat " ") @>
        test <@ result.Outcome = Nullable WriteOutcome.Unconfirmed && result.Text = e.Message @>)

[<Fact>]
let ``the words on disk never change`` () =
    let words (name: string) (steps: SessionStep list) =
        [
            for s in steps do
                use d = JsonDocument.Parse(StepJson.write s)
                yield d.RootElement.GetProperty(name).GetString() |> string
        ]

    let kinds =
        [ for k in Enum.GetValues<StepKind>() -> SessionStep.Of(start, k, "") ]
        |> words "kind"

    let writes =
        [
            for w in Enum.GetValues<WriteKind>() ->
                { SessionStep.Of(start, StepKind.Sent, "") with
                    Write = Nullable w
                }
        ]
        |> words "write"

    let outcomes =
        [
            for o in Enum.GetValues<WriteOutcome>() ->
                { SessionStep.Of(start, StepKind.Result, "") with
                    Outcome = Nullable o
                }
        ]
        |> words "outcome"

    test
        <@
            kinds =
                [
                    "opened"
                    "reader"
                    "backup"
                    "sent"
                    "result"
                    "refused"
                    "closed"
                    "imported"
                ]
        @>

    test
        <@
            writes =
                [
                    "params"
                    "restore"
                    "filters"
                    "filters-restore"
                    "filter-auto-set"
                    "other"
                    "firmware"
                    "parameters-card"
                ]
        @>

    test
        <@
            outcomes =
                [
                    "verified"
                    "applied"
                    "not-verified"
                    "refused"
                    "refused-but-changed"
                    "refused-unchecked"
                    "unconfirmed"
                ]
        @>

[<Fact>]
let ``the old logs and backups are copied in once, each backup with the run that saved it`` () =
    withRoot (fun root ->
        let logs = Directory.CreateDirectory(Path.Combine(root, "logs")).FullName
        let backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName
        let at (s: float) = start.AddSeconds s

        let line (t: float) dir cmd (hexText: string) (note: string) =
            $"""{{"t":"{(at t).UtcDateTime:O}","dir":"{dir}","cmd":"{cmd}","hex":"{hexText}","note":"{note}"}}"""

        let meta =
            """{"meta":{"tool":"gatesmith","command":"write","port":"COM11","usb":"0403:1237"}}"""

        let frame = Hex.format frame

        // Two runs in one file (the old names had no milliseconds); the first names its backup and writes 1C.
        File.WriteAllLines(
            Path.Combine(logs, "20261210-120000-write.jsonl"),
            [
                meta
                line 0.0 "tx" "28" "02 07 07 28 00 38 00" ""
                line 0.1 "rx" "28" (Hex.format Matrix2.version) ""
                line 0.2 "note" "00" "" "write confirmed; backup named.json"
                line 0.3 "tx" "1C" frame ""
                line 0.4 "rx" "1C" "02 0B 07 1C 55 85 00" ""
                meta
                line 10.0 "tx" "28" "02 07 07 28 00 38 00" ""
            ]
        )

        let backup (name: string) (created: DateTimeOffset) =
            File.WriteAllText(Path.Combine(backups, name), Backup.toJson (backupAt created))

        // Saved while the second run ran, but the first run's log names it: the name wins.
        backup "named.json" (at 10.2)
        backup "during.json" (at 10.5)
        backup "alone.json" (at -86400.0)

        let originals () =
            [ logs; backups ]
            |> List.collect (fun d -> Directory.GetFiles d |> Array.sort |> List.ofArray)
            |> List.map (fun f -> f, File.ReadAllBytes f)

        let before = originals ()
        let store = SessionStore(root, FakeTimeProvider start)
        let first = store.ImportLegacy()
        let again = store.ImportLegacy()

        test
            <@
                first =
                    {
                        Sessions = 3
                        Backups = 3
                        Skipped = [||]
                    }
                && again = LegacyImport.Nothing
            @>

        let after = originals ()
        test <@ after = before @>

        let one = store.Load "20261210-120000-write"
        let two = store.Load "20261210-120000-write-2"
        let alone = store.Load "alone-backup"

        let files (r: SessionRecord) =
            r.Steps |> Array.map _.File |> Array.filter ((<>) "")

        let sent = one.Steps |> Array.find (fun x -> x.Kind = StepKind.Sent)

        test <@ one.Summary.Imported && one.Summary.Command = "write" && one.Summary.Writes = 1 @>
        test <@ sent.Write = Nullable WriteKind.Params && sent.Technical = frame @>
        test <@ one.Summary.Readers = [| $"MatrixII_MFI, firmware {Matrix2.info.Firmware}" |] @>

        test
            <@
                files one = [| "named.json" |]
                && files two = [| "during.json" |]
                && files alone = [| "alone.json" |]
            @>

        test <@ File.Exists(Path.Combine(one.Summary.Folder, "named.json")) @>
        test <@ File.ReadAllLines(Path.Combine(two.Summary.Folder, SessionFiles.Traffic)).Length = 2 @>
        test <@ one.Summary.Ended - one.Summary.Started = TimeSpan.FromSeconds 0.4 @>
        test <@ store.List().Length = 3 @>)

[<Fact>]
let ``with no old folders there is nothing to import, and no marker`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        test <@ store.ImportLegacy() = LegacyImport.Nothing @>
        test <@ not (Directory.Exists(Path.Combine(root, "sessions"))) @>)

[<Fact>]
let ``lines an older log cannot explain are kept, and never stop the import`` () =
    withRoot (fun root ->
        let logs = Directory.CreateDirectory(Path.Combine(root, "logs")).FullName
        let backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName

        File.WriteAllLines(
            Path.Combine(logs, "20261210-120000-read.jsonl"),
            [
                "cut short before any meta"
                "42"
                """{"meta":null}"""
                "[1,2]"
                """{"t":"2026-12-10T12:00:00Z","dir":"tx","cmd":"1C","hex":"02 0B 0"}"""
                """{"t":"not a time","dir":"rx"}"""
            ]
        )

        File.WriteAllText(Path.Combine(backups, "empty.json"), "")

        let store = SessionStore(root, FakeTimeProvider start)

        test
            <@
                store.ImportLegacy() =
                    {
                        Sessions = 3
                        Backups = 1
                        Skipped = [||]
                    }
            @>

        let traffic id =
            File.ReadAllLines(Path.Combine(store.Folder, id, SessionFiles.Traffic)).Length

        let one = store.Load "20261210-120000-read"
        let two = store.Load "20261210-120000-read-2"
        let empty = store.Load "empty-backup"
        let saved = empty.Steps |> Array.find (fun x -> x.Kind = StepKind.BackupSaved)
        test <@ traffic one.Summary.Id = 2 && traffic two.Summary.Id = 4 @>
        test <@ one.Summary.Writes = 0 && two.Summary.Writes = 0 @>
        test <@ saved.File = "empty.json" && saved.Text.StartsWith "not readable: " @>
        test <@ File.Exists(Path.Combine(empty.Summary.Folder, "empty.json")) @>)

[<Fact>]
let ``an interrupted import is built again, and its leftovers never show in the archive`` () =
    withRoot (fun root ->
        let backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName

        File.WriteAllText(Path.Combine(backups, "b.json"), Backup.toJson (backupAt start))

        let sessions = Directory.CreateDirectory(Path.Combine(root, "sessions")).FullName

        let leftover =
            Directory.CreateDirectory(Path.Combine(sessions, "b-backup" + SessionFiles.Staging)).FullName

        File.WriteAllText(Path.Combine(leftover, SessionFiles.Steps), "")
        let store = SessionStore(root, FakeTimeProvider start)
        test <@ store.List() = [||] @>

        test
            <@
                store.ImportLegacy() =
                    {
                        Sessions = 1
                        Backups = 1
                        Skipped = [||]
                    }
            @>

        test <@ not (Directory.Exists leftover) @>
        test <@ File.Exists(Path.Combine(sessions, "b-backup", "b.json")) @>
        test <@ store.List() |> Array.map _.Id = [| "b-backup" |] @>)

[<Fact>]
let ``key bytes an older build logged in the clear are masked in the copy`` () =
    withRoot (fun root ->
        let logs = Directory.CreateDirectory(Path.Combine(root, "logs")).FullName

        File.WriteAllLines(
            Path.Combine(logs, "20261209-234351-keys.jsonl"),
            [
                """{"meta":{"tool":"gatesmith","command":"keys"}}"""
                """{"t":"2026-12-09T23:43:51Z","dir":"tx","cmd":"5E","hex":"02 07 08 5E 03 AB CD"}"""
                // A late 5E reply, logged under the next request's command.
                """{"t":"2026-12-09T23:43:52Z","dir":"rx","cmd":"28","hex":"02 07 0B 5E 55 A1 B2 C3 D4 E5 F6"}"""
                // The rest of a key reply split across reads: no header to find it by.
                """{"t":"2026-12-09T23:43:52Z","dir":"rx","cmd":"5E","hex":"C3 D4 E5 F6 00 00","note":"discarded"}"""
                // A reader's identity stays readable.
                """{"t":"2026-12-09T23:43:53Z","dir":"rx","cmd":"28","hex":"02 07 0B 28 55 0F 00 00 01 A1 00"}"""
                // Pieces cut at a 02 inside key data, one even with 28 where a command would be.
                """{"t":"2026-12-09T23:43:53Z","dir":"rx","cmd":"5E","hex":"02 A7 E3 4B 99 ** **"}"""
                """{"t":"2026-12-09T23:43:53Z","dir":"rx","cmd":"5E","hex":"02 B1 C2 28 D3 E4 F5 06"}"""
                // Cut short by a crash.
                """{"t":"2026-12-09T23:43:53Z","dir":"rx","hex":"02 07 0B 5E 55 A1 B2"""
            ]
        )

        // A run whose 5E request line is itself cut short.
        File.WriteAllLines(
            Path.Combine(logs, "20261209-234441-keys.jsonl"),
            [
                """{"meta":{"tool":"gatesmith","command":"keys"}}"""
                """{"t":"2026-12-09T23:44:41Z","dir":"tx","cmd":"5E","hex":"02 07 08 5E 03"""
                """{"t":"2026-12-09T23:44:42Z","dir":"rx","cmd":"5E","hex":"9A 8B 7C 6D"}"""
            ]
        )

        let store = SessionStore(root, FakeTimeProvider start)
        store.ImportLegacy() |> ignore

        let copy =
            File.ReadAllText(Path.Combine(store.Folder, "20261209-234351-keys", SessionFiles.Traffic))
            + File.ReadAllText(Path.Combine(store.Folder, "20261209-234441-keys", SessionFiles.Traffic))

        let clear =
            [
                "A1 B2"
                "C3 D4"
                "E5 F6"
                "A7 E3"
                "4B 99"
                "B1 C2"
                "D3 E4"
                "9A 8B"
                "7C 6D"
            ]
            |> List.filter copy.Contains

        test <@ clear = [] @>

        test
            <@
                copy.Contains "\"hex\":\"** ** ** ** ** **\""
                && copy.Contains "02 07 0B 28 55 0F 00 00 01 A1 00"
            @>

        test <@ copy.Contains "02 07 08 5E 03 AB CD" @>)

[<Fact>]
let ``an import cut short is finished by the next one, and what it finished stays`` () =
    withRoot (fun root ->
        let backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName

        for name in [ "a.json"; "b.json" ] do
            File.WriteAllText(Path.Combine(backups, name), Backup.toJson (backupAt start))

        let sessions = Directory.CreateDirectory(Path.Combine(root, "sessions")).FullName

        let finished =
            Directory.CreateDirectory(Path.Combine(sessions, "a-backup")).FullName

        File.WriteAllText(Path.Combine(finished, SessionFiles.Steps), "kept\n")

        Directory.CreateDirectory(Path.Combine(sessions, "b-backup" + SessionFiles.Staging))
        |> ignore

        let store = SessionStore(root, FakeTimeProvider start)

        test
            <@
                store.ImportLegacy() =
                    {
                        Sessions = 1
                        Backups = 1
                        Skipped = [||]
                    }
            @>

        test <@ File.ReadAllText(Path.Combine(finished, SessionFiles.Steps)) = "kept\n" @>
        test <@ File.Exists(Path.Combine(sessions, "b-backup", "b.json")) @>
        test <@ File.Exists(Path.Combine(sessions, SessionFiles.ImportedMarker)) @>)

[<Fact>]
let ``a second import while one runs leaves it to the first`` () =
    withRoot (fun root ->
        let backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName
        File.WriteAllText(Path.Combine(backups, "a.json"), "{}")
        let sessions = Directory.CreateDirectory(Path.Combine(root, "sessions")).FullName

        use _running =
            new FileStream(
                Path.Combine(sessions, ".import.lock"),
                FileMode.Create,
                FileAccess.ReadWrite,
                FileShare.None
            )

        let store = SessionStore(root, FakeTimeProvider start)
        let result = store.ImportLegacy()
        test <@ result.Sessions = 0 && result.Skipped.Length = 1 @>
        test <@ result.Skipped[0].StartsWith "sessions/.import.lock: " @>
        test <@ not (File.Exists(Path.Combine(sessions, SessionFiles.ImportedMarker))) @>)

[<Fact>]
let ``an old file that cannot be opened stops the import, and the next one copies everything`` () =
    withRoot (fun root ->
        let logs = Directory.CreateDirectory(Path.Combine(root, "logs")).FullName
        let backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName
        let log = Path.Combine(logs, "20261210-120000-read.jsonl")
        let backup = Path.Combine(backups, "b.json")

        File.WriteAllLines(
            log,
            [
                """{"meta":{"tool":"gatesmith","command":"read"}}"""
                """{"t":"2026-12-10T12:00:00Z","dir":"tx","cmd":"28","hex":"02 07 07 28 00 38 00"}"""
            ]
        )

        File.WriteAllText(backup, Backup.toJson (backupAt (start.AddDays -1.0)))

        let store = SessionStore(root, FakeTimeProvider start)
        let marker = Path.Combine(store.Folder, SessionFiles.ImportedMarker)

        let first =
            use _backup = new FileStream(backup, FileMode.Open, FileAccess.Read, FileShare.None)
            store.ImportLegacy()

        test
            <@
                first.Sessions = 0
                && first.Skipped.Length = 1
                && first.Skipped[0].StartsWith "backups/b.json: "
            @>

        test <@ store.List() = [||] && not (File.Exists marker) @>

        let second = store.ImportLegacy()

        test
            <@
                second =
                    {
                        Sessions = 2
                        Backups = 1
                        Skipped = [||]
                    }
                && File.Exists marker
            @>

        test <@ File.Exists(Path.Combine(store.Folder, "b-backup", "b.json")) @>)