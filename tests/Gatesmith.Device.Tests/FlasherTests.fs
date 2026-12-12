/// Firmware updates: what the app shows of one in progress, and the 8-bit family's flasher on a fake bootloader.
module Gatesmith.Device.Tests.FlasherTests

open System
open Xunit
open Swensen.Unquote
open Microsoft.Extensions.Time.Testing
open Gatesmith.Protocol
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink

let private at stage sent seconds =
    {
        Stage = stage
        Sent = sent
        Total = 224
        Elapsed = TimeSpan.FromSeconds(float seconds)
    }

[<Fact>]
let ``time left follows the time per record so far, rounded up to 5 seconds`` () =
    let left = FlashProgress.timeLeft (at FlashStage.Send 112 61.6) |> Option.ofNullable
    test <@ left = Some(TimeSpan.FromSeconds 65.0) @>

[<Fact>]
let ``time left is not guessed from the first records or outside sending`` () =
    let early =
        FlashProgress.timeLeft (at FlashStage.Send (FlashProgress.Settled - 1) 4)

    let entering = FlashProgress.timeLeft (at FlashStage.EnterUpdateMode 0 1)
    let restarting = FlashProgress.timeLeft (at FlashStage.Restart 224 130)
    let shown = [ early; entering; restarting ] |> List.map _.HasValue
    test <@ shown = [ false; false; false ] @>

[<Fact>]
let ``time left starts at the settled record and is not guessed past the total`` () =
    let settled = FlashProgress.timeLeft (at FlashStage.Send FlashProgress.Settled 8)
    let past = FlashProgress.timeLeft (at FlashStage.Send 225 130)
    let shown = [ settled; past ] |> List.map _.HasValue
    test <@ shown = [ true; false ] @>

[<Fact>]
let ``only a failed update carries a reason`` () =
    let failed = FlashResult.Failed "no reply to record 112"
    test <@ FlashResult.Done.End = FlashEnd.Done && isNull FlashResult.Done.Problem @>
    test <@ FlashResult.Stopped.End = FlashEnd.Stopped && isNull FlashResult.Stopped.Problem @>
    test <@ failed.End = FlashEnd.Failed && failed.Problem = "no reply to record 112" @>

/// A synthetic firmware file of `payload` bytes and `banner`, read (vendor files stay out of the repo).
let private romImage (banner: byte[]) (payload: int) =
    let size = payload + banner.Length + 8

    let file =
        Array.concat
            [
                Array.init payload byte
                banner
                BitConverter.GetBytes(uint32 banner.Length)
                BitConverter.GetBytes(uint32 size)
            ]

    match (Rom.read file).Image with
    | null -> failwith "not read"
    | i -> i

/// A CP-Z-2 image of `records` whole records and the trailer in one more.
let private cpz2Image records =
    romImage "cpz2m(1-65535) /bild 12:51 29.03.23 /code 13:00 29.03.23"B (records * Rom.OldRecord)

/// A CP-Z-2 image of three whole records and the trailer in a fourth.
let private image = cpz2Image 3

/// A 4-byte bootloader answer with its check byte (C §6.3): `index` is the record the reader expects next, which
/// stays at the last one once that was taken (C §9 items 2–3, TESTPLAN L7).
let private statusFor (code: byte) (index: int) =
    [|
        code
        byte index
        0uy
        byte ((0x100 - ((0x5A + int code + index) &&& 0xFF)) &&& 0xFF)
    |]

let private status code = statusFor code 0

let private enter = Hex.format (Requests.enterBoot ())
let private version = Hex.format (Requests.version ())
let private record i = Hex.format (Boot.oldRecord image i)
let private ending = Hex.format (Boot.endFrame ())

