/// A parameters card on a Z-2 desktop reader (B §5.5): its 1F codes, each once, in order, up to the first refusal.
module Gatesmith.Device.Tests.ParametersCardTests

open System
open System.IO
open System.Threading
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink
open Microsoft.Extensions.Time.Testing

let private ct = CancellationToken.None
let private ok = replyFrame Command.Z2FilterCode Status.Ok [||]

/// MF3 and OTP 1 off: 01 04 11 08 0D 13 19 17, the codes a card took on hardware (B §2.1).
let private card =
    { FilterSet.Default with
        Otp1 = false
        Mf3 = false
    }

/// A Z-2 that answers 28, and the n-th 1F (from 1) with `answer n`.
let private z2Answering (answer: int -> byte[] list) =
    let mutable n = 0

    fun (request: byte[]) ->
        if request[3] = Command.Version then
            [ Z2.version ]
        elif request[3] = Command.Z2FilterCode then
            n <- n + 1
            answer n
        else
            []

let private codesOf (link: FakeLink) =
    link.WrittenWith Command.Z2FilterCode |> List.map (fun f -> f.Split(' ')[4])

/// A traffic log that runs `hook` on each 1F reply it logs (once the session has read it); `Memory` keeps every line.
let private onReply hook =
    ScriptedLog(fun log entry ->
        if isLine TrafficDirection.Rx Command.Z2FilterCode entry then
            hook log)

/// A session (with its link and log) on a Z-2 that takes every code; `act` changes the link as each 1F reply is
/// logged.
let private onReplyLink (act: FakeLink -> unit) =
    let time = FakeTimeProvider()
    let link = FakeLink(time, z2Answering (fun _ -> [ ok ]))
    let log = onReply (fun _ -> act link)
    Session(link, log, time, SessionOptions.NoRetries), link, log

[<Fact>]
let ``every code accepted: 28, then each code once and in order; the Z-2 waits for a card`` () =
    task {
        let s, link, _, _ = session (z2Answering (fun _ -> [ ok ]))
        let! r = Reader(s).ArmParametersCardAsync(Z2.info, card, ct)
        let refused = r.RefusedCode.HasValue

        test <@ link.Written.Head = "02 07 07 28 00 38 00" @>
        test <@ codesOf link = [ "01"; "04"; "11"; "08"; "0D"; "13"; "19"; "17" ] @>

        test
            <@
                r.Armed
                && r.Outcome = WriteOutcome.Applied
                && not r.NeedsObjectCard
                && not refused
            @>

        test <@ r.Sent |> Array.map Hex.format |> List.ofArray = link.WrittenWith Command.Z2FilterCode @>
    }

[<Fact>]
let ``status 20 on the first code: nothing more is sent, and the Z-2 needs its Object card (hardware)`` () =
    task {
        let s, link, _, _ =
            session (z2Answering (fun _ -> [ replyFrame Command.Z2FilterCode Status.CardMustBeRegistered [||] ]))

        let! r = Reader(s).ArmParametersCardAsync(Z2.info, card, ct)
        let refused = r.RefusedCode.GetValueOrDefault()

        test <@ codesOf link = [ "01" ] @>
        test <@ r.NeedsObjectCard && r.Accepted = 0 && r.Outcome = WriteOutcome.Refused @>
        test <@ refused = 0x01uy && r.Sent.Length = 1 @>
    }

[<Fact>]
let ``a later code refused stops the list: whether the Z-2 waits is not known`` () =
    task {
        let refusedThird =
            z2Answering (fun n ->
                [
                    (if n = 3 then
                         replyFrame Command.Z2FilterCode 0x02uy [||]
                     else
                         ok)
                ])

        let s, link, _, _ = session refusedThird
        let! r = Reader(s).ArmParametersCardAsync(Z2.info, card, ct)
        let refused = r.RefusedCode.GetValueOrDefault()

        test <@ codesOf link = [ "01"; "04"; "11" ] @>

        test
            <@
                r.Accepted = 2
                && r.Outcome = WriteOutcome.RefusedUnchecked
                && not r.NeedsObjectCard
                && refused = 0x11uy
                && r.Sent.Length = 3
            @>
    }

