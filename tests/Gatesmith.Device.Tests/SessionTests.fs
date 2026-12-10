/// One request, one reply: framing over chunks, timeouts, resync, logging and masking.
module Gatesmith.Device.Tests.SessionTests

open System
open System.Threading
open System.Threading.Tasks
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink

let private ct = CancellationToken.None

/// Runs a transaction expected to fail and returns its error code.
let private failure (s: Session) request =
    task {
        try
            let! _ = s.TransactAsync(request, ct)
            return None
        with :? DeviceException as e ->
            return Some e.Code
    }

let private notes (log: MemoryTrafficLog) =
    log.Entries |> Array.map (fun e -> e.Direction, e.Note) |> List.ofArray

[<Fact>]
let ``a whole reply comes back, and the log has tx then rx`` () =
    task {
        let s, link, log, _ = session (byCommand [ Command.Version, [ Cpz2.version ] ])
        let! r = s.TransactAsync(Requests.version (), ct)
        test <@ r.IsOk && Hex.format r.Data = "1C 07 01 04" @>
        test <@ link.Written = [ "02 07 07 28 00 38 00" ] @>
        test <@ notes log = [ "tx", ""; "rx", "" ] @>
    }

[<Fact>]
let ``a reply split into single bytes is reassembled`` () =
    task {
        let bytes = Cpz2.version |> Array.map (fun b -> [| b |]) |> List.ofArray
        let s, _, _, _ = session (byCommand [ Command.Version, bytes ])
        let! r = s.TransactAsync(Requests.version (), ct)
        test <@ r.Raw = Cpz2.version @>
    }

[<Fact>]
let ``garbage before the reply is skipped and logged`` () =
    task {
        let s, _, log, _ =
            session (byCommand [ Command.Version, [ hex "FF 00"; Cpz2.version ] ])

        let! r = s.TransactAsync(Requests.version (), ct)
        test <@ r.IsOk @>
        test <@ notes log = [ "tx", ""; "rx", "not a frame, skipped"; "rx", "" ] @>
    }

[<Fact>]
let ``silence gives NoReply after 2 s, then a drain`` () =
    task {
        let s, _, _, time = session (fun _ -> [])
        let start = time.GetUtcNow()
        let! code = failure s (Requests.version ())
        test <@ code = Some ErrorCode.NoReply @>
        test <@ time.GetUtcNow() - start = TimeSpan.FromMilliseconds 2150. @>
    }

[<Fact>]
let ``a reply that stops halfway is Incomplete`` () =
    task {
        let s, _, log, _ = session (byCommand [ Command.Version, [ Cpz2.version[0..5] ] ])
        let! code = failure s (Requests.version ())
        test <@ code = Some ErrorCode.Incomplete @>
        test <@ notes log |> List.last = ("rx", "partial, discarded") @>
    }

[<Fact>]
let ``a bad checksum fails the exchange and is logged once`` () =
    task {
        let broken = Array.copy Cpz2.version
        broken[broken.Length - 1] <- 0x01uy
        let s, _, log, _ = session (byCommand [ Command.Version, [ broken ] ])
        let! code = failure s (Requests.version ())
        test <@ code = Some ErrorCode.BadChecksum @>
        test <@ notes log = [ "tx", ""; "rx", "bad checksum" ] @>
    }

[<Fact>]
let ``stale bytes are discarded before sending`` () =
    task {
        let s, link, log, _ = session (byCommand [ Command.Version, [ Cpz2.version ] ])
        link.Push(hex "55 AA")
        let! r = s.TransactAsync(Requests.version (), ct)
        test <@ r.IsOk @>
        test <@ notes log = [ "rx", "discarded"; "tx", ""; "rx", "" ] @>
    }

[<Fact>]
let ``a mismatched echo is accepted with a note`` () =
    task {
        let s, _, log, _ = session (fun _ -> [ Cpz2.version ])
        let! r = s.TransactAsync(Requests.readParams (), ct)
        test <@ r.Command = Command.Version @>
        test <@ notes log |> List.last = ("rx", "echo 28 differs from 2A") @>
    }

[<Fact>]
let ``5E key bytes never reach the log, even in a broken reply`` () =
    task {
        let key = hex "A0 A1 A2 A3 A4 A5"
        let good = replyFrame Command.ReadKeySlot 0x55uy key
        let s, _, log, _ = session (byCommand [ Command.ReadKeySlot, [ good ] ])
        let! r = s.TransactAsync(Requests.readKeySlot 0, ct)
        test <@ r.Data = key @>

        let broken = Array.copy good
        broken[broken.Length - 1] <- broken[broken.Length - 1] ^^^ 0xFFuy
        let s2, _, log2, _ = session (byCommand [ Command.ReadKeySlot, [ broken ] ])
        let! _ = failure s2 (Requests.readKeySlot 0)

        let logged =
            Array.append log.Entries log2.Entries
            |> Array.filter (fun e -> e.Direction = "rx")
            |> Array.map _.Hex

        test <@ logged.Length = 2 && logged |> Array.forall (fun h -> not (h.Contains "A0")) @>
    }