/// A CP-Z-2 1.7.28 that answers 28 with `versionReply` (its version by default) and enters its bootloader on E0 when
/// its status is 55 (`enterStatus`, answered with `enterReply` if given), unless `inUpdateMode` already. There record
/// `i`'s `n`th try gets `answer i n`, E1 gets `finish`, and a normal-mode frame gets `normalInUpdateMode` (nothing by
/// default).
type private Bootloader
    (
        answer: int -> int -> byte[] list,
        ?inUpdateMode: bool,
        ?enterStatus: byte,
        ?enterReply: byte[] list,
        ?finish: byte[] list,
        ?normalInUpdateMode: byte[] list,
        ?versionReply: byte[] list
    ) =
    let tries = Collections.Generic.Dictionary<int, int>()
    let mutable booted = defaultArg inUpdateMode false

    member _.Respond(request: byte[]) : byte[] list =
        match request[0] with
        | 0x02uy when not booted ->
            match request[3] with
            | 0x28uy -> defaultArg versionReply [ Cpz2.version ]
            | 0xE0uy ->
                let s = defaultArg enterStatus 0x55uy
                booted <- s = 0x55uy
                defaultArg enterReply [ replyFrame 0xE0uy s [||] ]
            | _ -> []
        | 0x02uy -> defaultArg normalInUpdateMode []
        | 0x70uy when booted ->
            let i = int request[2]

            let n =
                (match tries.TryGetValue i with
                 | true, n -> n
                 | _ -> 0)
                + 1

            tries[i] <- n
            answer i n
        | 0xE1uy when booted -> defaultArg finish [ status BootStatus.Taken ]
        | _ -> []

let private everyRecordTaken _ _ = [ status BootStatus.Taken ]

