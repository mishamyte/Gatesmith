/// Session store: one folder per session, the steps it records, the archive's summary, and the one-time import of
/// the logs and backups folders an older Gatesmith kept.
module Gatesmith.Device.Tests.SessionStoreTests

open System
open System.IO
open System.IO.Compression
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

let private matrix2Read: ReadResult =
    {
        Device = Matrix2.info
        Capabilities = Capabilities.ofDevice Matrix2.info
        ParamsStatus = Nullable 0x55uy
        Params = Matrix2.block
        FiltersReadByDefault = false
        FiltersStatus = Nullable()
        Filters = null
    }

let private kinds (r: SessionRecord) =
    r.Steps |> Array.map _.Kind |> List.ofArray

[<Fact>]
let ``a session records its steps in order, and the archive sums them up`` () =
    withRoot (fun root ->
        let time = FakeTimeProvider start
        let store = SessionStore(root, time)
        let s = store.Start("write", "COM11 0403:1237")
        s.ReaderRead matrix2Read
        let backup = s.SaveBackup(Backup.create Matrix2.info Matrix2.block null "t" start)

        let change =
            {
                Field = "Open time"
                Before = "100 ms"
                After = "3000 ms"
            }

        s.Sent("parameters", [ change ], hex "02 0B 09 1C 00 00 00 32 00")
        time.Advance(TimeSpan.FromSeconds 2.0)

        s.Record
            { SessionStep.Of(time.GetLocalNow(), StepKind.Result, "") with
                Outcome = Nullable WriteOutcome.Verified
            }

        s.Closed(0, null)

        let record = store.Load s.Id
        let sum = record.Summary
        let sent = record.Steps[3]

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
        test <@ sent.Changes = [| change |] && sent.Technical = "02 0B 09 1C 00 00 00 32 00" @>

        test
            <@
                sum.Command = "write"
                && sum.Readers = [| $"MatrixII_MFI, firmware {Matrix2.info.Firmware}" |]
            @>

        test
            <@
                sum.Writes = 1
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

        for id in [ ".."; "../x"; "a\\b"; "C:"; ""; "missing" ] do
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
        test <@ not (isNull failure) @>)

[<Fact>]
let ``a backup never overwrites a file`` () =
    withRoot (fun root ->
        let store = SessionStore(root, FakeTimeProvider start)
        let s = store.Start("write", "COM11")
        let b = Backup.create Matrix2.info Matrix2.block null "t" start
        s.SaveBackup b |> ignore
        raises<IOException> <@ s.SaveBackup b @>

        let saved =
            (store.Load s.Id).Steps |> Array.filter (fun x -> x.Kind = StepKind.BackupSaved)

        test <@ saved.Length = 1 @>)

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
let ``the old logs and backups are copied in once, each backup with the run that saved it`` () =
    withRoot (fun root ->
        let logs = Directory.CreateDirectory(Path.Combine(root, "logs")).FullName
        let backups = Directory.CreateDirectory(Path.Combine(root, "backups")).FullName
        let at (s: float) = start.AddSeconds s

        let line (t: float) dir cmd (hexText: string) (note: string) =
            $"""{{"t":"{(at t).UtcDateTime:O}","dir":"{dir}","cmd":"{cmd}","hex":"{hexText}","note":"{note}"}}"""

        let meta =
            """{"meta":{"tool":"gatesmith","command":"write","port":"COM11","usb":"0403:1237"}}"""

        let frame = "02 0B 09 1C 00 00 00 32 00"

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
            File.WriteAllText(
                Path.Combine(backups, name),
                Backup.toJson (Backup.create Matrix2.info Matrix2.block null "t" created)
            )

        // Saved while the second run ran, but the first run's log names it: the name wins.
        backup "named.json" (at 10.2)
        backup "during.json" (at 10.5)
        backup "alone.json" (at -86400.0)

        let store = SessionStore(root, FakeTimeProvider start)
        let first = store.ImportLegacy()
        let again = store.ImportLegacy()
        test <@ first = { Sessions = 3; Backups = 3 } && again = { Sessions = 0; Backups = 0 } @>
        test <@ File.Exists(Path.Combine(logs, "20261210-120000-write.jsonl")) @>
        test <@ File.Exists(Path.Combine(backups, "named.json")) @>

        let one = store.Load "20261210-120000-write"
        let two = store.Load "20261210-120000-write-2"
        let alone = store.Load "alone-backup"

        let files (r: SessionRecord) =
            r.Steps |> Array.map _.File |> Array.filter ((<>) "")

        let sent = one.Steps |> Array.find (fun x -> x.Kind = StepKind.Sent)

        test <@ one.Summary.Imported && one.Summary.Command = "write" && one.Summary.Writes = 1 @>
        test <@ sent.Text = "parameters" && sent.Technical = frame @>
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
        test <@ store.ImportLegacy() = { Sessions = 0; Backups = 0 } @>
        test <@ not (Directory.Exists(Path.Combine(root, "sessions"))) @>)