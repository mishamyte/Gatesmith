/// Write param: re-read guard, one 1C and never a retry, read-back verification, backups.
module Gatesmith.Device.Tests.WriteTests

open System
open System.Threading
open Microsoft.Extensions.Time.Testing
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink

let private ct = CancellationToken.None

/// Changes as (caption, before, after) text, as the CLI shows them.
let private texts (changes: ParamChange[]) =
    changes
    |> Array.map (fun c -> c.Caption, c.BeforeText, c.AfterText)
    |> List.ofArray

/// Matrix-II MF-I 0.0.15, as captured on hardware (tests/fixtures/captures/matrix2-mfi-0.0.15).
module Matrix2 =
    let version = hex "02 07 0B 28 55 0F 00 00 01 A1 00"
    let parameters = hex "02 07 0C 2A 55 01 00 00 00 A6 3B 01"
    let writeOk = hex "02 0B 07 1C 55 85 00"
    let info = (DeviceInfo.tryDecode (hex "0F 00 00 01")).Value
    let block = ParamBlock(hex "01 00 00 00 A6")

/// A reader that stores what 1C writes into d1.. and answers like the Matrix-II did.
/// `store` can bend what it keeps, `writeStatus` overrides its answer.
let private reader (store: byte[] -> byte[] -> byte[]) (writeStatus: byte option) =
    let mutable data = hex "01 00 00 00 A6"

    fun (request: byte[]) ->
        match request[3] with
        | Command.Version -> [ Matrix2.version ]
        | Command.ReadParams -> [ replyFrame Command.ReadParams 0x55uy data ]
        | Command.WriteParams ->
            match writeStatus with
            | Some s -> [ Frame.build FrameType.WriteParams Command.WriteParams [| s |] ]
            | None ->
                let payload = request[4 .. request.Length - 3]
                let next = Array.copy data
                Array.blit payload 0 next 1 (min payload.Length (next.Length - 1))
                // The Matrix-II keeps d0..d4 summing to A7 (hardware).
                next[4] <- byte ((0xA7 - int next[0] - int next[1] - int next[2] - int next[3]) &&& 0xFF)
                data <- store data next
                [ Matrix2.writeOk ]
        | _ -> []

let private honest () = reader (fun _ next -> next) None

let private writes (link: FakeLink) =
    link.Written |> List.filter (fun f -> f.StartsWith "02 0B")

let private present (x: obj | null) = not (isNull x)

[<Fact>]
let ``unchanged Matrix-II block: the compatible frame, reply type 0B, verified (hardware replies)`` () =
    task {
        let s, link, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ Matrix2.version ]
                        Command.ReadParams, [ Matrix2.parameters ]
                        Command.WriteParams, [ Matrix2.writeOk ]
                    ]
            )

        let! r =
            Reader(s).WriteParamsAsync(Matrix2.info, Matrix2.block, Matrix2.block, WritePolicy.Compatible, ct)

        test
            <@
                link.Written =
                    [
                        "02 07 07 28 00 38 00"
                        "02 07 07 2A 00 3A 00"
                        "02 0B 09 1C 00 00 00 32 00"
                        "02 07 07 2A 00 3A 00"
                    ]
            @>

        test <@ r.Verified && r.ReplyFrameType = 0x0Buy && r.Outcome = WriteOutcome.Verified @>
        test <@ r.Mismatches = [||] && r.ChangedElsewhere = [||] @>
    }

[<Fact>]
let ``an edit is written once and shows in the read-back`` () =
    task {
        let s, link, _, _ = session (honest ())
        let edited = Matrix2.block.WithReverseCode(true).WithProtocol(1)

        let! r =
            Reader(s).WriteParamsAsync(Matrix2.info, Matrix2.block, edited, WritePolicy.Compatible, ct)

        test <@ writes link = [ "02 0B 09 1C 01 04 00 37 00" ] @>

        test
            <@ texts (ParamWrite.changes Matrix2.block r.Frame) = [ "Protocol", "0", "1"; "Reverse code", "off", "on" ] @>

        let after =
            match box r.After with
            | :? ParamBlock as a -> Hex.format a.Raw
            | _ -> "none"

        test <@ r.Verified && after = "01 01 04 00 A1" && r.ChangedElsewhere = [||] @>
    }

[<Fact>]
let ``a changed parameter block stops the write before 1C`` () =
    task {
        let s, link, _, _ = session (honest ())
        let stale = ParamBlock(hex "01 03 00 00 A6")

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () ->
                Reader(s).WriteParamsAsync(Matrix2.info, stale, stale.WithProtocol 0, WritePolicy.Compatible, ct) :> _)

        test <@ e.Code = ErrorCode.ReaderChanged @>
        test <@ writes link = [] @>
    }

