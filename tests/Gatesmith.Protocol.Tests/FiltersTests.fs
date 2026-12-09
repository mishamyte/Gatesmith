/// Filter block and filter write frames (B_filters).
module Gatesmith.Protocol.Tests.FiltersTests

open Xunit
open Swensen.Unquote
open Gatesmith.Protocol

let private blockWith (bytes: (int * byte) list) =
    let block = Array.zeroCreate<byte> 32

    for i, v in bytes do
        block[i] <- v

    FilterBlock block

[<Fact>]
let ``TLV for V15's FilterDefault matches the spec example`` () =
    // spec-only: B §3.1 example
    let expected =
        "02 07 3C 2C 02 EB 33 83 01 01 88 01 00 82 01 01 84 01 01 89 01 01 85 01 00 86 01 00 "
        + "87 01 01 90 01 01 91 01 01 92 01 01 93 01 00 95 01 00 94 01 00 8A 01 00 8B 01 00 8C 01 00 E6 0A"

    test <@ Hex.format (FilterWrite.tlv FilterSet.V15Default) = expected @>

[<Fact>]
let ``Zero polarity flips on models 1 and 2`` () =
    let b = blockWith [ 0, 0xAAuy; 1, 0x55uy; 0x10, 0x10uy ]
    test <@ (b.Decode false).Zero @>
    test <@ not (b.Decode true).Zero @>

[<Fact>]
let ``header check`` () =
    test <@ not (blockWith []).HasValidHeader @>

[<Fact>]
let ``V15 all-installed mask`` () =
    test <@ (blockWith [ 8, 0x02uy; 9, 0x02uy; 0x10, 0x30uy; 0x11, 0x36uy ]).V15AllInstalled @>
    test <@ not (blockWith [ 8, 0x02uy; 9, 0x02uy; 0x10, 0x20uy; 0x11, 0x36uy ]).V15AllInstalled @>

[<Fact>]
let ``Z-2 op-codes for V15's forced Z-2 state (v15-traffic, harness)`` () =
    test <@ FilterWrite.z2OpCodes FilterSet.V15Default = [ 0x01uy; 0x08uy; 0x0Duy; 0x13uy; 0x19uy; 0x17uy ] @>

[<Fact>]
let ``Z-2 op-codes: Filter 2 with exception, counter, everything off (spec-only)`` () =
    let s =
        { FilterSet.V15Default with
            Filter1 = false
            Filter2 = true
            Filter2Exception = true
            Counter = true
            CounterMake = true
            SmKey = false
            SmKeyPlus = false
        }

    test
        <@
            FilterWrite.z2OpCodes s =
                [
                    0x02uy
                    0x05uy
                    0x11uy
                    0x07uy
                    0x06uy
                    0x0Euy
                    0x10uy
                    0x0Auy
                    0x0Buy
                    0x0Duy
                    0x13uy
                    0x19uy
                    0x17uy
                ]
        @>

[<Fact>]
let ``V15 interlock: Filter 2 clears Filter 1, Filter 1 clears Filter 2 Exc (v15-screen, harness)`` () =
    let both =
        { FilterSet.V15Default with
            Filter2 = true
            Filter2Exception = true
        }

    let f1Exc =
        { FilterSet.V15Default with
            Filter2Exception = true
        }

    test
        <@
            not (both.WithV15Interlocks()).Filter1
            && (both.WithV15Interlocks()).Filter2Exception
        @>

    test
        <@
            (f1Exc.WithV15Interlocks()).Filter1
            && not (f1Exc.WithV15Interlocks()).Filter2Exception
        @>

let private plan modelByte (build: byte) auto filtersRead =
    let d = (DeviceInfo.tryDecode [| build; 0uy; 1uy; modelByte |]).Value
    (FilterPlan.decide d (Capabilities.ofDevice d) auto filtersRead).Path

[<Fact>]
let ``Set filter decision table follows V15 (B §3; v15-traffic, harness)`` () =
    test <@ plan 1uy 15uy false true = FilterWritePath.Refused @> // Matrix-II: "not supported"
    test <@ plan 1uy 15uy true true = FilterWritePath.Refused @> // the box does not help on 1/2
    test <@ plan 4uy 28uy false false = FilterWritePath.AutoSet @> // CP-Z-2: always 2C 00
    test <@ plan 13uy 1uy false false = FilterWritePath.Refused @> // "not read"
    test <@ plan 13uy 1uy true false = FilterWritePath.AutoSet @>
    test <@ plan 15uy 1uy false true = FilterWritePath.Tlv @>
    test <@ plan 15uy 1uy false false = FilterWritePath.Refused @>
    test <@ plan 15uy 1uy true true = FilterWritePath.AutoSet @> // the box wins over the TLV
    test <@ plan 10uy 1uy false false = FilterWritePath.Refused @> // Z-2: read-only in Gatesmith
    test <@ plan 6uy 1uy true false = FilterWritePath.Refused @>
    test <@ plan 3uy 1uy true true = FilterWritePath.Refused @> // unknown model

[<Fact>]
let ``filter diff uses V15's captions`` () =
    let after =
        FilterSet.V15Default.With(FilterField.Counter, true).With(FilterField.Zero, false)

    test
        <@
            FilterPlan.changes FilterSet.V15Default after =
                [
                    {
                        Field = "Zero"
                        Before = "on"
                        After = "off"
                    }
                    {
                        Field = "Counter"
                        Before = "off"
                        After = "on"
                    }
                ]
        @>

[<Fact>]
let ``With and Get cover every field`` () =
    for f in FilterPlan.fields do
        let off = FilterSet.V15Default.With(f, false)
        let on = off.With(f, true)
        test <@ not (off.Get f) && on.Get f @>