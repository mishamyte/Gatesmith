namespace Gatesmith.Device

open System
open System.Collections.Generic
open System.IO
open System.Text.Json

/// One logged event. `Hex` is already redacted by the session (5E key bytes never get here).
type TrafficEntry =
    {
        Time: DateTimeOffset
        /// "tx", "rx" or "note".
        Direction: string
        Command: byte
        Hex: string
        Note: string
    }

type ITrafficLog =
    abstract Write: entry: TrafficEntry -> unit

[<Sealed>]
type NullTrafficLog() =
    interface ITrafficLog with
        member _.Write _ = ()

/// Keeps entries in memory (tests, UI log view).
[<Sealed>]
type MemoryTrafficLog() =
    let items = ResizeArray<TrafficEntry>()
    member _.Entries = lock items (fun () -> items.ToArray())

    interface ITrafficLog with
        member _.Write e = lock items (fun () -> items.Add e)

/// Appends one JSON object per line: {"t","dir","cmd","hex","note"}. The first line holds `meta`.
/// The internal constructor takes any stream (tests use one that fails).
[<Sealed>]
type JsonlTrafficLog internal (stream: Stream, path: string, meta: IReadOnlyDictionary<string, string>) =

    let gate = obj ()
    let mutable failure: exn | null = null

    let line (body: Utf8JsonWriter -> unit) =
        use ms = new MemoryStream()
        let w = new Utf8JsonWriter(ms)
        w.WriteStartObject()
        body w
        w.WriteEndObject()
        w.Flush()
        w.Dispose()
        ms.WriteByte 10uy

        // A full disk or a pulled stick must not abort an exchange (a write may be in flight): logging stops,
        // and Failure says why.
        lock gate (fun () ->
            if isNull failure then
                try
                    stream.Write(ms.ToArray())
                    stream.Flush()
                with
                | :? IOException as e -> failure <- e
                | :? UnauthorizedAccessException as e -> failure <- e)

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
        member _.Write e =
            line (fun w ->
                w.WriteString("t", e.Time.UtcDateTime.ToString "O")
                w.WriteString("dir", e.Direction)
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
                with
                | :? IOException as e when isNull failure -> failure <- e
                | :? UnauthorizedAccessException as e when isNull failure -> failure <- e
                | :? IOException
                | :? UnauthorizedAccessException -> ())