[<Fact>]
let ``another reader on the port stops the write after 28`` () =
    task {
        let s, link, _, _ = session (honest ())
        let cpz2 = Cpz2.info

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () ->
                Reader(s).WriteParamsAsync(cpz2, Matrix2.block, Matrix2.block, WritePolicy.Compatible, ct) :> _)

        test <@ e.Code = ErrorCode.ReaderChanged && link.Written = [ "02 07 07 28 00 38 00" ] @>
    }

[<Fact>]
let ``a refused write is reported, not repeated`` () =
    task {
        let s, link, _, _ = session (reader (fun _ next -> next) (Some 0x02uy))

        let! r =
            Reader(s).WriteParamsAsync(Matrix2.info, Matrix2.block, Matrix2.block, WritePolicy.Compatible, ct)

        test <@ not r.Accepted && not r.Verified && (writes link).Length = 1 @>
        test <@ r.Outcome = WriteOutcome.Refused @>
    }

[<Fact>]
let ``no reply to the write: WriteUnconfirmed, sent once even with read retries on`` () =
    task {
        let respond =
            byCommand
                [
                    Command.Version, [ Matrix2.version ]
                    Command.ReadParams, [ Matrix2.parameters ]
                ]

        let s, link = sessionWith SessionOptions.Default (MemoryTrafficLog()) respond

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () ->
                Reader(s).WriteParamsAsync(Matrix2.info, Matrix2.block, Matrix2.block, WritePolicy.Compatible, ct) :> _)

        test <@ e.Code = ErrorCode.WriteUnconfirmed && (writes link).Length = 1 @>
    }

[<Fact>]
let ``a read-back that lost a written bit is a mismatch`` () =
    task {
        let ignoresReverse =
            reader
                (fun _ next ->
                    let n = Array.copy next
                    n[2] <- n[2] &&& ~~~0x04uy
                    n)
                None

        let s, _, _, _ = session ignoresReverse
        let edited = Matrix2.block.WithReverseCode(true)

        let! r =
            Reader(s).WriteParamsAsync(Matrix2.info, Matrix2.block, edited, WritePolicy.Compatible, ct)

        test
            <@
                r.Accepted
                && not r.Verified
                && texts r.Mismatches = [ "Reverse code", "on", "off" ]
            @>
    }

[<Fact>]
let ``a byte the write does not cover that changes anyway is reported, and the write is not verified`` () =
    task {
        let movesD4 =
            reader
                (fun _ next ->
                    let n = Array.copy next
                    n[4] <- 0x00uy
                    n)
                None

        let s, _, _, _ = session movesD4

        let! r =
            Reader(s).WriteParamsAsync(Matrix2.info, Matrix2.block, Matrix2.block, WritePolicy.Compatible, ct)

        test <@ not r.Verified && texts r.ChangedElsewhere = [ "d4", "A6", "00" ] @>
    }

[<Fact>]
let ``an unknown model is never written`` () =
    task {
        let unknown = (DeviceInfo.tryDecode (hex "01 00 01 03")).Value

        let s, link, _, _ =
            session (byCommand [ Command.Version, [ replyFrame Command.Version 0x55uy (hex "01 00 01 03") ] ])

        let! _ =
            Assert.ThrowsAsync<InvalidOperationException>(fun () ->
                Reader(s).WriteParamsAsync(unknown, Matrix2.block, Matrix2.block, WritePolicy.Compatible, ct) :> _)

        test <@ writes link = [] @>
    }

[<Fact>]
let ``backup round-trips and is refused on another model`` () =
    let filters = FilterBlock(Array.init 32 byte)
    let created = DateTimeOffset(2026, 12, 9, 20, 0, 0, TimeSpan.Zero)
    let b = Backup.create Matrix2.info Matrix2.block filters "gatesmith test" created
    let back = Backup.ofJson (Backup.toJson b)
    test <@ back = b @>
    test <@ Backup.refusal back Matrix2.info = None @>
    let cpz2 = Cpz2.info
    let refusal = Backup.refusal back cpz2 |> Option.defaultValue ""
    test <@ refusal.Contains "model 1 (MatrixII_MFI)" && refusal.Contains "model 4" @>
    let newer = (DeviceInfo.tryDecode (hex "10 00 00 01")).Value

    test
        <@
            Backup.refusal back newer = None
            && Backup.matchReader back newer = BackupMatch.OtherFirmware
        @>

    test <@ Backup.matchReader back Matrix2.info = BackupMatch.Same @>

    let shorter =
        Backup.paramsRefusal back Matrix2.info (Matrix2.block.Length - 1)
        |> Option.defaultValue ""

    test <@ shorter.Contains "parameter bytes" @>

