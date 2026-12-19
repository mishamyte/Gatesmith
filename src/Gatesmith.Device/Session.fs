namespace Gatesmith.Device

open System
open System.Threading
open System.Threading.Tasks
open Gatesmith.Protocol

/// Timeouts the session owns, the same on every transport. Reply and inter-byte timeouts follow the original's port
/// settings (00_core §2); DrainSilence and retries are Gatesmith's.
type SessionOptions =
    {
        /// From sending a request to the last byte of its reply.
        ReplyTimeout: TimeSpan
        /// Longest gap between two bytes of one reply.
        InterByteTimeout: TimeSpan
        /// After a failure: read and discard until this much silence.
        DrainSilence: TimeSpan
        /// Extra attempts after NoReply, for read-only requests only. Writes are never repeated:
        /// a lost reply does not mean a lost write.
        ReadRetries: int
    }

    /// The default timeouts, no retries.
    static member NoRetries =
        {
            ReplyTimeout = TimeSpan.FromMilliseconds 2000.
            InterByteTimeout = TimeSpan.FromMilliseconds 100.
            DrainSilence = TimeSpan.FromMilliseconds 150.
            ReadRetries = 0
        }

    /// The same timeouts plus one retry of a read that got no reply. A CP-Z-2 once ignored a 28 sent
    /// ~0.2 s after another program closed the port (1 run in 6, 2026-12-09).
    static member Default =
        { SessionOptions.NoRetries with
            ReadRetries = 1
        }

    member o.WithReplyTimeout(t: TimeSpan) = { o with ReplyTimeout = t }
    member o.WithInterByteTimeout(t: TimeSpan) = { o with InterByteTimeout = t }
    member o.WithDrainSilence(t: TimeSpan) = { o with DrainSilence = t }
    member o.WithReadRetries(n: int) = { o with ReadRetries = n }

[<Sealed>]
type internal Releaser(gate: SemaphoreSlim) =
    interface IDisposable with
        member _.Dispose() = gate.Release() |> ignore

