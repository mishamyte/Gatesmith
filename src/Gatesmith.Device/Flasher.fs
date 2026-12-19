namespace Gatesmith.Device

open System
open System.Threading
open System.Threading.Tasks
open Gatesmith.Protocol

/// The parts of a firmware update, in order: the flasher reports the first three, the app the fresh read after.
type FlashStage =
    /// E0: the reader leaves normal mode for its bootloader (C §3).
    | EnterUpdateMode = 0
    /// The records go out, each answered (C §4.3).
    | Send = 1
    /// The end of programming: E1 for the 8-bit family (C §4.4); the 32-bit family ends when the reader asks for
    /// block 999 (C §4.3). The reader then starts the new firmware: in TESTPLAN L7 a CP-Z-2 MF-I answered 28 with its
    /// new version 3.9 s after E1's answer. No capture shows this for the 32-bit family yet.
    | Restart = 2
    /// The reader is read again, to show the firmware it runs now.
    | ReadAgain = 3

/// Where a firmware update is: its stage, the records sent of the total, and the time since it started.
[<Struct>]
type FlashProgress =
    {
        Stage: FlashStage
        Sent: int
        Total: int
        Elapsed: TimeSpan
    }

/// How a firmware update ended.
type FlashEnd =
    /// The reader took every record and confirmed the end.
    | Done = 0
    /// Stopped when asked, once the exchange in progress was answered. No end frame is sent (SPEC §4 item 10: the
    /// original configurator's Stop sends E1), so a reader that entered update mode is expected to stay there until
    /// an update finishes.
    | Stopped = 1
    /// The reader refused or stopped answering: it may be in update mode.
    | Failed = 2

/// How a firmware update ended, and why when it failed: only a failure has a reason.
[<Sealed; AllowNullLiteral(false)>]
type FlashResult private (ending: FlashEnd, problem: string | null) =

    /// How it ended.
    member _.End = ending

    /// Why it failed (English, technical); null unless it failed.
    member _.Problem = problem

    /// Every record went out and the reader confirmed the end.
    static member val Done = FlashResult(FlashEnd.Done, null)

    /// Stopped when asked.
    static member val Stopped = FlashResult(FlashEnd.Stopped, null)

    /// The reader refused or stopped answering, as `why` says.
    static member Failed(why: string) = FlashResult(FlashEnd.Failed, why)

/// Writes a firmware image into a reader: `OldTypeFlasher` for the 8-bit family; tests use a fake one.
type IFlasher =
    /// Sends `image` to `reader`, last read as `device` (resuming: as the backup saved before the unfinished update
    /// names it); `image` is one `Rom.fit` allows for `device` (Fits or Unsure), and a flasher refuses any other before
    /// sending. `resuming`: an update of this reader did not finish, so it may wait in update mode and not answer in
    /// normal mode. Holds the session lock for the whole update, waiting for it with `stop` (an idle check may hold it
    /// for a moment), as every operation on the reader does. Reports EnterUpdateMode before anything but a read goes
    /// out (so a run that reported nothing sent no write), then each record, then Restart, through `progress` at once
    /// (not posted), and none after it returns. When `stop` is cancelled it ends after the exchange in progress, as
    /// Stopped (or OperationCanceledException); once every record was taken a flasher may send the end first, and then
    /// ends as Done or Failed. A refusal or silence ends as Failed, or as a DeviceException; a session log that stopped
    /// before the first write, as WriteNotRecordedException with nothing reported, and one that stops later, as
    /// WriteNotRecordedException after the reports.
    abstract FlashAsync:
        reader: Reader *
        device: DeviceInfo *
        image: RomImage *
        resuming: bool *
        progress: IProgress<FlashProgress> *
        stop: CancellationToken ->
            Task<FlashResult>