[<Fact>]
let ``a format 1 backup (hex strings, before section schemas) is still read`` () =
    let json =
        """{"format":1,"created":"2026-12-09T21:21:49Z","tool":"gatesmith 0.1.0","reader":{"model":1,"name":"MatrixII_MFI","firmware":"0.0.15","version":"0F 00 00 01"},"params":"01 00 04 00 A2","filters":null}"""

    let b = Backup.ofJson json
    test <@ b.Format = 1 && b.Params = hex "01 00 04 00 A2" && b.Filters = [||] @>
    test <@ Backup.matchReader b Matrix2.info = BackupMatch.Same @>
    // Saved again, it is written in the current layout, so it says the current format and reads back.
    let again = Backup.ofJson (Backup.toJson b)

    test
        <@
            again.Format = Backup.CurrentFormat
            && again.Params = b.Params
            && again.Device = b.Device
        @>

[<Fact>]
let ``a backup from a newer format or with broken hex is refused`` () =
    let json =
        Backup.toJson (Backup.create Matrix2.info Matrix2.block null "t" DateTimeOffset.UnixEpoch)

    raises<FormatException> <@ Backup.ofJson (json.Replace("\"format\": 2", "\"format\": 3")) @>
    raises<FormatException> <@ Backup.ofJson (json.Replace("\"schema\": 1", "\"schema\": 9")) @>
    raises<FormatException> <@ Backup.ofJson (json.Replace("01 00 00 00 A6", "01 00 ZZ")) @>
    raises<FormatException> <@ Backup.ofJson (json.Replace("01 00 00 00 A6", "01 00 0")) @>
    raises<FormatException> <@ Backup.ofJson "{" @>

[<Fact>]
let ``a newer schema in the filter section alone makes the whole backup unreadable`` () =
    let json =
        Backup.toJson (
            Backup.create Matrix2.info Matrix2.block (FilterBlock(Array.init 32 byte)) "t" DateTimeOffset.UnixEpoch
        )

    let last = json.LastIndexOf "\"schema\": 1"
    test <@ last > json.IndexOf "\"schema\": 1" @>
    let newerFilters = json.Remove(last, 11).Insert(last, "\"schema\": 9")
    raises<FormatException> <@ Backup.ofJson newerFilters @>

[<Fact>]
let ``each write result has one outcome`` () =
    let changed = ParamBlock(hex "01 00 04 00 A2")

    let mismatch: ParamChange[] =
        [|
            {
                Field = ParamField.Protocol
                Before = Nullable 0
                After = Nullable 1
            }
        |]

    let p status (after: ParamBlock | null) mismatches : ParamWriteResult =
        {
            Frame = [||]
            ReplyStatus = status
            ReplyFrameType = 0x0Buy
            Before = Matrix2.block
            Expected = changed
            After = after
            Mismatches = mismatches
            ChangedElsewhere = [||]
            ReadBackProblem = null
        }

    let params' =
        [
            p Status.Ok changed [||]
            p Status.Ok changed mismatch
            p Status.Ok null [||]
            p 0x00uy Matrix2.block [||]
            p 0x00uy changed [||]
            p 0x00uy null [||]
        ]
        |> List.map _.Outcome

    test
        <@
            params' =
                [
                    WriteOutcome.Verified
                    WriteOutcome.NotVerified
                    WriteOutcome.NotVerified
                    WriteOutcome.Refused
                    WriteOutcome.RefusedButChanged
                    WriteOutcome.RefusedUnchecked
                ]
        @>

    let a = FilterBlock(Array.init 32 byte)
    let b = FilterBlock(Array.init 32 (fun i -> byte (i + 1)))

    let auto status (before: FilterBlock | null) (after: FilterBlock | null) : AutoSetResult =
        {
            Frame = [||]
            ReplyStatus = status
            Before = before
            After = after
            ReadBackProblem = null
        }

    let autoSet =
        [
            auto Status.Ok a b
            auto Status.Ok a null
            auto 0x00uy null null
            auto 0x00uy a a
            auto 0x00uy a b
            auto 0x00uy a null
        ]
        |> List.map _.Outcome

    test
        <@
            autoSet =
                [
                    WriteOutcome.Applied
                    WriteOutcome.NotVerified
                    WriteOutcome.Refused
                    WriteOutcome.Refused
                    WriteOutcome.RefusedButChanged
                    WriteOutcome.RefusedUnchecked
                ]
        @>

