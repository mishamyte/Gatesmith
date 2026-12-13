/// Parameter block and the compatible write rules (A_params). Sources noted per test.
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
    test <@ Hex.format (p.ToWriteFrame(caps 1uy 11uy 0uy, WritePolicy.Compatible)) = "02 0B 09 1C 00 00 00 32 00" @>

[<Fact>]
let ``the compatible write drops unused bits and HID analysis on the full path`` () =
    // spec-only: A §4.2 (1) and (3)
    let p = ParamBlock [| 1uy; 0xFFuy; 0xFFuy; 0xFFuy |]
    test <@ writeBytes p (caps 4uy 28uy 7uy) WritePolicy.Compatible = "DF 1D 07" @>

[<Fact>]
let ``Bcc7Uid survives only where the version gate shows it`` () =
    // spec-only: A §3.3 version gates
    let p = ParamBlock [| 0uy; 0uy; 0uy; 0x04uy |]

    let b2 c =
        (p.ToWriteFrame(c, WritePolicy.Compatible))[6]

    test <@ b2 (caps 1uy 11uy 0uy) = 0x04uy @>
    test <@ b2 (caps 1uy 10uy 0uy) = 0x00uy @>
    test <@ b2 (caps 4uy 1uy 7uy) = 0x04uy @>
    test <@ b2 (caps 4uy 27uy 6uy) = 0x00uy @>
    test <@ b2 (caps 4uy 28uy 6uy) = 0x04uy @>

[<Fact>]
let ``policy flags keep what the compatible write drops`` () =
    let p = ParamBlock [| 1uy; 0xFFuy; 0xFFuy; 0xFFuy |]

    let keepAll =
        { WritePolicy.Compatible with
            KeepUnusedBits = true
            KeepHidAnalysis = true
            KeepHiddenBcc7Uid = true
        }

    test <@ writeBytes p (caps 4uy 1uy 6uy) keepAll = "FF FF FF" @>

[<Fact>]
let ``long frame: open time, and 0 becomes 1`` () =
    // spec-only: A §4 (13-byte frame for models 13-16, t == 0 -> 1)
    let p = ParamBlock [| 0uy; 0x43uy; 0x05uy; 0x01uy; 0x7Euy; 0uy; 0uy; 0x7Fuy; 0uy |]
    let c = caps 15uy 0uy 0uy
    let f = p.ToWriteFrame(c, WritePolicy.Compatible)
    test <@ Hex.format f[0..10] = "02 0B 0D 1C 43 05 01 00 01 00 00" @>

    let g =
        p
            .WithOpenTime100ms(30)
            .ToWriteFrame(
                c,
                { WritePolicy.Compatible with
                    KeepD4D7 = true
                }
            )

    test <@ Hex.format g[4..10] = "43 05 01 7E 1E 00 7F" @>

[<Fact>]
let ``short path for EH models keeps HID analysis and zeroes b2`` () =
    // spec-only: A §4 short path
    let p = ParamBlock [| 0uy; 0xFFuy; 0xFFuy; 0xFFuy |]
    test <@ writeBytes p (caps 6uy 0uy 0uy) WritePolicy.Compatible = "1F 13 00" @>

[<Fact>]
let ``Z-2 desktop readers and unknown models are not written`` () =
    let p = ParamBlock [| 0uy; 0uy; 0uy; 0uy |]
    raises<InvalidOperationException> <@ p.ToWriteFrame(caps 10uy 0uy 0uy, WritePolicy.Compatible) @>
    raises<InvalidOperationException> <@ p.ToWriteFrame(caps 3uy 0uy 0uy, WritePolicy.Compatible) @>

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
    test <@ c.FilterWrite = FilterWriteKind.AutoOnly @>
    test <@ c.BootMode = BootMode.Old @>
    test <@ c.WiegandCount = 6 @>

/// The original reads 2B on models 1/2/15/16 (B §2), Gatesmith also on model 4: no model is both, so
/// `ReadResult.FiltersNeedMasterMode` and `FirmwareRefusesFilters` never both hold.
[<Fact>]
let ``no model reads its filters both as the original does and beyond it`` () =
    let both =
        [
            for m in 0uy .. 255uy do
                for build, minor in [ 0uy, 0uy; 5uy, 6uy; 13uy, 6uy; 20uy, 7uy; 28uy, 7uy; 0uy, 255uy ] do
                    let c = caps m build minor

                    if c.ReadsFilters && c.AlsoReadsFilters then
                        m, build, minor
        ]

    test <@ both = [] @>

