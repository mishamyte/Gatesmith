/// A scripted link on fake time: replies come from a function of the request, silence advances the clock.
module Gatesmith.Device.Tests.FakeLink

open System
open System.Collections.Generic
open System.Threading.Tasks
open Microsoft.Extensions.Time.Testing
open Gatesmith.Protocol
open Gatesmith.Device

let hex (s: string) = Hex.parse s

/// A reply frame: 02 07 LEN CMD STATUS DATA… SUM16.
let replyFrame (cmd: byte) (status: byte) (data: byte[]) =
    Frame.build FrameType.Normal cmd (Array.append [| status |] data)

/// CP-Z-2 MF-I 1.7.28, as captured on hardware (tests/fixtures/captures/cpz2-mfi-1.7.28).
module Cpz2 =
    let version = hex "02 07 0B 28 55 1C 07 01 04 B9 00"
    let parameters = replyFrame Command.ReadParams 0x55uy (hex "01 00 00 00 A6")

    let filters =
        replyFrame
            Command.ReadFilters
            0x55uy
            (hex "AA 55 01 04 00 00 60 54 02 02 FE 7F FE 7F 22 CE 20 36 00 00 00 00 00 00 00 00 00 00 00 00 00 50")

    let keyRefused = hex "02 07 07 5E 02 70 00"
    let info = (DeviceInfo.tryDecode (hex "1C 07 01 04")).Value

/// Z2USB-MF 0.6.5, the user's Z-2 desktop reader (hardware, SPEC §8 row 25).
module Z2 =
    let version = replyFrame Command.Version Status.Ok (hex "05 06 00 0A")
    let info = (DeviceInfo.tryDecode (hex "05 06 00 0A")).Value

[<Sealed>]
type FakeLink(time: FakeTimeProvider, respond: byte[] -> byte[] list) =
    let incoming = Queue<byte[]>()
    let written = ResizeArray<byte[]>()
    let mutable writeFailure: exn | null = null
    let mutable readFailure: exn | null = null

    member _.Written = written |> Seq.map Hex.format |> List.ofSeq

    /// The frames written with command `cmd`, as hex.
    member _.WrittenWith(cmd: byte) =
        written
        |> Seq.filter (fun f -> f.Length > 3 && f[0] = 0x02uy && f[3] = cmd)
        |> Seq.map Hex.format
        |> List.ofSeq

    /// The clock the link's silence advances.
    member _.Time = time

    /// Bytes that arrive before the next request (stale data).
    member _.Push(chunk: byte[]) = incoming.Enqueue chunk

    /// From now on every read throws LinkLost (the converter was unplugged).
    member this.Unplug() =
        this.FailReads(DeviceException(ErrorCode.LinkLost, "fake was disconnected"))

    /// From now on every write throws `e`, as a port can throw something that is not a DeviceException.
    member _.FailWrites(e: exn) = writeFailure <- e

    /// From now on every read throws `e`.
    member _.FailReads(e: exn) = readFailure <- e

    interface ILink with
        member _.Name = "fake"

        member _.WriteAsync(data, ct) =
            ct.ThrowIfCancellationRequested()

            match writeFailure with
            | null -> ()
            | e -> raise e

            let request = data.ToArray()
            written.Add request

            for chunk in respond request do
                incoming.Enqueue chunk

            Task.CompletedTask

        member _.ReadAsync(buffer, timeout, ct) =
            ct.ThrowIfCancellationRequested()

            match readFailure with
            | null -> ()
            | e -> raise e

            if incoming.Count = 0 then
                time.Advance timeout
                Task.FromResult 0
            else
                let chunk = incoming.Peek()
                let n = min chunk.Length buffer.Length
                chunk.AsSpan(0, n).CopyTo(buffer.Span)

                if n = chunk.Length then
                    incoming.Dequeue() |> ignore
                else
                    incoming.Dequeue() |> ignore
                    let rest = Queue(Seq.append [ chunk[n..] ] incoming)
                    incoming.Clear()

                    for c in rest do
                        incoming.Enqueue c

                Task.FromResult n

        member _.DisposeAsync() = ValueTask.CompletedTask

/// A traffic log for tests: `onWrite` runs at each line before `Memory` keeps it. It may throw (a log with a bug: the
/// line is not kept) or set `Failure` (a log that stopped), which a test may also set itself.
[<Sealed>]
type ScriptedLog(onWrite: ScriptedLog -> TrafficEntry -> unit) =
    member val Failure: exn | null = null with get, set
    member val Memory = MemoryTrafficLog()

    interface ITrafficLog with
        member this.Write entry =
            onWrite this entry
            (this.Memory :> ITrafficLog).Write entry

        member this.Failure = this.Failure

/// An exception whose message cannot be read: its Message throws, so its ToString does too.
type Untellable() =
    inherit Exception("untellable")
    override _.Message = invalidOp "no text"

/// Whether `entry` is a `dir` line for command `cmd`.
let isLine (dir: TrafficDirection) (cmd: byte) (entry: TrafficEntry) =
    entry.Direction = dir && entry.Command = cmd

/// Whether the log holds, as a note, an exception written whole after `what` (ErrorText.whole): starting with `text`
/// (its type and message), its stack trace too.
let notedWhole (log: MemoryTrafficLog) (what: string) (text: string) =
    log.Entries
    |> Array.exists (fun e ->
        e.Direction = TrafficDirection.Note
        && e.Note.StartsWith $"{what}: {text}"
        && e.Note.Contains "   at ")

/// What the session writes before a bug it notes (Session.noteBug).
let private bugNote = "not a device failure"

/// Whether the log holds `bug` (its type and message) whole, as the session notes a bug.
let bugNoted (log: MemoryTrafficLog) (bug: string) = notedWhole log bugNote bug

/// Whether the log holds no note of a bug, whole or not.
let noBugNoted (log: MemoryTrafficLog) =
    log.Entries |> Array.forall (fun e -> not (e.Note.StartsWith bugNote))

/// How ErrorText.whole starts an Untellable: its type, and a message that could not be read.
let untellableWhole = $"{typeof<Untellable>.FullName}: (could not be read)"

/// A session over a fake link, with a memory log and fake time.
let session (respond: byte[] -> byte[] list) =
    let time = FakeTimeProvider()
    let link = FakeLink(time, respond)
    let log = MemoryTrafficLog()
    let s = Session(link, log, time, SessionOptions.NoRetries)
    s, link, log, time

/// A session with other options, and the log `logFor` gives for its link. Returns the session, its link and that
/// log.
let sessionOn (options: SessionOptions) (logFor: FakeLink -> #ITrafficLog) (respond: byte[] -> byte[] list) =
    let time = FakeTimeProvider()
    let link = FakeLink(time, respond)
    let log = logFor link
    Session(link, log, time, options), link, log

/// A session with other options or another log.
let sessionWith (options: SessionOptions) (log: ITrafficLog) (respond: byte[] -> byte[] list) =
    let s, link, _ = sessionOn options (fun _ -> log) respond
    s, link

/// The frame with its checksum broken.
let corrupt (frame: byte[]) =
    let b = Array.copy frame
    b[b.Length - 1] <- b[b.Length - 1] ^^^ 0xFFuy
    b

/// Replies by command byte; a command not in the table gets silence.
let byCommand (table: (byte * byte[] list) list) =
    let m = Map.ofList table
    fun (request: byte[]) -> m |> Map.tryFind request[3] |> Option.defaultValue []