/// Installs firmware of the 8-bit family (old-type records, C §4–§6) with the original configurator's frames and
/// pacing, its host-side defects fixed (SPEC §4 items 8–10, 13): it holds the session for the whole update, reads 28
/// first and refuses another reader, sends E0 (unless, resuming, the reader is silent in normal mode), and every
/// record in turn (`Boot.next` decides), then E1. Stop is honoured between records; once every record was taken the
/// end goes out, as a reader left in update mode is worse off. The original flashing a CP-Z-2 MF-I (TESTPLAN L7)
/// sent these frames byte for byte, and `Boot.next` on its captured answers sends them in the same order. Gatesmith's
/// update of a Matrix-II MF-I (L9, another image) ran at the same pace and got answers of the same shape.
/// `StartWait` and `RestartWait` are Gatesmith's (the original waits for the user): L7 shows the first is enough and
/// set the second.
[<Sealed>]
type OldTypeFlasher(time: TimeProvider) =

    /// How long after sending a frame its answer is read: the original's Sleep(400) (C §6.1). In L7 each record's
    /// answer was there when the original read it, about 465 ms after sending began.
    static member val Settle = TimeSpan.FromMilliseconds 400.

    /// The wait for the bootloader after E0's answer (or its silence); the original waits for the user to press PGM.
    /// In L7 the bootloader took the first record 0.64 s after E0 went out, so 1 s leaves room.
    static member val StartWait = TimeSpan.FromSeconds 1.

    /// The wait for the new firmware to start after the end of programming, before the reader is read again: in L7 a
    /// read 3.9 s after E1's answer was answered, and nothing shows that sooner works.
    static member val RestartWait = TimeSpan.FromSeconds 4.

    new() = OldTypeFlasher(TimeProvider.System)

    /// What the traffic log keeps of a record: its header and sum, not the firmware.
    static member private Shown(frame: byte[]) =
        $"{Hex.format frame[0..4]} … {Hex.format frame[frame.Length - 2 ..]}"

    /// 28: true when `device` answered it in normal mode; another reader, or a refusal, throws. After an unfinished
    /// update (`resuming`) the reader may wait in update mode: then 28 goes once, and silence or a broken answer is
    /// false. It may also be back in normal mode: 27 s after its update was cut off after 30 records, a Matrix-II MF-I
    /// answered 28 as before the update, then took E0 and a whole update (TESTPLAN L10).
    static member private InNormalModeAsync
        (session: Session, device: DeviceInfo, resuming: bool, stop: CancellationToken)
        : Task<bool> =
        task {
            try
                let! v = session.TransactAsync(Requests.version (), not resuming, stop)

                if not v.IsOk then
                    raise (
                        DeviceException(
                            ErrorCode.DeviceStatus,
                            $"the reader refused the version request (status {v.Status:X2})"
                        )
                    )

                if v.Data <> device.Raw then
                    raise (
                        DeviceException(
                            ErrorCode.ReaderChanged,
                            "the reader's model or firmware changed since it was read"
                        )
                    )

                return true
            with :? DeviceException as e when
                resuming
                && (e.Code = ErrorCode.NoReply
                    || e.Code = ErrorCode.Incomplete
                    || e.Code = ErrorCode.BadChecksum) ->
                session.Note $"no answer in normal mode ({e.Code}): the update goes on in update mode"
                return false
        }

    /// E0: None once the reader agreed or did not answer (PGM goes on whatever E0 got, C §3, §9 item 5), why when it
    /// refused. A lost link throws.
    static member private EnterUpdateModeAsync(session: Session) : Task<string option> =
        task {
            try
                let! r = session.TransactAsync(Requests.enterBoot (), CancellationToken.None)

                return
                    if r.IsOk then
                        None
                    else
                        Some $"the reader refused to enter update mode (status {r.Status:X2})"
            with :? DeviceException as e when e.Code = ErrorCode.WriteUnconfirmed ->
                match e.InnerException with
                | :? DeviceException as d when d.Code = ErrorCode.LinkLost -> return raise d
                | _ ->
                    session.Note $"E0 got no answer ({e.Message}); the reader may be in update mode"
                    return None
        }

    interface IFlasher with
        member _.FlashAsync(reader, device, image, resuming, progress, stop) =
            match Rom.fit device image with
            | RomFit.Fits
            | RomFit.Unsure -> ()
            | fit -> invalidArg (nameof image) $"the image is not for this reader ({fit})"

            if not image.Mode.HasValue || image.Mode.Value <> BootMode.Old then
                invalidArg (nameof image) "only images of the 8-bit family are installed"

            task {
                let session = reader.Session
                use! _lock = session.LockAsync stop
                let start = time.GetTimestamp()

                let report stage sent =
                    progress.Report
                        {
                            Stage = stage
                            Sent = sent
                            Total = image.Records
                            Elapsed = time.GetElapsedTime start
                        }

                let! normal = OldTypeFlasher.InNormalModeAsync(session, device, resuming, stop)
                stop.ThrowIfCancellationRequested()

                // Nothing is started that the record could not show: the session would refuse E0 or the first record.
                session.RequireRecorded "the update"
                report FlashStage.EnterUpdateMode 0
                let mutable state, step = Boot.start image.Records

                if normal then
                    match! OldTypeFlasher.EnterUpdateModeAsync session with
                    | Some why -> step <- OldBootStep.Fail why
                    | None -> do! session.ListenAsync OldTypeFlasher.StartWait

                // Stop is honoured before each record; the record in flight is `state.Taken` (`Boot.next`).
                while step.IsSendRecord && not stop.IsCancellationRequested do
                    let i = state.Taken
                    let frame = Boot.oldRecord image i

                    let! answer =
                        session.BootExchangeAsync(
                            frame,
                            OldTypeFlasher.Shown frame,
                            $"record {i + 1} of {image.Records}",
                            OldTypeFlasher.Settle
                        )

                    let next, then' = Boot.next state (Boot.reply answer)

                    if next.Taken > state.Taken then
                        report FlashStage.Send next.Taken

                    state <- next
                    step <- then'

                match step with
                | OldBootStep.SendRecord _ -> return FlashResult.Stopped
                | OldBootStep.Fail why -> return FlashResult.Failed why
                | OldBootStep.SendEnd ->
                    report FlashStage.Restart state.Taken
                    let frame = Boot.endFrame ()

                    let! answer =
                        session.BootExchangeAsync(frame, Hex.format frame, "end of programming", OldTypeFlasher.Settle)

                    match Boot.reply answer with
                    | BootReply.Status BootStatus.Taken ->
                        // Installed: a link lost while the new firmware starts is for the next read to find.
                        try
                            do! session.ListenAsync OldTypeFlasher.RestartWait
                        with :? DeviceException as e when e.Code = ErrorCode.LinkLost ->
                            session.Note $"the link was lost while the new firmware started ({e.Message})"

                        return FlashResult.Done
                    | BootReply.Status code ->
                        return FlashResult.Failed $"the reader answered the end of programming with status {code:X2}"
                    | BootReply.Ask _ ->
                        return FlashResult.Failed "the reader answered the end of programming with ASK1"
                    | BootReply.NoStatus -> return FlashResult.Failed "no answer to the end of programming"
            }

[<RequireQualifiedAccess>]
module FlashProgress =

    /// Records sent before the time left is worth guessing from them.
    [<Literal>]
    let Settled = 8

    /// About how long sending the rest takes: the time since the update started (entering update mode included) over
    /// the records sent, times the records left, rounded up to the next multiple of 5 seconds. Null outside sending,
    /// before `Settled` records went out, or when more went out than the total.
    [<CompiledName("TimeLeft")>]
    let timeLeft (p: FlashProgress) : Nullable<TimeSpan> =
        if p.Stage <> FlashStage.Send || p.Sent < Settled || p.Sent > p.Total then
            Nullable()
        else
            let seconds = p.Elapsed.TotalSeconds / float p.Sent * float (p.Total - p.Sent)
            Nullable(TimeSpan.FromSeconds(Math.Ceiling(seconds / 5.0) * 5.0))