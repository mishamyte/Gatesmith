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
    log.Entries
    |> Array.map (fun e -> (string e.Direction).ToLowerInvariant(), e.Note)
    |> List.ofArray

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

        let broken = corrupt good
        let s2, _, log2, _ = session (byCommand [ Command.ReadKeySlot, [ broken ] ])
        let! _ = failure s2 (Requests.readKeySlot 0)

        let logged =
            Array.append log.Entries log2.Entries
            |> Array.filter (fun e -> e.Direction = TrafficDirection.Rx)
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
        let mutable calls = 0

        let respond (_: byte[]) =
            calls <- calls + 1
            if calls = 1 then [] else [ Cpz2.version ]

        let log = MemoryTrafficLog()
        let s, link = sessionWith SessionOptions.Default log respond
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
        let s, link = sessionWith SessionOptions.Default (NullTrafficLog()) (fun _ -> [])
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
        let bad = corrupt (replyFrame Command.Restart 0x55uy [||])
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
let ``a read that never answers gives up after its one retry`` () =
    task {
        let s, link = sessionWith SessionOptions.Default (NullTrafficLog()) (fun _ -> [])
        let! code = failure s (Requests.version ())
        test <@ code = Some ErrorCode.NoReply && link.Written.Length = 2 @>
    }

[<Fact>]
let ``a check is sent once and logs nothing of its own, answered or not`` () =
    task {
        let s, link, log, _ =
            session (byCommand [ Command.Version, [ hex "FF"; Cpz2.version ] ])

        let! r = s.CheckAsync(Requests.version (), ct)
        let silent, quietLink, quietLog, _ = session (fun _ -> [])

        let! code =
            task {
                try
                    let! _ = silent.CheckAsync(Requests.version (), ct)
                    return None
                with :? DeviceException as e ->
                    return Some e.Code
            }

        test <@ r.IsOk && link.Written.Length = 1 && log.Entries = [||] @>

        test
            <@
                code = Some ErrorCode.NoReply
                && quietLink.Written.Length = 1
                && quietLog.Entries = [||]
            @>
    }

[<Fact>]
let ``a check logs what earlier exchanges left, and refuses writes and key reads`` () =
    task {
        let s, _, log, _ =
            session (byCommand [ Command.Version, [ Cpz2.version; hex "AA" ] ])

        let! _ = s.TransactAsync(Requests.version (), ct)
        let! _ = s.CheckAsync(Requests.version (), ct)
        test <@ notes log = [ "tx", ""; "rx", ""; "rx", "discarded" ] @>
        let keys = Requests.readKeySlot 0
        let restart = Requests.restart ()
        raises<InvalidOperationException> <@ s.CheckAsync(keys, ct) @>
        raises<InvalidOperationException> <@ s.CheckAsync(restart, ct) @>
    }

[<Fact>]
let ``what a check left goes unlogged into the next check, and the next exchange logs it`` () =
    task {
        let s, _, log, _ =
            session (byCommand [ Command.Version, [ Cpz2.version; hex "AA" ] ])

        let! _ = s.CheckAsync(Requests.version (), ct)
        let! _ = s.CheckAsync(Requests.version (), ct)
        test <@ log.Entries = [||] @>
        let! _ = s.TransactAsync(Requests.version (), ct)
        test <@ notes log = [ "rx", "discarded"; "tx", ""; "rx", "" ] @>
    }

[<Fact>]
let ``cancelling after a write went out still waits for its reply`` () =
    task {
        use cts = new CancellationTokenSource()
        let ok = replyFrame Command.Restart 0x55uy [||]

        let s, link, _, _ =
            session (fun _ ->
                cts.Cancel()
                [ ok ])

        let! r = s.TransactAsync(Requests.restart (), cts.Token)
        test <@ r.IsOk && link.Written.Length = 1 @>
    }

[<Fact>]
let ``a port error that is not a DeviceException while sending a write is WriteUnconfirmed, and noted as a bug`` () =
    task {
        let s, link, log, _ = session (fun _ -> [])
        link.FailWrites(UnauthorizedAccessException "port gone")

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () -> s.TransactAsync(Requests.restart (), ct) :> _)

        let noted = bugNoted log "System.UnauthorizedAccessException: port gone"

        test
            <@
                e.Code = ErrorCode.WriteUnconfirmed
                && e.Message.EndsWith "(fake: port gone)"
                && noted
            @>
    }