[<Fact>]
let ``a backup with values of the wrong kind is a FormatException, not a crash`` () =
    let json =
        Backup.toJson (Backup.create Matrix2.info Matrix2.block null "t" DateTimeOffset.UnixEpoch)

    let minimal (reader: string) =
        $"{{\"format\":1,\"created\":\"2026-01-01T00:00:00Z\",\"tool\":\"t\",\"reader\":{reader},\"params\":\"01 00 00 00 A6\",\"filters\":null}}"

    raises<FormatException> <@ Backup.ofJson "[]" @>
    raises<FormatException> <@ Backup.ofJson (json.Replace("\"format\": 2", "\"format\": \"2\"")) @>
    raises<FormatException> <@ Backup.ofJson (minimal "\"x\"") @>

    raises<FormatException>
        <@ Backup.ofJson ((minimal "{\"version\":\"0F 00 00 01\"}").Replace("\"2026-01-01T00:00:00Z\"", "5")) @>

[<Fact>]
let ``a log that throws after the write still reports the write and its read-back, and no write goes out after`` () =
    task {
        // A bug in the log as the write's reply is logged.
        let afterWrite =
            ScriptedLog(fun _ entry ->
                if isLine TrafficDirection.Rx Command.WriteParams entry then
                    invalidOp "a bug in the log")

        let s, link = sessionWith SessionOptions.NoRetries afterWrite (honest ())

        let! r =
            Reader(s)
                .WriteParamsAsync(
                    Matrix2.info,
                    Matrix2.block,
                    Matrix2.block.WithProtocol(1),
                    WritePolicy.Compatible,
                    ct
                )

        let failure = s.LogFailure
        test <@ r.Accepted && r.Verified && (writes link).Length = 1 @>
        test <@ failure :? InvalidOperationException @>
        raises<WriteNotRecordedException> <@ s.RequireRecorded "the next write" @>
    }

/// A Matrix-II write whose read-back fails as `fail` breaks the link, once the read-back's request went out.
let private readBackFailing (fail: FakeLink -> unit) =
    task {
        let reads = ref 0
        let failNow = ref ignore
        let fresh = honest ()

        let s, link, log, _ =
            session (fun request ->
                if request[3] = Command.ReadParams then
                    reads.Value <- reads.Value + 1

                    if reads.Value = 2 then
                        failNow.Value()

                fresh request)

        failNow.Value <- fun () -> fail link

        let! r =
            Reader(s).WriteParamsAsync(Matrix2.info, Matrix2.block, Matrix2.block, WritePolicy.Compatible, ct)

        return r, link, log
    }

[<Fact>]
let ``a link lost during the read-back leaves After null, and the accepted write is still reported`` () =
    task {
        let! r, link, _ = readBackFailing _.Unplug()

        test
            <@
                r.Accepted
                && not (present r.After)
                && not r.Verified
                && (writes link).Length = 1
            @>

        let problem = r.ReadBackProblem
        test <@ problem = "fake was disconnected" @>
    }

[<Fact>]
let ``a bug during the read-back is its problem, by type and message, and logged whole; the write is still reported``
    ()
    =
    task {
        let! r, link, log = readBackFailing _.FailReads(InvalidOperationException "a bug")
        let problem = r.ReadBackProblem

        let noted =
            log.Entries
            |> Array.exists (fun e ->
                e.Note.StartsWith "read-back after the write failed: System.InvalidOperationException: a bug"
                && e.Note.Contains "   at ")

        test <@ r.Accepted && not r.Verified && (writes link).Length = 1 @>
        test <@ problem = "InvalidOperationException: a bug" && noted @>
    }

[<Fact>]
let ``a read-back bug whose text cannot be made is reported and logged by its type`` () =
    task {
        let! r, _, log = readBackFailing _.FailReads(Untellable())
        let problem = r.ReadBackProblem
        let notes = log.Entries |> Array.map _.Note
        let byType = $"read-back after the write failed: {typeof<Untellable>.FullName}"
        test <@ r.Accepted && problem = "Untellable" && Array.contains byType notes @>
    }

[<Fact>]
let ``cancelling while a write is on the wire still reads it back`` () =
    task {
        use cts = new CancellationTokenSource()
        let fresh = honest ()

        let s, link, _, _ =
            session (fun request ->
                if request[3] = Command.WriteParams then
                    cts.Cancel()

                fresh request)

        let edited = Matrix2.block.WithProtocol 2

        let! r =
            Reader(s).WriteParamsAsync(Matrix2.info, Matrix2.block, edited, WritePolicy.Compatible, cts.Token)

        let last = link.Written |> List.last
        test <@ r.Verified && (writes link).Length = 1 && last = "02 07 07 2A 00 3A 00" @>
    }