/// Request/reply over one link, one request at a time.
/// Rejects a reply for a bad checksum, and discards a late 5E reply to any other request. Otherwise the reply type
/// is not checked, and a mismatched echo is logged and accepted (the original checks neither: A, Conventions).
[<Sealed>]
type Session(link: ILink, log: ITrafficLog, time: TimeProvider, options: SessionOptions) =
    let buffer = Array.zeroCreate<byte> 1024
    let mutable count = 0
    let mutable lastCommand = 0uy
    /// Set once a 5E request went out: a late key reply can then arrive in any later exchange.
    let mutable keysSent = false
    let gate = new SemaphoreSlim(1, 1)
    let mutable inFlight = 0

    /// What the log's own Write threw, the first time: a log that broke its contract (JsonlTrafficLog keeps its
    /// failures in its Failure instead). From then on the session writes no line into it and, as for a log that
    /// stopped, sends no write.
    let mutable broken: exn | null = null

    /// Set while a check's exchange runs (CheckAsync): it writes no line. A Note still does.
    let mutable quiet = false

    /// Whether the last exchange was a check: what it left (a reply come too late, noise on the line) the next check
    /// drops unlogged, so a line that keeps answering late logs no line every few seconds; another exchange logs it.
    let mutable checkedLast = false

    /// Writes a line and never throws: lines are written mid-exchange and while a write's outcome is reported, and
    /// what the log throws must neither break off the exchange nor replace the outcome. The first exception stops the
    /// log (broken).
    let write dir cmd hex note =
        if isNull broken then
            try
                log.Write
                    {
                        Time = time.GetUtcNow()
                        Direction = dir
                        Command = cmd
                        Hex = hex
                        Note = note
                    }
            with e ->
                broken <- e

    /// An exchange's line (write), none of a check's (quiet).
    let entry dir cmd hex note =
        if not quiet then
            write dir cmd hex note

    /// Throws unless `request` is a request frame.
    let requireRequest (request: byte[]) =
        if isNull (box request) || request.Length < 6 || request[0] <> Frame.Start then
            invalidArg (nameof request) "not a request frame"

    /// Why the log stopped recording: its own Failure, or what its Write threw; null while it works.
    let failure () : exn | null =
        match log.Failure with
        | null -> broken
        | e -> e

    /// Bytes that are not a parsed frame. Once a 5E request went out they may hold key bytes: mask them all.
    let loose (cmd: byte) (raw: byte[]) =
        if cmd = Command.ReadKeySlot || keysSent then
            String.Join(" ", Array.create raw.Length "**")
        else
            Hex.format raw

    let drop n =
        Array.blit buffer n buffer 0 (count - n)
        count <- count - n

    /// Drops what is left of earlier replies before a frame goes out (A, Conventions), logged.
    let purge () =
        if count > 0 then
            entry TrafficDirection.Rx lastCommand (loose lastCommand buffer[0 .. count - 1]) "stale, discarded"
            count <- 0

    /// A write never goes out unrecorded: once the log has failed, even on the line logging it, it is not sent.
    let refuseUnrecorded (what: string) =
        match failure () with
        | null -> ()
        | e ->
            raise (WriteNotRecordedException($"the session's record or traffic log stopped, so {what} was not sent", e))

    /// Runs `work` as the session's one exchange: a second one at the same time is a bug, refused at once.
    let exclusive (work: unit -> Task<'T>) : Task<'T> =
        if Interlocked.Exchange(&inFlight, 1) = 1 then
            invalidOp "another exchange is in progress on this session"

        task {
            try
                return! work ()
            finally
                Volatile.Write(&inFlight, 0)
        }

    let drain (silence: TimeSpan) (ct: CancellationToken) : Task =
        task {
            let tmp = Array.zeroCreate<byte> 256
            let mutable go = true

            while go do
                let! n = link.ReadAsync(tmp.AsMemory(), silence, ct)

                if n = 0 then
                    go <- false
                else
                    entry TrafficDirection.Rx lastCommand (loose lastCommand tmp[0 .. n - 1]) "discarded"
        }

    /// Reads for `span` whatever arrives, logging it as discarded: a wait on the session's clock.
    let listen (span: TimeSpan) : Task =
        task {
            let start = time.GetTimestamp()
            let tmp = Array.zeroCreate<byte> 256
            let mutable left = span

            while left > TimeSpan.Zero do
                let! n = link.ReadAsync(tmp.AsMemory(), left, CancellationToken.None)

                if n > 0 then
                    entry TrafficDirection.Rx lastCommand (loose lastCommand tmp[0 .. n - 1]) "discarded"

                left <- span - time.GetElapsedTime start
        }

    let fail code (message: string) = DeviceException(code, message)

    /// Writes `e` whole (ErrorText.whole) into the traffic log after `what`, as the app and the record keep only the
    /// short text (ErrorText.short) of the error that reports it. Never throws: it runs while that error is made.
    let noteError (what: string) (e: exn) =
        entry TrafficDirection.Note lastCommand "" (ErrorText.whole what e)

    /// Writes a bug whole into the traffic log (noteError).
    let noteBug (e: exn) = noteError "not a device failure" e

    /// What a write's exchange threw after the frame started out, other than a DeviceException: a bug (a link turns
    /// its port's failures into LinkLost, ILink), noted whole (noteBug), then made a LinkLost all the same, as what
    /// reached the reader is unknown. Its text is ErrorText.short's: a port's IOException reads by its message.
    let lost (e: exn) =
        noteBug e
        DeviceException(ErrorCode.LinkLost, $"{link.Name}: {ErrorText.short e}", e)

    /// Any failure after a write frame went out: the reader may have stored it.
    let unconfirmed (cmd: byte) (e: DeviceException) =
        DeviceException(ErrorCode.WriteUnconfirmed, $"the {cmd:X2} write got no confirmed reply ({e.Message})", e)

    /// Waits for the reply to `cmd`, which was just sent.
    let receive (cmd: byte) (ct: CancellationToken) : Task<Reply> =
        task {
            let start = time.GetTimestamp()
            let mutable outcome: Result<Reply, DeviceException> option = None

            while outcome.IsNone do
                match Frame.parse buffer count with
                | ParseResult.Frame(reply, len) when reply.Command = Command.ReadKeySlot && cmd <> Command.ReadKeySlot ->
                    // A late key reply from an earlier exchange: never the answer to this request.
                    entry
                        TrafficDirection.Rx
                        cmd
                        (Redaction.forLog reply.Command true reply.Raw)
                        "late 5E reply, discarded"

                    drop len
                | ParseResult.Frame(reply, len) ->
                    let note =
                        if reply.Command <> cmd then
                            $"echo {reply.Command:X2} differs from {cmd:X2}"
                        else
                            ""

                    entry TrafficDirection.Rx cmd (Redaction.forLog cmd true reply.Raw) note
                    drop len
                    outcome <- Some(Ok reply)
                | ParseResult.Skip n ->
                    entry TrafficDirection.Rx cmd (loose cmd buffer[0 .. n - 1]) "not a frame, skipped"
                    drop n
                | ParseResult.BadChecksum _ ->
                    // The whole buffer goes: a broken reply is not resynced inside one exchange.
                    entry TrafficDirection.Rx cmd (loose cmd buffer[0 .. count - 1]) "bad checksum"
                    count <- 0
                    outcome <- Some(Error(fail ErrorCode.BadChecksum $"the reply to {cmd:X2} has a bad checksum"))
                | ParseResult.NeedMore ->
                    let remaining = options.ReplyTimeout - time.GetElapsedTime start

                    if remaining <= TimeSpan.Zero then
                        outcome <-
                            Some(
                                Error(
                                    if count = 0 then
                                        fail
                                            ErrorCode.NoReply
                                            $"no reply to {cmd:X2}: check the reader's 12 V supply, wiring and port"
                                    else
                                        fail ErrorCode.Incomplete $"the reply to {cmd:X2} stopped after {count} bytes"
                                )
                            )
                    else
                        let wait =
                            if count > 0 then
                                min remaining options.InterByteTimeout
                            else
                                remaining

                        let! n = link.ReadAsync(buffer.AsMemory(count), wait, ct)

                        if n = 0 && count > 0 then
                            outcome <-
                                Some(
                                    Error(
                                        fail ErrorCode.Incomplete $"the reply to {cmd:X2} stopped after {count} bytes"
                                    )
                                )
                        else
                            count <- count + n

            match outcome with
            | Some(Ok reply) -> return reply
            | Some(Error e) ->
                if count > 0 then
                    entry TrafficDirection.Rx cmd (loose cmd buffer[0 .. count - 1]) "partial, discarded"
                    count <- 0

                // A failing drain must not replace the error that matters.
                try
                    do! drain options.DrainSilence ct
                with :? DeviceException as d ->
                    entry TrafficDirection.Note cmd "" $"drain after the failure: {d.Message}"

                return raise e
            | None -> return invalidOp "unreachable"
        }

    new(link: ILink, log: ITrafficLog) = Session(link, log, TimeProvider.System, SessionOptions.Default)

    member _.Name = link.Name
    member _.Options = options

    /// Holds the link for a whole operation, so the requests of a read-modify-write cannot interleave.
    member _.LockAsync(ct: CancellationToken) : Task<IDisposable> =
        task {
            do! gate.WaitAsync ct
            return new Releaser(gate) :> IDisposable
        }

    /// Writes a note line into the traffic log, even while a check runs (it is not the check's). Never throws.
    member _.Note(text: string) = write TrafficDirection.Note 0uy "" text

    /// Writes `e` whole into the traffic log after `what`. Never throws (noteError).
    member internal _.NoteError(what: string, e: exn) = noteError what e

    /// Writes a bug whole into the traffic log as the error that reports it is made. Never throws (noteError).
    member internal _.NoteBug(e: exn) = noteBug e

    /// Why no write goes out: the session's log (its record or traffic log) stopped, or its Write threw; null while
    /// it works.
    member _.LogFailure: exn | null = failure ()

    /// Throws WriteNotRecordedException once no write may go out: for an operation that must not start what it
    /// cannot finish, before it reports or sends its first write.
    member _.RequireRecorded(what: string) = refuseUnrecorded what

    /// Waits `span`, dropping (and logging) whatever arrives: for a reader to start its bootloader or its firmware.
    member _.ListenAsync(span: TimeSpan) : Task =
        exclusive (fun () -> task { do! listen span })

    /// Sends one bootloader frame (C §5) and returns what came back: the first 4 bytes, or 10 when they start "ASK1"
    /// (C §6.1); fewer, or none, when the reader fell silent. Paced as the original configurator does (C §7): 20 ms
    /// first, and the answer is read no sooner than `settle` after sending, then waited for up to the reply timeout.
    /// As for a write, nothing goes out once the session's log has stopped (WriteNotRecordedException). It takes no
    /// cancellation: only the timeouts end it. The log keeps `shown` and `note` for the frame (a record carries
    /// firmware, which the log does not copy). A request frame goes through TransactAsync, which knows the commands
    /// never sent.
    member _.BootExchangeAsync(frame: byte[], shown: string, note: string, settle: TimeSpan) : Task<byte[]> =
        if isNull (box frame) || frame.Length = 0 then
            invalidArg (nameof frame) "no frame"

        // A request frame counts itself in its third byte; a bootloader block may start 02 too.
        if frame.Length >= 6 && frame[0] = Frame.Start && int frame[2] = frame.Length then
            invalidArg (nameof frame) "a request frame goes through TransactAsync"

        exclusive (fun () ->
            task {
                purge ()
                do! listen (TimeSpan.FromMilliseconds 20.)
                let cmd = frame[0]
                lastCommand <- cmd
                entry TrafficDirection.Tx cmd shown note
                refuseUnrecorded "the frame"

                try
                    do! link.WriteAsync(ReadOnlyMemory frame, CancellationToken.None)
                with e ->
                    // The link turns port failures into LinkLost (ILink); anything else means the same here.
                    match e with
                    | :? DeviceException -> raise e
                    | e -> raise (lost e)

                let start = time.GetTimestamp()
                let left (until: TimeSpan) = until - time.GetElapsedTime start

                // Until `settle`: whatever arrives is kept.
                let mutable wait = left settle

                while wait > TimeSpan.Zero && count < buffer.Length do
                    let! n = link.ReadAsync(buffer.AsMemory(count), wait, CancellationToken.None)
                    count <- count + n
                    wait <- left settle

                // Then the rest of the answer, within the reply timeout; a gap between its bytes ends it.
                let mutable go = true

                while go && count < Boot.answerLength buffer count do
                    let remaining = left (settle + options.ReplyTimeout)

                    if remaining <= TimeSpan.Zero then
                        go <- false
                    else
                        let gap =
                            if count > 0 then
                                min remaining options.InterByteTimeout
                            else
                                remaining

                        let! n = link.ReadAsync(buffer.AsMemory(count), gap, CancellationToken.None)
                        go <- n > 0 || count = 0
                        count <- count + n

                let take = min count (Boot.answerLength buffer count)
                let answer = buffer[0 .. take - 1]
                entry TrafficDirection.Rx cmd (loose cmd answer) (if take = 0 then "no answer" else "")
                drop take
                return answer
            })

    /// Sends one request frame and returns the reply. Cancellation is honoured before sending, and while waiting
    /// for a read's reply; once a write frame goes out, only the timeouts end the wait. One exchange at a time: a
    /// second concurrent call throws. Multi-request operations hold LockAsync so no other operation's requests land
    /// between theirs.
    member this.TransactAsync(request: byte[], ct: CancellationToken) : Task<Reply> =
        this.TransactAsync(request, true, ct)

    /// As above; `retryReads = false` sends a read once: for a read whose silence is an answer and must not cost
    /// another timeout (2B on a CP-Z-2 MF-I, a probe, 28 to a reader that may wait in update mode).
    member this.TransactAsync(request: byte[], retryReads: bool, ct: CancellationToken) : Task<Reply> =
        requireRequest request

        if Requests.riskOf request[3] = Risk.Forbidden then
            invalidOp $"command {request[3]:X2} is never sent (key-table writes and unknown commands)"

        let retries =
            if retryReads && Requests.riskOf request[3] = Risk.Read then
                max 0 options.ReadRetries
            else
                0

        exclusive (fun () ->
            task {
                let mutable attempt = 0
                let mutable result = None

                while result.IsNone do
                    try
                        let! reply = this.Exchange(request, false, ct)
                        result <- Some reply
                    with :? DeviceException as e when e.Code = ErrorCode.NoReply && attempt < retries ->
                        attempt <- attempt + 1
                        entry TrafficDirection.Note request[3] "" "no reply; read-only request, sending it again"

                return result.Value
            })

    /// Sends one read request once, writing no line into the traffic log, and returns the reply: for a check the app
    /// repeats every few seconds while idle (Reader.CheckAsync), whose caller notes only a change in the answer (Note).
    /// What another exchange left is logged first; what a check reads or drains, or leaves for the next check, is not
    /// (the next other exchange logs what is left). Only a read, and never 5E.
    member internal this.CheckAsync(request: byte[], ct: CancellationToken) : Task<Reply> =
        requireRequest request

        if Requests.riskOf request[3] <> Risk.Read || request[3] = Command.ReadKeySlot then
            invalidOp $"command {request[3]:X2} is never sent unlogged"

        exclusive (fun () ->
            task {
                try
                    return! this.Exchange(request, true, ct)
                finally
                    quiet <- false
            })

    /// One exchange; a `check` (CheckAsync) writes no line of its own.
    member private _.Exchange(request: byte[], check: bool, ct: CancellationToken) : Task<Reply> =
        task {
            let cmd = request[3]
            let isWrite = Requests.riskOf cmd <> Risk.Read

            // What another exchange left is logged first; what a check left, the next check drops (checkedLast).
            quiet <- check && checkedLast
            purge ()

            do! drain TimeSpan.Zero ct
            quiet <- check
            ct.ThrowIfCancellationRequested()
            checkedLast <- check

            if cmd = Command.ReadKeySlot then
                keysSent <- true

            lastCommand <- cmd
            entry TrafficDirection.Tx cmd (Hex.format request) ""

            if isWrite then
                refuseUnrecorded "the write"

            if isWrite then
                // Once a write frame starts out, cancellation no longer applies: the session's timeouts bound the
                // wait, and the outcome must be known. Every later failure, whatever the link throws, means
                // "maybe stored".
                try
                    do! link.WriteAsync(ReadOnlyMemory request, CancellationToken.None)
                    return! receive cmd CancellationToken.None
                with
                | :? DeviceException as e when e.Code = ErrorCode.WriteUnconfirmed -> return raise e
                | :? DeviceException as e -> return raise (unconfirmed cmd e)
                | e -> return raise (unconfirmed cmd (lost e))
            else
                // The link turns port failures into LinkLost (ILink); anything else is a bug and keeps its type.
                do! link.WriteAsync(ReadOnlyMemory request, ct)
                return! receive cmd ct
        }