[<Fact>]
let ``no reply to a code: WriteUnconfirmed, saying how many went through, and that code is not sent again`` () =
    task {
        let s, link =
            sessionWith
                SessionOptions.Default
                (MemoryTrafficLog())
                (z2Answering (fun n -> if n = 2 then [] else [ ok ]))

        let! e =
            Assert.ThrowsAsync<ParametersCardUnconfirmedException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        test <@ e.Code = ErrorCode.WriteUnconfirmed && codesOf link = [ "01"; "04" ] @>
        test <@ e.Message.StartsWith "1 of 8 codes accepted" @>
        test <@ e.Sent = (FilterWrite.cardFrames card)[..1] @>
    }

[<Fact>]
let ``no reply to the first code: WriteUnconfirmed too`` () =
    task {
        let s, link, _, _ = session (z2Answering (fun _ -> []))

        let! e =
            Assert.ThrowsAsync<ParametersCardUnconfirmedException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        test <@ e.Code = ErrorCode.WriteUnconfirmed && codesOf link = [ "01" ] @>
        test <@ e.Sent = (FilterWrite.cardFrames card)[..0] @>
    }

[<Fact>]
let ``the link lost between two codes: WriteUnconfirmed, as the first went out`` () =
    task {
        let s, l, log = onReplyLink _.Unplug()

        let! e =
            Assert.ThrowsAsync<ParametersCardUnconfirmedException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        let bug = bugNoted log.Memory ""
        test <@ e.Code = ErrorCode.WriteUnconfirmed && codesOf l = [ "01" ] && not bug @>
        test <@ e.Message = "1 of 8 codes accepted, then nothing more was sent: fake was disconnected" @>
        test <@ e.Sent = (FilterWrite.cardFrames card)[..0] @>
    }

[<Fact>]
let ``a port error the link lets through before the second code is a bug: logged whole, told by its message`` () =
    task {
        let s, l, log = onReplyLink _.FailReads(IOException "port gone")

        let! e =
            Assert.ThrowsAsync<ParametersCardUnconfirmedException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        let noted = bugNoted log.Memory "System.IO.IOException: port gone"
        test <@ e.Message = "1 of 8 codes accepted, then nothing more was sent: port gone" @>
        test <@ codesOf l = [ "01" ] && noted @>
    }

[<Fact>]
let ``a log that throws as the second code is logged: WriteUnconfirmed, the first code sent, no more writes`` () =
    task {
        // Throws as a code is logged once a reply came: the second one.
        let log =
            ScriptedLog(fun log entry ->
                if
                    isLine TrafficDirection.Tx Command.Z2FilterCode entry
                    && log.Memory.Entries
                       |> Array.exists (isLine TrafficDirection.Rx Command.Z2FilterCode)
                then
                    invalidOp "a bug")

        let s, link =
            sessionWith SessionOptions.NoRetries log (z2Answering (fun _ -> [ ok ]))

        let! e =
            Assert.ThrowsAsync<ParametersCardUnconfirmedException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        let failure = s.LogFailure
        test <@ e.Code = ErrorCode.WriteUnconfirmed && codesOf link = [ "01" ] @>
        test <@ e.Sent = (FilterWrite.cardFrames card)[..0] @>
        test <@ e.Message.StartsWith "1 of 8 codes accepted, then nothing more was sent: the session's record" @>

        test
            <@
                e.InnerException :? WriteNotRecordedException
                && failure :? InvalidOperationException
            @>
    }

[<Fact>]
let ``a bug of the link as the second code goes out: WriteUnconfirmed, that code maybe sent, the bug logged whole`` () =
    task {
        let s, l, log = onReplyLink _.FailWrites(InvalidOperationException "a bug")

        let! e =
            Assert.ThrowsAsync<ParametersCardUnconfirmedException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        let noted = bugNoted log.Memory "System.InvalidOperationException: a bug"
        test <@ e.Code = ErrorCode.WriteUnconfirmed && codesOf l = [ "01" ] @>
        test <@ e.Sent = (FilterWrite.cardFrames card)[..1] @>
        test <@ noted @>
    }

