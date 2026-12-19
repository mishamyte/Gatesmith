namespace Gatesmith.Device

open System
open System.Threading
open System.Threading.Tasks

/// A byte pipe to one reader: a serial port, an Android USB connection, or a test script.
/// Implementations keep one reader thread per port feeding a queue, so ReadAsync can honour its timeout
/// on every platform (SerialStream ignores cancellation on Windows, dotnet/runtime #30850).
type ILink =
    inherit IAsyncDisposable

    abstract Name: string

    /// Sends the bytes. Throws DeviceException(LinkLost) when the device is gone, whatever the platform raised;
    /// OperationCanceledException only when `ct` was cancelled.
    abstract WriteAsync: data: ReadOnlyMemory<byte> * ct: CancellationToken -> Task

    /// Copies bytes that have arrived, waiting up to `timeout` for the first one. Returns 0 when nothing arrived in
    /// time. Throws DeviceException(LinkLost) when the device is gone, whatever the platform raised;
    /// OperationCanceledException only when `ct` was cancelled.
    abstract ReadAsync: buffer: Memory<byte> * timeout: TimeSpan * ct: CancellationToken -> Task<int>

/// A link that says at once when its device went away (its reader thread failed), not only at the next exchange, so
/// a connection left idle can close then. Closing the link is not a loss.
type IWatchedLink =
    inherit ILink

    /// Completes with the error that ended the link when its device went away; never when the link closes.
    abstract Lost: Task<DeviceException>

/// What a link's reader thread received, for ReadAsync to hand out: one thread posts, one caller reads, and a read
/// keeps its timeout whatever the platform's own read does. It ends once, by the first of Complete (the link is
/// closing) and Fail (the device went away): a link completes it as it starts to close, so its reader thread may fail
/// it however it stops. Bytes posted before still come out first.
[<Sealed>]
type ReceiveQueue(name: string) =
    let received =
        System.Threading.Channels.Channel.CreateUnbounded<byte[]>(
            System.Threading.Channels.UnboundedChannelOptions(SingleReader = true, SingleWriter = true)
        )

    let mutable pending: byte[] = Array.empty
    let mutable offset = 0
    let gate = obj ()
    let mutable ending: DeviceException | null = null

    let lost =
        TaskCompletionSource<DeviceException>(TaskCreationOptions.RunContinuationsAsynchronously)

    /// Ends the queue with `error` unless it ended already: whether it did now.
    let endWith (error: DeviceException) =
        let first =
            lock gate (fun () ->
                let first = isNull ending

                if first then
                    ending <- error

                first)

        if first then
            received.Writer.TryComplete error |> ignore

        first

    let copyAvailable (target: Memory<byte>) =
        let mutable copied = 0
        let mutable more = true

        while more && copied < target.Length do
            if offset >= pending.Length then
                match received.Reader.TryRead() with
                | true, chunk ->
                    pending <- chunk
                    offset <- 0
                | _ -> more <- false

            if more then
                let n = min (target.Length - copied) (pending.Length - offset)
                pending.AsSpan(offset, n).CopyTo(target.Span.Slice copied)
                offset <- offset + n
                copied <- copied + n

        copied

    /// What ended the queue, once a read has taken its last chunk.
    let throwIfDrained () =
        if received.Reader.Completion.IsCompleted then
            match lock gate (fun () -> ending) with
            | null -> ()
            | e -> raise e

    /// Hands bytes the reader thread received to the next read.
    member _.Post(data: ReadOnlySpan<byte>) =
        if not data.IsEmpty then
            received.Writer.TryWrite(data.ToArray()) |> ignore

    /// Ends the queue as the link closes: reads after the last bytes throw LinkLost "closed".
    member _.Complete() =
        endWith (DeviceException(ErrorCode.LinkLost, $"{name} is closed")) |> ignore

    /// Ends the queue as the device went away, unless it ended already: reads after the last bytes throw `error`, and
    /// Lost completes with it.
    member _.Fail(error: DeviceException) =
        if endWith error then
            lost.TrySetResult error |> ignore

    /// IWatchedLink.Lost: completes with Fail's error, never after Complete. Its continuations run apart from the
    /// reader thread that failed.
    member _.Lost = lost.Task

    /// Throws what ended the queue, at once: for a write, which cannot reach a closed or lost device.
    member _.ThrowIfLost() =
        match lock gate (fun () -> ending) with
        | null -> ()
        | e -> raise e

    /// ILink.ReadAsync: copies what arrived, waiting up to `timeout` for the first byte; 0 when nothing came.
    member _.ReadAsync(buffer: Memory<byte>, timeout: TimeSpan, ct: CancellationToken) : Task<int> =
        task {
            if buffer.IsEmpty then
                return 0
            else
                let copied = copyAvailable buffer

                if copied > 0 then
                    return copied
                elif timeout <= TimeSpan.Zero then
                    throwIfDrained ()
                    return 0
                else
                    use timer = CancellationTokenSource.CreateLinkedTokenSource ct
                    timer.CancelAfter timeout

                    let! arrived =
                        task {
                            try
                                return! received.Reader.WaitToReadAsync(timer.Token)
                            with :? OperationCanceledException when not ct.IsCancellationRequested ->
                                return false
                        }

                    if arrived then
                        return copyAvailable buffer
                    elif timer.IsCancellationRequested then
                        return 0
                    else
                        throwIfDrained ()
                        return 0
        }