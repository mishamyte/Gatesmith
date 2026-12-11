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

    /// Copies bytes that have arrived, waiting up to `timeout` for the first one.
    /// Returns 0 when nothing arrived in time. Throws DeviceException(LinkLost) when the device is gone.
    abstract ReadAsync: buffer: Memory<byte> * timeout: TimeSpan * ct: CancellationToken -> Task<int>

/// What a link's reader thread received, for ReadAsync to hand out: one thread posts, one caller reads, and a read
/// keeps its timeout whatever the platform's own read does. The thread ends it with Complete (the link was closed)
/// or Fail (the device went away); bytes posted before still come out first.
[<Sealed>]
type ReceiveQueue(name: string) =
    let received =
        System.Threading.Channels.Channel.CreateUnbounded<byte[]>(
            System.Threading.Channels.UnboundedChannelOptions(SingleReader = true, SingleWriter = true)
        )

    let mutable pending: byte[] = Array.empty
    let mutable offset = 0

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

    let throwIfLost () =
        let completion = received.Reader.Completion

        if completion.IsCompleted then
            match completion.Exception with
            | null -> raise (DeviceException(ErrorCode.LinkLost, $"{name} is closed"))
            | e ->
                match e.InnerException with
                | :? DeviceException as d -> raise d
                | _ -> raise (DeviceException(ErrorCode.LinkLost, $"{name} was disconnected", e))

    /// Hands bytes the reader thread received to the next read.
    member _.Post(data: ReadOnlySpan<byte>) =
        if not data.IsEmpty then
            received.Writer.TryWrite(data.ToArray()) |> ignore

    /// Ends the queue as the link closes: reads after the last bytes throw LinkLost "closed".
    member _.Complete() = received.Writer.TryComplete() |> ignore

    /// Ends the queue as the device went away: reads after the last bytes throw `error`.
    member _.Fail(error: DeviceException) =
        received.Writer.TryComplete error |> ignore

    /// Throws what ended the queue, once a read has taken its last chunk; for a write, which cannot reach a lost
    /// device.
    member _.ThrowIfLost() = throwIfLost ()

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
                    throwIfLost ()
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
                        throwIfLost ()
                        return 0
        }