/// What the app shows of a firmware update in progress.
module Gatesmith.Device.Tests.FlasherTests

open System
open Xunit
open Swensen.Unquote
open Gatesmith.Device

let private at stage sent seconds =
    {
        Stage = stage
        Sent = sent
        Total = 224
        Elapsed = TimeSpan.FromSeconds(float seconds)
    }

[<Fact>]
let ``time left follows the time per record so far, rounded up to 5 seconds`` () =
    let left = FlashProgress.timeLeft (at FlashStage.Send 112 61.6) |> Option.ofNullable
    test <@ left = Some(TimeSpan.FromSeconds 65.0) @>

[<Fact>]
let ``time left is not guessed from the first records or outside sending`` () =
    let early =
        FlashProgress.timeLeft (at FlashStage.Send (FlashProgress.Settled - 1) 4)

    let entering = FlashProgress.timeLeft (at FlashStage.EnterUpdateMode 0 1)
    let restarting = FlashProgress.timeLeft (at FlashStage.Restart 224 130)
    let shown = [ early; entering; restarting ] |> List.map _.HasValue
    test <@ shown = [ false; false; false ] @>

[<Fact>]
let ``time left starts at the settled record and is not guessed past the total`` () =
    let settled = FlashProgress.timeLeft (at FlashStage.Send FlashProgress.Settled 8)
    let past = FlashProgress.timeLeft (at FlashStage.Send 225 130)
    let shown = [ settled; past ] |> List.map _.HasValue
    test <@ shown = [ true; false ] @>

[<Fact>]
let ``only a failed update carries a reason`` () =
    let failed = FlashResult.Failed "no reply to record 112"
    test <@ FlashResult.Done.End = FlashEnd.Done && isNull FlashResult.Done.Problem @>
    test <@ FlashResult.Stopped.End = FlashEnd.Stopped && isNull FlashResult.Stopped.Problem @>
    test <@ failed.End = FlashEnd.Failed && failed.Problem = "no reply to record 112" @>