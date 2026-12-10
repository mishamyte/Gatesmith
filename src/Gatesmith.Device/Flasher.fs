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
    /// E1 ends programming and the reader restarts (C §4.4).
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
    /// Stopped when asked, after the record on the wire: the reader stays in update mode until an update finishes.
    | Stopped = 1
    /// The reader refused or stopped answering: it may be in update mode.
    | Failed = 2

/// How a firmware update ended, and why when it failed.
type FlashResult =
    {
        End: FlashEnd
        /// Why it failed (English, technical), or null.
        Problem: string | null
    }

/// Writes a firmware image into a reader. Flashing itself comes with M7 (the 8-bit family, C §4); until then the app
/// gets no flasher, and tests use a fake one.
type IFlasher =
    /// Sends `image` to `reader`, reporting each stage and record; `stop` ends it after the record on the wire.
    abstract FlashAsync:
        reader: Reader * image: RomImage * progress: IProgress<FlashProgress> * stop: CancellationToken ->
            Task<FlashResult>

[<RequireQualifiedAccess>]
module FlashProgress =

    /// Records sent before the time left is worth guessing from them.
    [<Literal>]
    let Settled = 8

    /// About how long sending the rest takes, from the time per record so far, rounded up to 5 seconds; null outside
    /// sending and before `Settled` records went out.
    [<CompiledName("TimeLeft")>]
    let timeLeft (p: FlashProgress) : Nullable<TimeSpan> =
        if p.Stage <> FlashStage.Send || p.Sent < Settled || p.Sent > p.Total then
            Nullable()
        else
            let seconds = p.Elapsed.TotalSeconds / float p.Sent * float (p.Total - p.Sent)
            Nullable(TimeSpan.FromSeconds(Math.Ceiling(seconds / 5.0) * 5.0))