namespace Gatesmith.Device

open System
open System.Collections.Generic
open System.IO
open System.Text.Json

/// Which way a logged event went.
type TrafficDirection =
    /// Sent to the reader.
    | Tx = 0
    /// Received from the reader: replies, and bytes that were discarded.
    | Rx = 1
    /// A remark from Gatesmith, not bytes on the wire.
    | Note = 2

/// One logged event. `Hex` is already redacted by the session (5E key bytes never get here).
type TrafficEntry =
    {
        Time: DateTimeOffset
        Direction: TrafficDirection
        Command: byte
        Hex: string
        Note: string
    }

type ITrafficLog =
    /// Writes a line. A log should not throw but set Failure, as JsonlTrafficLog does. Once one throws all the same,
    /// the session sends no write, as for a Failure, and writes no more lines into it. The log's own Failure need not
    /// say so: Session.LogFailure does.
    abstract Write: entry: TrafficEntry -> unit

    /// Why the log stopped recording, or why writes must stop (RecordedTrafficLog: the session record stopped); null
    /// while it works. The session never sends a write once it is set.
    abstract Failure: exn | null

[<Sealed>]
type NullTrafficLog() =
    interface ITrafficLog with
        member _.Write _ = ()
        member _.Failure = null

/// A log that could not be opened: it records nothing, and its Failure keeps every write from being sent.
[<Sealed>]
type FailedTrafficLog(reason: exn) =
    interface ITrafficLog with
        member _.Write _ = ()
        member _.Failure = reason

/// Keeps entries in memory (tests, UI log view).
[<Sealed>]
type MemoryTrafficLog() =
    let items = ResizeArray<TrafficEntry>()
    member _.Entries = lock items (fun () -> items.ToArray())

    interface ITrafficLog with
        member _.Write e = lock items (fun () -> items.Add e)
        member _.Failure = null

/// Appends one JSON object per line: {"t","dir","cmd","hex","note"}. The first line holds `meta`. Once open (the path
/// constructor throws what making the folder or opening the file throws), it never throws: Failure is the one way it
/// says it stopped. The internal constructor takes any stream (tests use one that fails).
[<Sealed>]
type JsonlTrafficLog internal (stream: Stream, path: string, meta: IReadOnlyDictionary<string, string>) =

    let gate = obj ()
    let mutable failure: exn | null = null

    /// Keeps the first failure, whatever it is: a full disk, a pulled stick or a bug must not abort an exchange (a
    /// write may be in flight), so logging stops and Failure says why.
    let record (e: exn) =
        if isNull failure then
            failure <- e

    /// Writes one line, or records why it could not: a full disk, or a bug (text the JSON writer refuses, a stream
    /// closed too soon). Never throws.
    let line (body: Utf8JsonWriter -> unit) =
        if isNull failure then
            try
                use ms = new MemoryStream()
                let w = new Utf8JsonWriter(ms)
                w.WriteStartObject()
                body w
                w.WriteEndObject()
                w.Flush()
                w.Dispose()
                ms.WriteByte 10uy

                lock gate (fun () ->
                    if isNull failure then
                        stream.Write(ms.GetBuffer(), 0, int ms.Length))
            with e ->
                lock gate (fun () -> record e)

    do
        line (fun w ->
            w.WriteStartObject "meta"

            for kv in meta do
                w.WriteString(kv.Key, kv.Value)

            w.WriteEndObject())

    new(path: string, meta: IReadOnlyDictionary<string, string>) =
        match Path.GetDirectoryName(Path.GetFullPath path) with
        | null -> ()
        | dir -> Directory.CreateDirectory dir |> ignore

        // Unbuffered: a line that failed to reach the disk must not be flushed again (and throw) on Dispose.
        new JsonlTrafficLog(
            new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize = 0),
            path,
            meta
        )

    member _.Path = path

    /// Why logging stopped, or null while it works.
    member _.Failure = failure

    interface ITrafficLog with
        member _.Failure = failure

        member _.Write e =
            line (fun w ->
                w.WriteString("t", e.Time.UtcDateTime.ToString "O")

                w.WriteString(
                    "dir",
                    match e.Direction with
                    | TrafficDirection.Tx -> "tx"
                    | TrafficDirection.Rx -> "rx"
                    | _ -> "note"
                )

                w.WriteString("cmd", e.Command.ToString "X2")
                w.WriteString("hex", e.Hex)

                if e.Note <> "" then
                    w.WriteString("note", e.Note))

    interface IDisposable with
        member _.Dispose() =
            // Closing must not replace the command's own result or error.
            lock gate (fun () ->
                try
                    stream.Dispose()
                with e ->
                    record e)