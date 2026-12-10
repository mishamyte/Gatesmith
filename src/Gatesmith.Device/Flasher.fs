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
    /// block 999 (C §4.3). The reader is then expected to start the new firmware; no capture has shown this yet.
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

/// Writes a firmware image into a reader. Flashing itself comes with M7 (the 8-bit family, C §4); until then the app
/// gets no flasher, and tests use a fake one.
type IFlasher =
    /// Sends `image` to `reader`, last read as `device`; `image` is one `Rom.fit` allows for `device` (Fits, or Unsure
    /// and the user confirmed it), and a flasher refuses any other before sending. Reports EnterUpdateMode before
    /// anything goes out (so a run that reported nothing sent nothing), then each record, then Restart, through
    /// `progress` at once (not posted), and none after it returns. When `stop` is cancelled it ends after the
    /// exchange in progress, as Stopped (or OperationCanceledException). A refusal or silence ends as Failed, or as
    /// a DeviceException.
    abstract FlashAsync:
        reader: Reader *
        device: DeviceInfo *
        image: RomImage *
        progress: IProgress<FlashProgress> *
        stop: CancellationToken ->
            Task<FlashResult>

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