[<Fact>]
let ``an unplugged converter surfaces as LinkLost`` () =
    task {
        let s, link, _, _ = session (fun _ -> [])
        link.Unplug()
        let! code = failure s (Requests.version ())
        test <@ code = Some ErrorCode.LinkLost @>
    }

[<Fact>]
let ``two exchanges at once are refused`` () =
    task {
        let gate = TaskCompletionSource()

        let slow =
            { new ILink with
                member _.Name = "slow"
                member _.WriteAsync(_, _) = gate.Task
                member _.ReadAsync(_, _, _) = Task.FromResult 0
                member _.DisposeAsync() = ValueTask.CompletedTask
            }

        let s = Session(slow, NullTrafficLog())
        let first = s.TransactAsync(Requests.version (), ct)
        raises<InvalidOperationException> <@ s.TransactAsync(Requests.version (), ct) @>
        gate.SetException(DeviceException(ErrorCode.LinkLost, "done"))
        let! _ = Assert.ThrowsAsync<DeviceException>(fun () -> first :> Task)
        ()
    }

[<Fact>]
let ``a read with no reply is sent once more under the default options`` () =
    task {
        let time = Microsoft.Extensions.Time.Testing.FakeTimeProvider()
        let mutable calls = 0

        let respond (_: byte[]) =
            calls <- calls + 1
            if calls = 1 then [] else [ Cpz2.version ]

        let link = FakeLink(time, respond)
        let log = MemoryTrafficLog()
        let s = Session(link, log, time, SessionOptions.Default)
        let! r = s.TransactAsync(Requests.version (), ct)
        test <@ r.IsOk && link.Written.Length = 2 @>

        test
            <@
                notes log
                |> List.contains ("note", "no reply; read-only request, sending it again")
            @>
    }

[<Fact>]
let ``a write with no reply is never sent again and is WriteUnconfirmed`` () =
    task {
        let time = Microsoft.Extensions.Time.Testing.FakeTimeProvider()
        let link = FakeLink(time, (fun _ -> []))
        let s = Session(link, NullTrafficLog(), time, SessionOptions.Default)
        let! code = failure s (Requests.restart ())
        test <@ code = Some ErrorCode.WriteUnconfirmed && link.Written.Length = 1 @>
    }

[<Fact>]
let ``5F and unknown commands are refused before anything reaches the link`` () =
    let s, link, _, _ = session (fun _ -> [])
    raises<InvalidOperationException> <@ s.TransactAsync(Frame.request 0x5Fuy [| 0uy; 0uy |], ct) @>
    raises<InvalidOperationException> <@ s.TransactAsync(Frame.request 0x77uy [||], ct) @>
    test <@ link.Written = [] @>

[<Fact>]
let ``a late 5E reply in another exchange is masked and not taken as its reply`` () =
    task {
        let late = replyFrame Command.ReadKeySlot 0x55uy (hex "C0 DE BE EF 13 37")

        let s, _, log, _ =
            session (fun request ->
                if request[3] = Command.Version then
                    [ late; Cpz2.version ]
                else
                    [])

        let! _ = failure s (Requests.readKeySlot 0)
        let! r = s.TransactAsync(Requests.version (), ct)
        let logged = log.Entries |> Array.map _.Hex
        test <@ r.Command = Command.Version @>

        test
            <@
                logged
                |> Array.forall (fun h -> not (h.Contains "DE BE") && not (h.Contains "EF 13"))
            @>
    }

[<Fact>]
let ``bytes left over from a 5E exchange are masked in later exchanges`` () =
    task {
        let s, _, log, _ =
            session (fun request ->
                if request[3] = Command.Version then
                    [ hex "A1 A2 A3 A4 A5 98 04"; Cpz2.version ]
                else
                    [])

        let! _ = failure s (Requests.readKeySlot 0)
        let! _ = s.TransactAsync(Requests.version (), ct)
        test <@ log.Entries |> Array.forall (fun e -> not (e.Hex.Contains "A2 A3")) @>
    }

[<Fact>]
let ``a bad checksum on a write's reply is WriteUnconfirmed, sent once`` () =
    task {
        let bad = replyFrame Command.Restart 0x55uy [||]
        bad[bad.Length - 1] <- bad[bad.Length - 1] ^^^ 0xFFuy
        let s, link, _, _ = session (byCommand [ Command.Restart, [ bad ] ])
        let! code = failure s (Requests.restart ())
        test <@ code = Some ErrorCode.WriteUnconfirmed && link.Written.Length = 1 @>
    }