[<Fact>]
let ``unknown model bytes`` () =
    let d = device 3uy 0uy 0uy
    let known = d.Model.HasValue
    let aboveKnown = (device 0x11uy 0uy 0uy).Model.HasValue
    test <@ not known && ModelName.ofDevice d = "unknown" && not aboveKnown @>
    test <@ d = device 3uy 0uy 0uy && d <> device 3uy 1uy 0uy @>

let private change (field: string) (before: string) (after: string) = field, before, after

/// Changes as (caption, before, after) text, as the CLI shows them.
let private texts (changes: ParamChange[]) =
    changes
    |> Array.map (fun c -> c.Caption, c.BeforeText, c.AfterText)
    |> List.ofArray

[<Fact>]
let ``the write diff shows what the rebuild drops without being asked`` () =
    // reference-traffic (harness m4-1.6.22-ones-write): Bcc7 hidden on 1.6.22, so the write has d3 = 03
    let p = ParamBlock [| 1uy; 0uy; 0x02uy; 0x07uy |]
    let frame = p.ToWriteFrame(caps 4uy 22uy 6uy, WritePolicy.Compatible)

    test
        <@
            texts (ParamWrite.changes p frame) =
                [ change "HID analysis" "on" "off"; change "Convert for Z5000" "on" "off" ]
        @>

[<Fact>]
let ``long frame: written bytes cover d1..d7, and the 0 -> 1 open time shows in the diff`` () =
    // reference-traffic (harness m15-1.0.1-zero-write): t = 0 is sent as 1
    let p = ParamBlock(Array.zeroCreate 9)
    let frame = p.ToWriteFrame(caps 15uy 1uy 0uy, WritePolicy.Compatible)
    test <@ ParamWrite.writtenIndexes p frame = [| 1..7 |] @>
    test <@ texts (ParamWrite.changes p frame) = [ change "Open time" "0 ms" "100 ms" ] @>

[<Fact>]
let ``short frame on a 5-byte block writes d1..d3 and predicts the check byte d4 (hardware: A6 -> A5)`` () =
    let p = ParamBlock(hex "01 00 00 00 A6")

    let frame =
        p.WithRestrictTm(true).ToWriteFrame(caps 1uy 15uy 0uy, WritePolicy.Compatible)

    test <@ ParamWrite.writtenIndexes p frame = [| 1; 2; 3 |] @>
    test <@ Hex.format (ParamWrite.expectedAfter p frame).Raw = "01 00 01 00 A5" @>
    test <@ texts (ParamWrite.changes p frame) = [ change "Restrict TM" "off" "on" ] @>

[<Fact>]
let ``read-back checks split into written fields and everything else`` () =
    let p = ParamBlock(hex "01 00 00 00 A6")

    let frame =
        p.WithRestrictTm(true).ToWriteFrame(caps 1uy 15uy 0uy, WritePolicy.Compatible)

    let lost = ParamBlock(hex "00 00 00 00 A7")
    test <@ texts (ParamWrite.mismatches p frame lost) = [ change "Restrict TM" "on" "off" ] @>

    test <@ texts (ParamWrite.changedElsewhere p frame lost) = [ change "Mode" "1" "0"; change "d4" "A5" "A7" ] @>

    test <@ texts (ParamWrite.mismatches p frame (ParamBlock(hex "01 00 01 00"))) = [ change "2A length" "5" "4" ] @>

[<Fact>]
let ``blocks are equal when their bytes are`` () =
    let a = ParamBlock(hex "01 00 00 00 A6")

    test
        <@
            a = ParamBlock(hex "01 00 00 00 A6")
            && a.GetHashCode() = (ParamBlock(hex "01 00 00 00 A6")).GetHashCode()
        @>

    test <@ a <> ParamBlock(hex "01 00 00 00 A6 00") && a <> a.WithRestrictTm(true) @>
    test <@ FilterBlock(Array.zeroCreate 32) = FilterBlock(Array.zeroCreate 32) @>

[<Fact>]
let ``policy builders change one flag`` () =
    let p =
        { WritePolicy.Compatible with
            KeepD4D7 = true
        }

    test
        <@
            p.KeepD4D7
            && p =
                { WritePolicy.Compatible with
                    KeepD4D7 = true
                }
        @>

[<Fact>]
let ``every known model has a product name`` () =
    let known = [ 0; 1; 2; 4; 6; 7; 10; 11; 12; 13; 14; 15; 16 ]
    test <@ known |> List.forall (fun m -> (ModelName.display (enum<Model> m)).Length > 0) @>
    test <@ ModelName.display Model.Cpz2Mfi = "CP-Z-2 MF-I" @>