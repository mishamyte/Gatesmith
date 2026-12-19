/// The queue a link's reader thread fills: order, timeouts, and how a closed or lost link ends reads.
module Gatesmith.Device.Tests.ReceiveQueueTests

open System
open System.Threading
open System.Threading.Tasks
open Xunit
open Swensen.Unquote
open Gatesmith.Device

let private ct = CancellationToken.None

let private read (q: ReceiveQueue) size (timeout: TimeSpan) =
    task {
        let buffer = Array.zeroCreate<byte> size
        let! n = q.ReadAsync(Memory buffer, timeout, ct)
        return buffer[.. n - 1]
    }

let private lostAfter (timeout: TimeSpan) (q: ReceiveQueue) =
    task {
        try
            let! _ = read q 8 timeout
            return None
        with :? DeviceException as e ->
            return Some(e.Code, e.Message)
    }

let private lost = lostAfter (TimeSpan.FromMilliseconds 50.0)

[<Fact>]
let ``bytes come out in order, across chunks and small buffers`` () =
    task {
        let q = ReceiveQueue "test"
        q.Post(ReadOnlySpan [| 1uy; 2uy; 3uy |])
        q.Post(ReadOnlySpan [| 4uy; 5uy |])
        let! a = read q 2 TimeSpan.Zero
        let! b = read q 8 TimeSpan.Zero
        test <@ a = [| 1uy; 2uy |] && b = [| 3uy; 4uy; 5uy |] @>
    }

[<Fact>]
let ``a read gives 0 when nothing came in time, and wakes when bytes come`` () =
    task {
        let q = ReceiveQueue "test"
        let! none = read q 8 (TimeSpan.FromMilliseconds 20.0)
        let later = read q 8 (TimeSpan.FromSeconds 10.0)
        q.Post(ReadOnlySpan [| 7uy |])
        let! some = later
        test <@ none = [||] && some = [| 7uy |] @>
    }

[<Fact>]
let ``a lost device ends reads with its error, after the bytes that came first`` () =
    task {
        let q = ReceiveQueue "test"
        q.Post(ReadOnlySpan [| 9uy |])
        q.Fail(DeviceException(ErrorCode.LinkLost, "test was unplugged"))
        let! first = read q 8 TimeSpan.Zero
        let! after = lost q
        test <@ first = [| 9uy |] && after = Some(ErrorCode.LinkLost, "test was unplugged") @>
        raises<DeviceException> <@ q.ThrowIfLost() @>
    }

[<Fact>]
let ``a closed link ends reads, also one that does not wait`` () =
    task {
        let q = ReceiveQueue "test"
        q.ThrowIfLost()
        q.Complete()
        let! waiting = lost q

        let! now = lostAfter TimeSpan.Zero q

        test
            <@
                waiting = Some(ErrorCode.LinkLost, "test is closed")
                && now = Some(ErrorCode.LinkLost, "test is closed")
            @>
    }

[<Fact>]
let ``a lost device says so at once, a closed link never`` () =
    task {
        let q = ReceiveQueue "test"
        let pending = q.Lost.IsCompleted
        q.Fail(DeviceException(ErrorCode.LinkLost, "test was unplugged"))
        let! error = q.Lost
        let closed = ReceiveQueue "closed"
        closed.Complete()
        closed.Fail(DeviceException(ErrorCode.LinkLost, "closed was unplugged"))
        let closedLost = closed.Lost.IsCompleted
        test <@ not pending && error.Message = "test was unplugged" && not closedLost @>
    }

[<Fact>]
let ``a cancelled read throws OperationCanceledException`` () =
    task {
        let q = ReceiveQueue "test"
        use cts = new CancellationTokenSource()

        let pending =
            q.ReadAsync(Memory(Array.zeroCreate 8), TimeSpan.FromSeconds 10.0, cts.Token)

        cts.Cancel()
        let! _ = Assert.ThrowsAnyAsync<OperationCanceledException>(fun () -> pending :> Task)
        ()
    }

[<Fact>]
let ``a waiting read wakes as soon as the device goes away or the link closes`` () =
    task {
        let failed = ReceiveQueue "test"
        let closed = ReceiveQueue "test"
        let waitFailed = read failed 8 (TimeSpan.FromSeconds 10.0)
        let waitClosed = read closed 8 (TimeSpan.FromSeconds 10.0)
        failed.Fail(DeviceException(ErrorCode.LinkLost, "test was unplugged"))
        closed.Complete()

        let ended (pending: Task<byte[]>) =
            task {
                let! first = Task.WhenAny(pending :> Task, Task.Delay(TimeSpan.FromSeconds 5.0))

                try
                    do! first
                    return if first = (pending :> Task) then Some "returned" else None
                with :? DeviceException as e ->
                    return Some e.Message
            }

        let! byFail = ended waitFailed
        let! byClose = ended waitClosed
        test <@ byFail = Some "test was unplugged" && byClose = Some "test is closed" @>
    }