/// Runs an update of `img` on the CP-Z-2 the bootloader plays, logging to `log`; `onReport` sees the link and each
/// report as it comes.
let private flashImageOn
    (img: RomImage)
    (log: #ITrafficLog)
    (boot: Bootloader)
    (resuming: bool)
    (onReport: FakeLink -> FlashProgress -> unit)
    (stop: Threading.CancellationToken)
    =
    let time = FakeTimeProvider()
    let link = FakeLink(time, boot.Respond)
    let session = Session(link, log, time, SessionOptions.Default)
    let reports = ResizeArray<FlashProgress>()

    let progress =
        { new IProgress<FlashProgress> with
            member _.Report p =
                reports.Add p
                onReport link p
        }

    let flasher = OldTypeFlasher(time) :> IFlasher

    let run =
        flasher.FlashAsync(Reader(session), Cpz2.info, img, resuming, progress, stop)

    run, link, log, reports

/// As `flashImageOn`, for `image`.
let private flashOn log boot resuming onReport stop =
    flashImageOn image log boot resuming onReport stop

/// As `flashOn`, logging to memory.
let private flash boot resuming (onReport: FlashProgress -> unit) stop =
    flashOn (MemoryTrafficLog()) boot resuming (fun _ p -> onReport p) stop

let private flashed boot =
    let run, link, log, reports =
        flash boot false ignore Threading.CancellationToken.None

    let result = run.Result
    result, link.Written, log, List.ofSeq reports

let private records (written: string list) =
    written |> List.filter (fun w -> w.StartsWith "70 89")

[<Fact>]
let ``an update reads 28, sends E0, every record in turn and E1, and reports each record`` () =
    let result, written, _, reports = flashed (Bootloader everyRecordTaken)
    let stages = reports |> List.map (fun p -> p.Stage, p.Sent, p.Total)

    test <@ result.End = FlashEnd.Done @>
    test <@ written = [ version; enter; record 0; record 1; record 2; record 3; ending ] @>

    test
        <@
            stages =
                [
                    FlashStage.EnterUpdateMode, 0, 4
                    FlashStage.Send, 1, 4
                    FlashStage.Send, 2, 4
                    FlashStage.Send, 3, 4
                    FlashStage.Send, 4, 4
                    FlashStage.Restart, 4, 4
                ]
        @>

[<Fact>]
let ``a CP-Z-2 MF-I's answers to a whole update, as captured, end it`` () =
    // TESTPLAN L7: 225 records; the reader says after the last but one that one more ends it, and answers E1 as it
    // answered the last record.
    let whole = cpz2Image 224

    let answer i _ =
        [
            statusFor (if i = 223 then BootStatus.TakenEnding else BootStatus.Taken) (min (i + 1) 224)
        ]

    let boot = Bootloader(answer, finish = [ statusFor BootStatus.Taken 224 ])

    let run, link, _, _ =
        flashImageOn whole (MemoryTrafficLog()) boot false (fun _ _ -> ()) Threading.CancellationToken.None

    let written = link.Written
    let wanted = List.init 225 (fun i -> Hex.format (Boot.oldRecord whole i))

    let captured =
        [
            statusFor BootStatus.Taken 1
            statusFor BootStatus.TakenEnding 224
            statusFor BootStatus.Taken 224
        ]
        |> List.map Hex.format

    test <@ Hex.format (replyFrame Command.EnterBoot Status.Ok [||]) = "02 07 07 E0 55 45 01" @>
    test <@ captured = [ "AB 01 00 FA"; "AC E0 00 1A"; "AB E0 00 1B" ] @>
    test <@ run.Result.End = FlashEnd.Done @>
    test <@ records written = wanted && List.last written = ending @>

[<Fact>]
let ``each answer is read 400 ms after its record, 20 ms after the one before, and the bootloader gets 1 s first`` () =
    let _, _, _, reports = flashed (Bootloader everyRecordTaken)

    let sent =
        reports
        |> List.filter (fun p -> p.Stage = FlashStage.Send)
        |> List.map (fun p -> p.Elapsed.TotalMilliseconds)

    test <@ sent = [ 1420.; 1840.; 2260.; 2680. ] @>

[<Fact>]
let ``the log keeps each record's header and sum, not the firmware in it`` () =
    let _, _, log, _ = flashed (Bootloader everyRecordTaken)

    let sentRecords =
        log.Entries
        |> Array.filter (fun e -> e.Direction = TrafficDirection.Tx && e.Command = 0x70uy)
        |> Array.map (fun e -> e.Hex, e.Note)

    let first = Boot.oldRecord image 0
    test <@ sentRecords.Length = 4 @>
    test <@ sentRecords[0] = ($"70 89 00 00 84 … {Hex.format first[137..]}", "record 1 of 4") @>

[<Fact>]
let ``AC asks for one more record: the update ends after it`` () =
    let answer i _ =
        [ status (if i = 1 then BootStatus.TakenEnding else BootStatus.Taken) ]

    let result, written, _, reports = flashed (Bootloader answer)
    test <@ result.End = FlashEnd.Done @>
    test <@ written = [ version; enter; record 0; record 1; record 2; ending ] @>
    test <@ (List.last reports).Stage = FlashStage.Restart && (List.last reports).Sent = 3 @>

[<Fact>]
let ``a refused record is sent again`` () =
    let answer i n =
        [
            status (
                if i = 2 && n = 1 then
                    BootStatus.Refused
                else
                    BootStatus.Taken
            )
        ]

    let result, written, _, _ = flashed (Bootloader answer)
    test <@ result.End = FlashEnd.Done @>
    test <@ records written = [ record 0; record 1; record 2; record 2; record 3 ] @>

[<Fact>]
let ``a bootloader that starts late gets the first record again until it answers`` () =
    let answer i n =
        if i = 0 && n <= 2 then [] else [ status BootStatus.Taken ]

    let result, written, _, reports = flashed (Bootloader answer)

    let first =
        (reports |> List.find (fun p -> p.Stage = FlashStage.Send)).Elapsed.TotalMilliseconds

    // Each try waits 20 ms, 400 ms and the reply timeout: 1 s for the bootloader, two silent tries, then one taken.
    test <@ result.End = FlashEnd.Done @>
    test <@ records written |> List.take 3 = List.replicate 3 (record 0) @>
    test <@ first = 1000. + 2. * (20. + 400. + 2000.) + 420. @>

[<Fact>]
let ``a record that never gets an answer stops the update after seven tries, without the end`` () =
    let result, written, _, _ =
        flashed (Bootloader(fun i _ -> if i = 1 then [] else [ status BootStatus.Taken ]))

    test
        <@
            result.End = FlashEnd.Failed
            && result.Problem = "no answer to record 1 after 7 tries"
        @>

    test <@ records written = record 0 :: List.replicate 7 (record 1) @>
    test <@ not (List.contains ending written) @>

[<Fact>]
let ``a reader asking for the 32-bit family's blocks gets nothing more`` () =
    let answer i _ =
        [ status (if i = 1 then BootStatus.TakenBlocks else BootStatus.Taken) ]

    let result, written, _, _ = flashed (Bootloader answer)
    test <@ result.End = FlashEnd.Failed @>
    test <@ written = [ version; enter; record 0; record 1 ] @>

[<Fact>]
let ``stop ends between records, without the end`` () =
    use stop = new Threading.CancellationTokenSource()

    let onReport (p: FlashProgress) =
        if p.Stage = FlashStage.Send && p.Sent = 2 then
            stop.Cancel()

    let run, link, _, _ = flash (Bootloader everyRecordTaken) false onReport stop.Token
    test <@ run.Result.End = FlashEnd.Stopped @>
    test <@ link.Written = [ version; enter; record 0; record 1 ] @>

[<Fact>]
let ``another reader is refused before anything but 28 goes out`` () =
    let other = [ replyFrame 0x28uy 0x55uy (hex "1D 07 01 04") ]

    let run, link, _, reports =
        flash (Bootloader(everyRecordTaken, versionReply = other)) false ignore Threading.CancellationToken.None

    let e =
        Assert.ThrowsAny<DeviceException>(fun () -> run.GetAwaiter().GetResult() |> ignore)

    test <@ e.Code = ErrorCode.ReaderChanged @>
    test <@ link.Written = [ version ] && reports.Count = 0 @>

[<Fact>]
let ``a reader that refuses to enter update mode gets no record`` () =
    let result, written, _, reports =
        flashed (Bootloader(everyRecordTaken, enterStatus = 0x02uy))

    test
        <@
            result.End = FlashEnd.Failed
            && result.Problem = "the reader refused to enter update mode (status 02)"
        @>

    test <@ written = [ version; enter ] @>
    test <@ reports |> List.map _.Stage = [ FlashStage.EnterUpdateMode ] @>

[<Fact>]
let ``a refused end of programming fails the update`` () =
    let result, written, _, _ =
        flashed (Bootloader(everyRecordTaken, finish = [ status BootStatus.Refused ]))

    test <@ result.End = FlashEnd.Failed @>
    test <@ result.Problem = "the reader answered the end of programming with status 02" @>
    test <@ List.last written = ending @>

[<Fact>]
let ``resuming, a reader silent in normal mode gets 28 once, then the records without E0`` () =
    let run, link, _, _ =
        flash (Bootloader(everyRecordTaken, inUpdateMode = true)) true ignore Threading.CancellationToken.None

    test <@ run.Result.End = FlashEnd.Done @>
    test <@ link.Written = [ version; record 0; record 1; record 2; record 3; ending ] @>

[<Fact>]
let ``not resuming, a reader silent in normal mode is not sent a write`` () =
    let run, link, _, reports =
        flash (Bootloader(everyRecordTaken, inUpdateMode = true)) false ignore Threading.CancellationToken.None

    let e =
        Assert.ThrowsAny<DeviceException>(fun () -> run.GetAwaiter().GetResult() |> ignore)

    test <@ e.Code = ErrorCode.NoReply @>
    test <@ link.Written |> List.forall ((=) version) && reports.Count = 0 @>

[<Fact>]
let ``an image for another product is refused before anything is sent`` () =
    let other =
        romImage "MIIimfi(1-65535) /bild 15:06 15.08.23 /code 15:10 15.08.23"B Rom.OldRecord

    let time = FakeTimeProvider()
    let link = FakeLink(time, (Bootloader everyRecordTaken).Respond)
    let session = Session(link, MemoryTrafficLog(), time, SessionOptions.Default)

    raises<ArgumentException>
        <@
            (OldTypeFlasher(time) :> IFlasher)
                .FlashAsync(
                    Reader(session),
                    Cpz2.info,
                    other,
                    false,
                    Progress<FlashProgress>(),
                    Threading.CancellationToken.None
                )
        @>

    test <@ link.Written.IsEmpty @>

[<Fact>]
let ``E0 goes out only once EnterUpdateMode is reported`` () =
    let before = ref []

    let run, _, _, _ =
        flashOn
            (MemoryTrafficLog())
            (Bootloader everyRecordTaken)
            false
            (fun link p ->
                if p.Stage = FlashStage.EnterUpdateMode then
                    before.Value <- link.Written)
            Threading.CancellationToken.None

    test <@ run.Result.End = FlashEnd.Done @>
    test <@ before.Value = [ version ] @>

[<Fact>]
let ``bytes after an answer are dropped before the next record, not taken as its answer`` () =
    let twice = Array.append (status BootStatus.Taken) (status BootStatus.Taken)

    let answer i n =
        match i, n with
        | 0, _ -> [ twice ]
        | 1, 1 -> [ status BootStatus.Refused ]
        | _ -> [ status BootStatus.Taken ]

    let result, written, log, _ = flashed (Bootloader answer)

    let stale =
        log.Entries
        |> Array.filter (fun e -> e.Note = "stale, discarded")
        |> Array.map _.Hex

    test <@ result.End = FlashEnd.Done @>
    test <@ records written = [ record 0; record 1; record 1; record 2; record 3 ] @>
    test <@ stale = [| Hex.format (status BootStatus.Taken) |] @>

[<Fact>]
let ``an answer that arrives in two parts is one answer`` () =
    let ab = status BootStatus.Taken
    let result, written, _, _ = flashed (Bootloader(fun _ _ -> [ ab[0..1]; ab[2..3] ]))
    test <@ result.End = FlashEnd.Done @>
    test <@ records written = [ record 0; record 1; record 2; record 3 ] @>

[<Fact>]
let ``E0 without an answer, or with a broken one, goes on to the records and is not sent again`` () =
    let broken = corrupt (replyFrame 0xE0uy 0x55uy [||])

    for reply in [ []; [ broken ] ] do
        let result, written, log, _ =
            flashed (Bootloader(everyRecordTaken, enterReply = reply))

        let noted =
            log.Entries |> Array.exists (fun e -> e.Note.StartsWith "E0 got no answer")

        test <@ result.End = FlashEnd.Done @>
        test <@ written = [ version; enter; record 0; record 1; record 2; record 3; ending ] @>
        test <@ noted @>

[<Fact>]
let ``a link lost during the records ends the update as LinkLost, without the end`` () =
    let unplug (link: FakeLink) = link.Unplug()

    let failWrites (link: FakeLink) =
        link.FailWrites(IO.IOException "the port is gone")

    let lose = [ unplug; failWrites ]

    for cut in lose do
        let run, link, _, _ =
            flashOn
                (MemoryTrafficLog())
                (Bootloader everyRecordTaken)
                false
                (fun link p ->
                    if p.Stage = FlashStage.Send && p.Sent = 2 then
                        cut link)
                Threading.CancellationToken.None

        let e =
            Assert.ThrowsAny<DeviceException>(fun () -> run.GetAwaiter().GetResult() |> ignore)

        test <@ e.Code = ErrorCode.LinkLost @>

        test
            <@
                records link.Written = [ record 0; record 1 ]
                && not (List.contains ending link.Written)
            @>

[<Fact>]
let ``a traffic log that stops between records ends the update before the next record goes out`` () =
    let log = ScriptedLog(fun _ _ -> ())

    let run, link, _, _ =
        flashOn
            log
            (Bootloader everyRecordTaken)
            false
            (fun _ p ->
                if p.Stage = FlashStage.Send && p.Sent = 2 then
                    log.Failure <- (IO.IOException "disk full" :> exn))
            Threading.CancellationToken.None

    raises<WriteNotRecordedException> <@ run.GetAwaiter().GetResult() @>
    test <@ link.Written = [ version; enter; record 0; record 1 ] @>

[<Fact>]
let ``a traffic log that throws as a record is logged ends the update before that record goes out`` () =
    let log =
        ScriptedLog(fun _ entry ->
            if entry.Direction = TrafficDirection.Tx && entry.Note.StartsWith "record 3 of " then
                invalidOp "a bug in the log")

    let run, link, _, _ =
        flashOn log (Bootloader everyRecordTaken) false (fun _ _ -> ()) Threading.CancellationToken.None

    let e =
        Assert.Throws<WriteNotRecordedException>(fun () -> run.GetAwaiter().GetResult() |> ignore)

    let inner = e.InnerException

    test
        <@
            link.Written = [ version; enter; record 0; record 1 ]
            && inner :? InvalidOperationException
        @>

[<Fact>]
let ``a traffic log already stopped refuses the update after 28, with nothing reported`` () =
    let log = FailedTrafficLog(IO.IOException "disk full")

    let run, link, _, reports =
        flashOn log (Bootloader everyRecordTaken) false (fun _ _ -> ()) Threading.CancellationToken.None

    raises<WriteNotRecordedException> <@ run.GetAwaiter().GetResult() @>
    test <@ link.Written = [ version ] && reports.Count = 0 @>

[<Fact>]
let ``ASK1 after a record is read whole and stops the update`` () =
    let ask = "ASK1???000"B

    let result, written, log, _ =
        flashed (Bootloader(fun i _ -> if i = 1 then [ ask ] else [ status BootStatus.Taken ]))

    let answers =
        log.Entries
        |> Array.filter (fun e -> e.Direction = TrafficDirection.Rx)
        |> Array.map _.Hex

    test <@ result.Problem = "the reader asked for block 0 (ASK1 after record 1), which Gatesmith does not send" @>
    test <@ written = [ version; enter; record 0; record 1 ] @>
    test <@ Array.contains (Hex.format ask) answers @>

[<Fact>]
let ``an end of programming without an answer fails, and E1 is not sent again`` () =
    let result, written, _, _ = flashed (Bootloader(everyRecordTaken, finish = []))
    test <@ result.Problem = "no answer to the end of programming" @>
    test <@ written |> List.filter ((=) ending) |> List.length = 1 @>

[<Fact>]
let ``after the end the new firmware gets 4 s before the reader is read, and stop does not cut it short`` () =
    // TESTPLAN L7: a read 3.9 s after E1's answer was answered. E1 is read 420 ms after Restart (20 + 400 ms).
    for stopAtRestart in [ false; true ] do
        use stop = new Threading.CancellationTokenSource()
        let restartAt = ref DateTimeOffset.MinValue

        let onReport (link: FakeLink) (p: FlashProgress) =
            if p.Stage = FlashStage.Restart then
                restartAt.Value <- link.Time.GetUtcNow()

                if stopAtRestart then
                    stop.Cancel()

        let run, link, _, _ =
            flashOn (MemoryTrafficLog()) (Bootloader everyRecordTaken) false onReport stop.Token

        let result = run.Result
        let waited = (link.Time.GetUtcNow() - restartAt.Value).TotalMilliseconds
        test <@ result.End = FlashEnd.Done && List.last link.Written = ending @>
        test <@ waited = 4420. @>

[<Fact>]
let ``stop once every record was taken still sends the end`` () =
    use stop = new Threading.CancellationTokenSource()

    let onReport (p: FlashProgress) =
        if p.Stage = FlashStage.Send && p.Sent = 4 then
            stop.Cancel()

    let run, link, _, _ = flash (Bootloader everyRecordTaken) false onReport stop.Token
    test <@ run.Result.End = FlashEnd.Done @>
    test <@ List.last link.Written = ending @>

[<Fact>]
let ``resuming, a reader whose answer to 28 is broken or cut short gets the records`` () =
    for reply in [ corrupt Cpz2.version; Cpz2.version[0..5] ] do
        let run, link, _, _ =
            flash
                (Bootloader(everyRecordTaken, inUpdateMode = true, normalInUpdateMode = [ reply ]))
                true
                ignore
                Threading.CancellationToken.None

        test <@ run.Result.End = FlashEnd.Done @>
        test <@ link.Written = [ version; record 0; record 1; record 2; record 3; ending ] @>

[<Fact>]
let ``a reader that refuses the version request is not taken for another reader`` () =
    let refused = [ replyFrame 0x28uy 0x02uy [||] ]

    let run, link, _, _ =
        flash (Bootloader(everyRecordTaken, versionReply = refused)) false ignore Threading.CancellationToken.None

    let e =
        Assert.ThrowsAny<DeviceException>(fun () -> run.GetAwaiter().GetResult() |> ignore)

    test <@ e.Code = ErrorCode.DeviceStatus && link.Written = [ version ] @>

[<Fact>]
let ``a bootloader exchange refuses a request frame, not a block that starts as one`` () =
    let s, link, _, _ = session (fun _ -> [])
    let block = Array.init 263 (fun i -> if i = 0 then 0x02uy else byte i)

    raises<ArgumentException> <@ s.BootExchangeAsync(Requests.version (), "", "", TimeSpan.Zero) @>
    test <@ link.Written.IsEmpty @>

    s.BootExchangeAsync(block, "", "", TimeSpan.Zero).Wait()
    test <@ link.Written = [ Hex.format block ] @>