[<Fact>]
let ``a log that stopped working does not stop an exchange`` () =
    task {
        use log =
            new JsonlTrafficLog(new TrafficLogTests.FailingStream(1), "x.jsonl", Map.empty)

        let s, _ = sessionWith SessionOptions.NoRetries log (fun _ -> [ Cpz2.version ])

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
let ``a bug on the write path is WriteUnconfirmed, and the traffic log keeps it whole`` () =
    task {
        let s, link, log, _ = session (fun _ -> [])
        link.FailWrites(IndexOutOfRangeException "bug")

        let! code = failure s (Requests.restart ())
        let noted = bugNoted log "System.IndexOutOfRangeException: bug"
        test <@ code = Some ErrorCode.WriteUnconfirmed && noted @>
    }

/// A log with a bug: it takes frames and throws at notes.
let private noteThrowing () =
    ScriptedLog(fun _ entry ->
        if entry.Direction = TrafficDirection.Note then
            invalidOp "a bug in the log")

[<Fact>]
let ``a bug on the write path is WriteUnconfirmed even when its note cannot be logged`` () =
    task {
        let s, link = sessionWith SessionOptions.NoRetries (noteThrowing ()) (fun _ -> [])
        link.FailWrites(IndexOutOfRangeException "bug")

        let! code = failure s (Requests.restart ())
        test <@ code = Some ErrorCode.WriteUnconfirmed @>
    }

[<Fact>]
let ``a log that throws stops the session's writes, as one that stopped does`` () =
    task {
        let s, link = sessionWith SessionOptions.NoRetries (noteThrowing ()) (fun _ -> [])

        s.Note "this line throws"

        let! _ =
            Assert.ThrowsAsync<WriteNotRecordedException>(fun () -> s.TransactAsync(Requests.restart (), ct) :> _)

        let failure = s.LogFailure
        test <@ link.Written = [] && failure :? InvalidOperationException @>
    }

[<Fact>]
let ``once the log threw, the session writes no more lines into it, and reads still go`` () =
    task {
        let log =
            ScriptedLog(fun _ entry ->
                if entry.Note = "the log fails here" then
                    invalidOp "a bug in the log")

        let s, _ = sessionWith SessionOptions.NoRetries log (fun _ -> [ Cpz2.version ])

        s.Note "the log fails here"
        s.Note "not written"
        let! r = s.TransactAsync(Requests.version (), ct)
        let failure = s.LogFailure
        test <@ r.IsOk && log.Memory.Entries = [||] && failure :? InvalidOperationException @>
    }

[<Fact>]
let ``a bug whose message cannot be read is noted piece by piece, and the write is still WriteUnconfirmed`` () =
    task {
        let s, link, log, _ = session (fun _ -> [])
        link.FailWrites(Untellable())

        let! code = failure s (Requests.restart ())
        let noted = bugNoted log untellableWhole
        test <@ code = Some ErrorCode.WriteUnconfirmed && noted @>
    }

[<Fact>]
let ``a write is not sent once the JSONL log stopped working`` () =
    task {
        use log =
            new JsonlTrafficLog(new TrafficLogTests.FailingStream(1), "x.jsonl", Map.empty)

        let s, link =
            sessionWith SessionOptions.NoRetries log (fun _ -> [ replyFrame Command.Restart 0x55uy [||] ])

        s.Note "this line fails"

        let! _ =
            Assert.ThrowsAsync<WriteNotRecordedException>(fun () -> s.TransactAsync(Requests.restart (), ct) :> _)

        test <@ link.Written = [] @>
    }

[<Fact>]
let ``a write whose own tx line cannot be logged is not sent`` () =
    task {
        use log =
            new JsonlTrafficLog(new TrafficLogTests.FailingStream(1), "x.jsonl", Map.empty)

        let s, link = sessionWith SessionOptions.NoRetries log (fun _ -> [])

        let! _ =
            Assert.ThrowsAsync<WriteNotRecordedException>(fun () -> s.TransactAsync(Requests.restart (), ct) :> _)

        test <@ link.Written = [] @>
    }