[<Fact>]
let ``a bug of the link before the second code goes out: WriteUnconfirmed, the first code sent, the bug logged whole``
    ()
    =
    task {
        let s, l, log = onReplyLink _.FailReads(InvalidOperationException "a bug")

        let! e =
            Assert.ThrowsAsync<ParametersCardUnconfirmedException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        let noted = bugNoted log.Memory "System.InvalidOperationException: a bug"
        test <@ e.Code = ErrorCode.WriteUnconfirmed && codesOf l = [ "01" ] @>
        test <@ e.Sent = (FilterWrite.cardFrames card)[..0] @>

        test <@ e.Message = "1 of 8 codes accepted, then nothing more was sent: InvalidOperationException: a bug" @>

        test <@ e.InnerException :? InvalidOperationException && noted @>
    }

[<Fact>]
let ``a traffic log that stops between two codes: WriteUnconfirmed, not "nothing sent"`` () =
    task {
        let log = onReply (fun log -> log.Failure <- IOException "disk full")

        let s, link =
            sessionWith SessionOptions.NoRetries log (z2Answering (fun _ -> [ ok ]))

        let! e =
            Assert.ThrowsAsync<ParametersCardUnconfirmedException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        test <@ e.Code = ErrorCode.WriteUnconfirmed && codesOf link = [ "01" ] @>
        test <@ e.Message.Contains "nothing more was sent" @>
        test <@ e.Sent = (FilterWrite.cardFrames card)[..0] @>
    }

[<Fact>]
let ``cancelled after the first code: the rest still go, so the Z-2 is not left with part of a list`` () =
    task {
        use cts = new CancellationTokenSource()
        let log = onReply (fun _ -> cts.Cancel())

        let s, link =
            sessionWith SessionOptions.NoRetries log (z2Answering (fun _ -> [ ok ]))

        let! r = Reader(s).ArmParametersCardAsync(Z2.info, card, cts.Token)

        test <@ r.Armed && codesOf link = [ "01"; "04"; "11"; "08"; "0D"; "13"; "19"; "17" ] @>
    }

[<Fact>]
let ``cancelled before the first code: nothing but 28 goes out`` () =
    task {
        use cts = new CancellationTokenSource()

        let s, link, _, _ =
            session (fun request ->
                if request[3] = Command.Version then
                    cts.Cancel()
                    [ Z2.version ]
                else
                    [ ok ])

        let! _ =
            Assert.ThrowsAnyAsync<OperationCanceledException>(fun () ->
                Reader(s).ArmParametersCardAsync(Z2.info, card, cts.Token) :> _)

        test <@ codesOf link = [] @>
    }

[<Fact>]
let ``another reader on the port: nothing but 28 is sent`` () =
    task {
        let other = replyFrame Command.Version Status.Ok (hex "05 06 00 0B")

        let s, link, _, _ =
            session (fun request -> if request[3] = Command.Version then [ other ] else [ ok ])

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () -> Reader(s).ArmParametersCardAsync(Z2.info, card, ct) :> _)

        test <@ e.Code = ErrorCode.ReaderChanged && link.Written = [ "02 07 07 28 00 38 00" ] @>
    }

[<Fact>]
let ``only a Z-2 makes parameters cards: nothing is sent to a CP-Z-2`` () =
    task {
        let s, link, _, _ = session (z2Answering (fun _ -> [ ok ]))

        let! _ =
            Assert.ThrowsAsync<InvalidOperationException>(fun () ->
                Reader(s).ArmParametersCardAsync(Cpz2.info, card, ct) :> _)

        test <@ link.Written = [] @>
    }

[<Fact>]
let ``a card carries only its own switches: one with the counter on sends nothing`` () =
    task {
        let s, link, _, _ = session (z2Answering (fun _ -> [ ok ]))

        let counted =
            { card with
                Counter = not FilterSet.Default.Counter
            }

        let! _ =
            Assert.ThrowsAsync<ArgumentException>(fun () -> Reader(s).ArmParametersCardAsync(Z2.info, counted, ct) :> _)

        test <@ link.Written = [] @>
    }