[<Fact>]
let ``a link lost after a write was sent is WriteUnconfirmed`` () =
    task {
        let unplug = ref ignore

        let s, link, _, _ =
            session (fun _ ->
                unplug.Value()
                [])

        unplug.Value <- fun () -> link.Unplug()
        let! code = failure s (Requests.restart ())
        test <@ code = Some ErrorCode.WriteUnconfirmed && link.Written.Length = 1 @>
    }

[<Fact>]
let ``a write cancelled before sending sends nothing`` () =
    task {
        let s, link, _, _ = session (fun _ -> [])
        use cts = new CancellationTokenSource()
        cts.Cancel()

        let! _ =
            Assert.ThrowsAnyAsync<OperationCanceledException>(fun () -> s.TransactAsync(Requests.restart (), cts.Token))

        test <@ link.Written = [] @>
    }

[<Fact>]
let ``a read that got no reply is tried again once with the default options`` () =
    task {
        let time = Microsoft.Extensions.Time.Testing.FakeTimeProvider()
        let attempts = ref 0

        let link =
            FakeLink(
                time,
                fun _ ->
                    attempts.Value <- attempts.Value + 1
                    if attempts.Value = 1 then [] else [ Cpz2.version ]
            )

        let s = Session(link, NullTrafficLog(), time, SessionOptions.Default)
        let! r = s.TransactAsync(Requests.version (), ct)
        test <@ r.IsOk && link.Written.Length = 2 @>
    }

[<Fact>]
let ``a read that never answers gives up after its one retry`` () =
    task {
        let time = Microsoft.Extensions.Time.Testing.FakeTimeProvider()
        let link = FakeLink(time, (fun _ -> []))
        let s = Session(link, NullTrafficLog(), time, SessionOptions.Default)
        let! code = failure s (Requests.version ())
        test <@ code = Some ErrorCode.NoReply && link.Written.Length = 2 @>
    }

[<Fact>]
let ``cancelling after a write went out still waits for its reply`` () =
    task {
        use cts = new CancellationTokenSource()
        let ok = Frame.build FrameType.Normal Command.Restart [| 0x55uy |]

        let s, link, _, _ =
            session (fun _ ->
                cts.Cancel()
                [ ok ])

        let! r = s.TransactAsync(Requests.restart (), cts.Token)
        test <@ r.IsOk && link.Written.Length = 1 @>
    }

[<Fact>]
let ``a port error that is not a DeviceException while sending a write is WriteUnconfirmed`` () =
    task {
        let s, link, _, _ = session (fun _ -> [])
        link.FailWrites(UnauthorizedAccessException "port gone")
        let! code = failure s (Requests.restart ())
        test <@ code = Some ErrorCode.WriteUnconfirmed @>
    }

[<Fact>]
let ``a port error that is not a DeviceException while sending a read is LinkLost`` () =
    task {
        let s, link, _, _ = session (fun _ -> [])
        link.FailWrites(OperationCanceledException "aborted I/O")
        let! code = failure s (Requests.version ())
        test <@ code = Some ErrorCode.LinkLost @>
    }

[<Fact>]
let ``a log that stopped working does not stop an exchange`` () =
    task {
        let link =
            FakeLink(Microsoft.Extensions.Time.Testing.FakeTimeProvider(), (fun _ -> [ Cpz2.version ]))

        use log =
            new JsonlTrafficLog(new TrafficLogTests.FailingStream(1), "x.jsonl", Map.empty)

        let s =
            Session(link, log, Microsoft.Extensions.Time.Testing.FakeTimeProvider(), SessionOptions.NoRetries)

        let! r = s.TransactAsync(Requests.version (), ct)
        let failure = log.Failure
        test <@ r.IsOk && not (isNull failure) @>
    }

[<Fact>]
let ``a bug on the read path keeps its type instead of becoming LinkLost`` () =
    task {
        let s, link, _, _ = session (fun _ -> [])
        link.FailWrites(IndexOutOfRangeException "bug")

        let! _ =
            Assert.ThrowsAsync<IndexOutOfRangeException>(fun () -> s.TransactAsync(Requests.version (), ct) :> _)

        ()
    }

[<Fact>]
let ``a write is not sent once the JSONL log stopped working`` () =
    task {
        let time = Microsoft.Extensions.Time.Testing.FakeTimeProvider()
        let link = FakeLink(time, (fun _ -> [ replyFrame Command.Restart 0x55uy [||] ]))

        use log =
            new JsonlTrafficLog(new TrafficLogTests.FailingStream(1), "x.jsonl", Map.empty)

        let s = Session(link, log, time, SessionOptions.NoRetries)
        s.Note "this line fails"

        let! _ =
            Assert.ThrowsAsync<InvalidOperationException>(fun () -> s.TransactAsync(Requests.restart (), ct) :> _)

        test <@ link.Written = [] @>
    }