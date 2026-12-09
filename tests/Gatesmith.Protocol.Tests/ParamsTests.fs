/// Parameter block and V15 write rules (A_params). Sources noted per test.
module Gatesmith.Protocol.Tests.ParamsTests

open System
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Protocol.Tests.Fixtures

let device modelByte (build: byte) (minor: byte) =
    (DeviceInfo.tryDecode [| build; minor; 1uy; modelByte |]).Value

let caps modelByte build minor =
    Capabilities.ofDevice (device modelByte build minor)

/// Hex of the Write param frame's b0..b2.
let writeBytes (p: ParamBlock) c policy =
    let f = p.ToWriteFrame(c, policy)
    Hex.format f[4..6]

[<Fact>]
let ``spec example: model 1, everything off`` () =
    // spec-only: A §4 example
    let p = ParamBlock [| 0uy; 0uy; 0uy; 0uy |]
    test <@ Hex.format (p.ToWriteFrame(caps 1uy 11uy 0uy, WritePolicy.V15)) = "02 0B 09 1C 00 00 00 32 00" @>

[<Fact>]
let ``V15 drops unused bits and HID analysis on the full path`` () =
    // spec-only: A §4.2 (1) and (3)
    let p = ParamBlock [| 1uy; 0xFFuy; 0xFFuy; 0xFFuy |]
    test <@ writeBytes p (caps 4uy 28uy 7uy) WritePolicy.V15 = "DF 1D 07" @>

[<Fact>]
let ``Bcc7Uid survives only where V15 shows its checkbox`` () =
    // spec-only: A §3.3 version gates
    let p = ParamBlock [| 0uy; 0uy; 0uy; 0x04uy |]
    let b2 c = (p.ToWriteFrame(c, WritePolicy.V15))[6]
    test <@ b2 (caps 1uy 11uy 0uy) = 0x04uy @>
    test <@ b2 (caps 1uy 10uy 0uy) = 0x00uy @>
    test <@ b2 (caps 4uy 1uy 7uy) = 0x04uy @>
    test <@ b2 (caps 4uy 27uy 6uy) = 0x00uy @>
    test <@ b2 (caps 4uy 28uy 6uy) = 0x04uy @>

[<Fact>]
let ``policy flags restore what V15 would drop`` () =
    let p = ParamBlock [| 1uy; 0xFFuy; 0xFFuy; 0xFFuy |]

    let keepAll =
        { WritePolicy.V15 with
            KeepUnusedBits = true
            KeepHidAnalysis = true
            KeepHiddenBcc7Uid = true
        }

    test <@ writeBytes p (caps 4uy 1uy 6uy) keepAll = "FF FF FF" @>

[<Fact>]
let ``long frame: open time, and V15 turns 0 into 1`` () =
    // spec-only: A §4 (13-byte frame for models 13-16, t == 0 -> 1)
    let p = ParamBlock [| 0uy; 0x43uy; 0x05uy; 0x01uy; 0x7Euy; 0uy; 0uy; 0x7Fuy; 0uy |]
    let c = caps 15uy 0uy 0uy
    let f = p.ToWriteFrame(c, WritePolicy.V15)
    test <@ Hex.format f[0..10] = "02 0B 0D 1C 43 05 01 00 01 00 00" @>

    let g =
        p.WithOpenTime100ms(30).ToWriteFrame(c, { WritePolicy.V15 with KeepD4D7 = true })

    test <@ Hex.format g[4..10] = "43 05 01 7E 1E 00 7F" @>

[<Fact>]
let ``short path for EH models keeps HID analysis and zeroes b2`` () =
    // spec-only: A §4 short path
    let p = ParamBlock [| 0uy; 0xFFuy; 0xFFuy; 0xFFuy |]
    test <@ writeBytes p (caps 6uy 0uy 0uy) WritePolicy.V15 = "1F 13 00" @>

[<Fact>]
let ``Z-2 desktop readers and unknown models are not written`` () =
    let p = ParamBlock [| 0uy; 0uy; 0uy; 0uy |]
    raises<InvalidOperationException> <@ p.ToWriteFrame(caps 10uy 0uy 0uy, WritePolicy.V15) @>
    raises<InvalidOperationException> <@ p.ToWriteFrame(caps 3uy 0uy 0uy, WritePolicy.V15) @>

[<Fact>]
let ``the 5-byte CP-Z-2 reply has no open time`` () =
    // hardware: CP-Z-2 1.7.28
    let p = ParamBlock(hex "01 00 00 00 A6")
    // Unquote cannot evaluate Nullable members inside a quotation: bind them first.
    let openTime = Option.ofNullable p.OpenTime100ms
    let d4 = Option.ofNullable p.D4
    test <@ openTime = None && d4 = Some 0xA6uy @>
    raises<InvalidOperationException> <@ p.WithOpenTime100ms 10 @>

[<Fact>]
let ``capabilities for CP-Z-2 1.7.28`` () =
    let c = caps 4uy 28uy 7uy
    test <@ c.WritePath = WritePath.Full @>
    test <@ c.V15FilterWrite = FilterWriteKind.AutoOnly @>
    test <@ c.V15BootMode = BootMode.Old @>
    test <@ c.WiegandCount = 6 @>

[<Fact>]
let ``unknown model bytes`` () =
    let d = device 3uy 0uy 0uy
    test <@ not d.IsKnownModel && ModelName.v15 d.Model = "unknown" @>
    test <@ not (device 0x11uy 0uy 0uy).IsKnownModel @>