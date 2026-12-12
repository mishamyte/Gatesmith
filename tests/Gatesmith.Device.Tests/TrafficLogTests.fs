/// The JSONL traffic log: same shape as probe.py's captures, so fixtures and tools read both.
module Gatesmith.Device.Tests.TrafficLogTests

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open Xunit
open Swensen.Unquote
open Gatesmith.Device

/// A stream that fails like a full disk after `goodWrites` writes, and again when closed.
type FailingStream(goodWrites: int) =
    inherit MemoryStream()
    let mutable writes = 0

    member _.Writes = writes

    // Every write lands here: MemoryStream's span overload calls this one in a derived type.
    override _.Write(buffer: byte[], offset: int, count: int) =
        writes <- writes + 1

        if writes > goodWrites then
            raise (IOException "disk full")

        base.Write(buffer, offset, count)

    override this.Write(buffer: ReadOnlySpan<byte>) =
        this.Write(buffer.ToArray(), 0, buffer.Length)

    override _.Dispose(_disposing: bool) =
        raise (IOException "disk full on close")

let private entry note =
    {
        Time = DateTimeOffset.UnixEpoch
        Direction = TrafficDirection.Note
        Command = 0uy
        Hex = ""
        Note = note
    }

[<Fact>]
let ``a log that cannot write records why, stops, and closes without throwing`` () =
    let stream = new FailingStream(1)
    let log = new JsonlTrafficLog(stream, "x.jsonl", Map.empty)
    let before = log.Failure
    (log :> ITrafficLog).Write(entry "fails")
    (log :> ITrafficLog).Write(entry "not tried")
    let failure = log.Failure
    (log :> IDisposable).Dispose()
    test <@ isNull before && not (isNull failure) && stream.Writes = 2 @>

/// A stream with a bug as it closes.
type private BadCloseStream() =
    inherit MemoryStream()
    override _.Dispose(_: bool) = invalidOp "a bug on close"

[<Fact>]
let ``a log that fails for any reason, not only the disk, records it instead of throwing`` () =
    let closed = new MemoryStream()
    closed.Dispose()
    let early = new JsonlTrafficLog(closed, "x.jsonl", Map.empty)

    let readOnly =
        new JsonlTrafficLog(new MemoryStream([||], false), "y.jsonl", Map.empty)

    (readOnly :> ITrafficLog).Write(entry "not tried")

    let unnamed =
        new JsonlTrafficLog(new MemoryStream(), "z.jsonl", Map.ofList [ Unchecked.defaultof<string>, "x" ])

    let badClose = new JsonlTrafficLog(new BadCloseStream(), "w.jsonl", Map.empty)
    (badClose :> IDisposable).Dispose()
    let earlyFailure, readOnlyFailure = early.Failure, readOnly.Failure
    let unnamedFailure, closeFailure = unnamed.Failure, badClose.Failure

    test
        <@
            earlyFailure :? ObjectDisposedException
            && readOnlyFailure :? NotSupportedException
        @>

    test
        <@
            unnamedFailure :? ArgumentNullException
            && closeFailure :? InvalidOperationException
        @>

[<Fact>]
let ``first line is meta, then one object per entry`` () =
    let path = Path.Combine(Path.GetTempPath(), $"gatesmith-{Guid.NewGuid():N}.jsonl")

    try
        let meta = Dictionary<string, string>(dict [ "tool", "gatesmith"; "port", "COM11" ])

        do
            use log = new JsonlTrafficLog(path, meta)

            (log :> ITrafficLog).Write
                {
                    Time = DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero)
                    Direction = TrafficDirection.Tx
                    Command = 0x28uy
                    Hex = "02 07 07 28 00 38 00"
                    Note = ""
                }

        let lines = File.ReadAllLines path
        let meta = JsonDocument.Parse(lines[0]).RootElement.GetProperty("meta")
        let entry = JsonDocument.Parse(lines[1]).RootElement
        // JsonElement is a struct: read it outside the quotations.
        let port = meta.GetProperty("port").GetString()
        let dir = entry.GetProperty("dir").GetString()
        let cmd = entry.GetProperty("cmd").GetString()
        let hasNote, _ = entry.TryGetProperty "note"
        test <@ lines.Length = 2 @>
        test <@ port = "COM11" && dir = "tx" && cmd = "28" && not hasNote @>
    finally
        File.Delete path