/// The settings each reader offers and the values they take (A §3): shared by the CLI and the app.
module Gatesmith.Protocol.Tests.ParamEditsTests

open System
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Protocol.Tests.Fixtures

let private device modelByte (build: byte) (minor: byte) =
    (DeviceInfo.tryDecode [| build; minor; 1uy; modelByte |]).Value

let private nfc = ParamBlock(hex "01 00 00 00 00 0A 00 00 00")
let private short = ParamBlock(hex "01 00 00 00 A6")

[<Fact>]
let ``each model offers what the original shows`` () =
    test
        <@
            ParamEdits.offered (device 15uy 1uy 0uy) nfc =
                [|
                    ParamField.Protocol
                    ParamField.Interface
                    ParamField.CodeType
                    ParamField.ReverseCode
                    ParamField.RestrictTm
                    ParamField.Lock
                    ParamField.LockPolarity
                    ParamField.OpenTime
                |]
        @>

    test
        <@
            ParamEdits.offered (device 7uy 1uy 0uy) short =
                [| ParamField.Protocol; ParamField.RestrictTm; ParamField.HidAnalysis |]
        @>

    test
        <@
            ParamEdits.offered (device 4uy 28uy 7uy) short =
                [|
                    ParamField.Protocol
                    ParamField.Interface
                    ParamField.CodeType
                    ParamField.ReverseCode
                    ParamField.RestrictTm
                    ParamField.Bcc7Uid
                |]
        @>

[<Fact>]
let ``Z-2 desktop readers and unknown models offer nothing`` () =
    test <@ ParamEdits.offered (device 10uy 1uy 0uy) short = [||] @>
    test <@ ParamEdits.offered (device 3uy 1uy 0uy) short = [||] @>

[<Fact>]
let ``the open time needs its bytes in the block`` () =
    test <@ not (Array.contains ParamField.OpenTime (ParamEdits.offered (device 15uy 1uy 0uy) short)) @>

[<Fact>]
let ``UART / RS-485 is a choice only on CPZ2EH`` () =
    test <@ ParamEdits.choices (device 6uy 1uy 0uy) ParamField.Interface = [| 0; 1; 2; 3 |] @>
    test <@ ParamEdits.choices (device 4uy 28uy 7uy) ParamField.Interface = [| 0; 1; 3 |] @>
    test <@ ParamEdits.choices (device 4uy 22uy 6uy) ParamField.Protocol = [| 0..4 |] @>

[<Fact>]
let ``apply refuses what the reader does not offer or take, and rounds nothing`` () =
    let d = device 15uy 1uy 0uy
    let edit field value = [ { Field = field; Value = value } ]

    let message field value =
        try
            ParamEdits.apply d nfc (edit field value) |> ignore
            ""
        with :? ArgumentException as e ->
            e.Message

    test <@ (message ParamField.Bcc7Uid 1).Contains "does not offer" @>
    test <@ (message ParamField.Interface 2).Contains "takes 0, 1, 3, not 2" @>
    test <@ (message ParamField.OpenTime 150).Contains "steps of 100" @>
    test <@ (message ParamField.RestrictTm 2).Contains "takes 0, 1" @>
    test <@ (message ParamField.Mode 0).Contains "does not offer" @>
    test <@ (ParamEdits.apply d nfc (edit ParamField.OpenTime 3000)).OpenTime100ms = Nullable 30 @>

[<Fact>]
let ``between skips values the reader does not take`` () =
    let d = device 4uy 28uy 7uy
    let target = short.WithProtocol(7).WithInterface(2).WithRestrictTm(true)

    test
        <@
            ParamEdits.between d short target =
                [|
                    {
                        Field = ParamField.RestrictTm
                        Value = 1
                    }
                |]
        @>

[<Fact>]
let ``takes answers what apply accepts, so a stale edit can be dropped before it throws`` () =
    let d = device 4uy 28uy 7uy

    let takes f v =
        ParamEdits.takes d short { Field = f; Value = v }

    test <@ takes ParamField.Protocol 1 && takes ParamField.RestrictTm 1 @>

    test
        <@
            not (takes ParamField.Protocol 7)
            && not (takes ParamField.Interface 2)
            && not (takes ParamField.RestrictTm 2)
        @>

    test <@ not (takes ParamField.Mode 0) && not (takes ParamField.Rs485 1) @>
    // The open time is not in a 5-byte block, so it is not offered there.
    test <@ not (takes ParamField.OpenTime 1000) @>

    for f in ParamEdits.offered d short do
        for v in ParamEdits.choices d f do
            test <@ (ParamEdits.apply d short [ { Field = f; Value = v } ]).Length = short.Length @>

[<Fact>]
let ``a plan lists the edits its frame does not set as asked`` () =
    let d = device 15uy 1uy 0uy
    let zero = ParamBlock(hex "01 00 00 00 00 00 00 00 00")

    let edits =
        [
            {
                Field = ParamField.Protocol
                Value = 1
            }
            {
                Field = ParamField.OpenTime
                Value = 0
            }
        ]

    let compatible = ParamEdits.plan d zero edits WritePolicy.Compatible

    let kept =
        ParamEdits.plan
            d
            zero
            edits
            { WritePolicy.Compatible with
                KeepZeroOpenTime = true
            }

    test
        <@
            compatible.Unmet =
                [|
                    {
                        Field = ParamField.OpenTime
                        Value = 0
                    }
                |]
        @>

    test
        <@
            compatible.Expected.Protocol = 1
            && compatible.Expected.OpenTime100ms = Nullable 1
        @>

    test <@ compatible.Changes |> Array.exists (fun c -> c.Field = ParamField.OpenTime) @>
    test <@ kept.Unmet = [||] @>

[<Fact>]
let ``field values read as numbers and show as English text`` () =
    test <@ ParamFields.value nfc ParamField.OpenTime = Nullable 1000 @>
    test <@ ParamFields.value short ParamField.OpenTime = Nullable() @>
    test <@ ParamFields.text ParamField.OpenTime (Nullable 1000) = "1000 ms" @>
    test <@ ParamFields.text ParamField.Lock (Nullable 1) = "on" @>
    test <@ ParamFields.text ParamField.D4 (Nullable 0xA6) = "A6" @>
    test <@ ParamFields.text ParamField.D7 (Nullable()) = "absent" @>
    test <@ ParamFields.caption ParamField.Bcc7Uid = "Convert for Z5000" @>
    test <@ ParamFields.wiegandBits 1 false = "26" && ParamFields.wiegandBits 1 true = "24" @>
    test <@ ParamFields.wiegandBits 6 true = "34/58" @>

    test
        <@
            isNull (ParamFields.wiegandBits 0 false)
            && isNull (ParamFields.wiegandBits 7 false)
        @>