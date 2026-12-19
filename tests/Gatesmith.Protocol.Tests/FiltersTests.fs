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
let ``TLV for the default switches matches the spec example`` () =
    // spec-only: B §3.1 example
    let expected =
        "02 07 3C 2C 02 EB 33 83 01 01 88 01 00 82 01 01 84 01 01 89 01 01 85 01 00 86 01 00 "
        + "87 01 01 90 01 01 91 01 01 92 01 01 93 01 00 95 01 00 94 01 00 8A 01 00 8B 01 00 8C 01 00 E6 0A"

    test <@ Hex.format (FilterWrite.tlv FilterSet.Default) = expected @>

[<Fact>]
let ``Zero polarity flips on models 1 and 2 and the CP-Z-2`` () =
    let b = blockWith [ 0, 0xAAuy; 1, 0x55uy; 0x10, 0x10uy ]
    test <@ (b.Decode FilterLayout.Standard).Zero @>
    test <@ not (b.Decode FilterLayout.ZeroInverted).Zero @>
    test <@ not (b.Decode FilterLayout.CpZ2).Zero @>

/// Hardware, CP-Z-2 MF-I 1.7.20 (B §2.1, 2026-12-12): the block read after each parameters card, one switch changed
/// at a time, and after 2C 00. Arguments: bytes 8 and 9 (alike), 0x0F, 0x10, 0x11, 0x1F; the switches that are on.
[<Theory>]
[<InlineData("00 D2 00 26 80", "Zero Mf3 SmKey SmKeyPlus")>] // before: OTP1, OTP2, OTP2+ off
[<InlineData("00 D2 20 36 50", "Zero Otp2 Otp2Plus Mf3 SmKey SmKeyPlus")>] // OTP1 off, OTP2 on
[<InlineData("00 D2 20 16 70", "Zero Otp2 Otp2Plus SmKey SmKeyPlus")>] // MF3 off
[<InlineData("00 D2 30 16 60", "Otp2 Otp2Plus SmKey SmKeyPlus")>] // Zero off
[<InlineData("00 D2 10 16 80", "Otp2 SmKey SmKeyPlus")>] // OTP2+ off
[<InlineData("00 D2 10 14 82", "Otp2 SmKeyPlus")>] // SMK off
[<InlineData("00 D2 10 10 86", "Otp2")>] // SMK+ off
[<InlineData("00 D2 10 00 96", "")>] // OTP2 off, with OTP2+ asked on: OTP2+ stays off
[<InlineData("02 CE 20 36 50", "Zero Otp1 Otp2 Otp2Plus Mf3 SmKey SmKeyPlus")>] // 2C 00: the factory defaults
let ``the CP-Z-2 layout reads each parameters card as it was made`` (bytes: string) (on: string) =
    let b = Hex.parse bytes

    let block =
        Hex.parse "AA 55 01 04 00 00 60 54 00 00 FE 7F FE 7F 22 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00"

    block[8] <- b[0]
    block[9] <- b[0]
    block[0x0F] <- b[1]
    block[0x10] <- b[2]
    block[0x11] <- b[3]
    block[0x1F] <- b[4]
    let s = (FilterBlock block).Decode FilterLayout.CpZ2

    let shown =
        [
            "Zero", s.Zero
            "Otp1", s.Otp1
            "Otp2", s.Otp2
            "Otp2Plus", s.Otp2Plus
            "Mf3", s.Mf3
            "SmKey", s.SmKey
            "SmKeyPlus", s.SmKeyPlus
        ]
        |> List.filter snd
        |> List.map fst
        |> String.concat " "

    test <@ shown = on @>

[<Fact>]
let ``header check`` () =
    test <@ not (blockWith []).HasValidHeader @>

[<Fact>]
let ``all-installed mask`` () =
    test <@ (blockWith [ 8, 0x02uy; 9, 0x02uy; 0x10, 0x30uy; 0x11, 0x36uy ]).AllInstalled @>
    test <@ not (blockWith [ 8, 0x02uy; 9, 0x02uy; 0x10, 0x20uy; 0x11, 0x36uy ]).AllInstalled @>

[<Fact>]
let ``Z-2 op-codes for the default Z-2 state (reference-traffic, harness)`` () =
    test <@ FilterWrite.z2OpCodes FilterSet.Default = [| 0x01uy; 0x08uy; 0x0Duy; 0x13uy; 0x19uy; 0x17uy |] @>

/// One switch changed from the defaults on a parameters card, and the codes it sends: the seven clone filters were each
/// made into a card and read on a CP-Z-2 (hardware, B §2.1); the other four are the original's boxes (harness).
[<Theory>]
[<InlineData(FilterField.Otp1, "01 04 08 0D 13 19 17")>]
[<InlineData(FilterField.Otp2, "01 05 08 0D 13 19 17")>]
[<InlineData(FilterField.Otp2Plus, "01 07 08 0D 13 19 17")>]
[<InlineData(FilterField.Mf3, "01 11 08 0D 13 19 17")>]
[<InlineData(FilterField.Zero, "01 03 08 0D 13 19 17")>]
[<InlineData(FilterField.SmKey, "01 0A 0D 13 19 17")>]
[<InlineData(FilterField.SmKeyPlus, "01 08 0B 0D 13 19 17")>]
[<InlineData(FilterField.ILogic, "01 08 0C 13 19 17")>]
[<InlineData(FilterField.MPlus, "01 08 0D 12 19 17")>]
[<InlineData(FilterField.AllowAllLocalFilterWork, "01 08 0D 13 18 17")>]
[<InlineData(FilterField.LocalFilterEn, "01 08 0D 13 19 16")>]
let ``a parameters card switch flipped from the defaults sends its own code`` (field: FilterField, codes: string) =
    let card = FilterSet.Default.With(field, not (FilterSet.Default.Get field))
    test <@ Hex.format (FilterWrite.z2OpCodes card) = codes @>

[<Fact>]
let ``a parameters card carries eleven switches: not the filter mode or the counters`` () =
    let left = set FilterFields.all - set FilterFields.onCard

    test
        <@
            FilterFields.onCard.Length = 11
            && (Array.distinct FilterFields.onCard).Length = 11
        @>

    test
        <@
            left =
                set
                    [
                        FilterField.Filter1
                        FilterField.Filter2
                        FilterField.Filter2Exception
                        FilterField.Counter
                        FilterField.CounterMake
                        FilterField.CounterDelete
                    ]
        @>

[<Fact>]
let ``a parameters card lists its switches as the Filters page does`` () =
    let inPageOrder =
        FilterFields.all |> Array.filter (fun f -> Array.contains f FilterFields.onCard)

    test <@ FilterFields.onCard = inPageOrder @>

[<Fact>]
let ``a reader keeps OTP 2 Plus off without OTP 2, whatever the card says (hardware)`` () =
    let card otp2 plus =
        { FilterSet.Default with
            Otp2 = otp2
            Otp2Plus = plus
        }

    test <@ (FilterWrite.cardResult (card true true)).Otp2Plus @>
    test <@ not (FilterWrite.cardResult (card true false)).Otp2Plus @>
    test <@ FilterWrite.cardResult (card false true) = card false false @>

[<Fact>]
let ``without OTP 2 a card sends OTP 2 Plus as the original does, so the order switches were set in does not matter``
    ()
    =
    let card otp2 plus =
        { FilterSet.Default with
            Otp2 = otp2
            Otp2Plus = plus
        }

    test <@ Hex.format (FilterWrite.cardCodes (card false false)) = "01 05 08 0D 13 19 17" @>
    test <@ FilterWrite.cardCodes (card false true) = FilterWrite.cardCodes (card false false) @>
    test <@ Hex.format (FilterWrite.cardCodes (card true false)) = "01 07 08 0D 13 19 17" @>
    test <@ FilterWrite.cardCodes FilterSet.Default = FilterWrite.z2OpCodes FilterSet.Default @>

[<Fact>]
let ``a card sets only its own switches, and OTP 2 Plus only with OTP 2 on`` () =
    let noOtp2 = { FilterSet.Default with Otp2 = false }

    test <@ FilterFields.onCard |> Array.forall (FilterWrite.cardAllows FilterSet.Default) @>

    test
        <@
            not (FilterWrite.cardAllows noOtp2 FilterField.Otp2Plus)
            && FilterWrite.cardAllows noOtp2 FilterField.Otp1
        @>

    test <@ not (FilterWrite.cardAllows FilterSet.Default FilterField.Filter2) @>
    test <@ not (FilterWrite.cardAllows FilterSet.Default FilterField.Counter) @>

[<Fact>]
let ``a card's changes are what the reader takes, and only card switches make a card`` () =
    let noOtp2 = { FilterSet.Default with Otp2 = false }

    test <@ FilterPlan.cardChanges noOtp2 |> Array.map _.Field = [| FilterField.Otp2; FilterField.Otp2Plus |] @>
    test <@ FilterPlan.cardChanges FilterSet.Default = [||] @>
    test <@ FilterPlan.isCard noOtp2 @>

    test
        <@
            not (
                FilterPlan.isCard
                    { FilterSet.Default with
                        Filter2 = true
                    }
            )
        @>

[<Fact>]
let ``Z-2 op-codes: Filter 2 with exception, counter, everything off (spec-only)`` () =
    let s =
        { FilterSet.Default with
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
            FilterWrite.z2OpCodes s |> List.ofArray =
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
let ``interlock: Filter 2 clears Filter 1, Filter 1 clears Filter 2 Exc (reference-screen, harness)`` () =
    let both =
        { FilterSet.Default with
            Filter2 = true
            Filter2Exception = true
        }

    let f1Exc =
        { FilterSet.Default with
            Filter2Exception = true
        }

    test <@ not (both.WithInterlocks()).Filter1 && (both.WithInterlocks()).Filter2Exception @>

    test
        <@
            (f1Exc.WithInterlocks()).Filter1
            && not (f1Exc.WithInterlocks()).Filter2Exception
        @>

let private plan modelByte (build: byte) auto filtersRead =
    let d = (DeviceInfo.tryDecode [| build; 0uy; 1uy; modelByte |]).Value

    (FilterPlan.decide
        {
            Device = d
            Auto = auto
            FiltersRead = filtersRead
        })
        .Path

[<Fact>]
let ``Set filter decision table matches the original (B §3; reference-traffic, harness)`` () =
    test <@ plan 1uy 15uy false true = FilterWritePath.Refused @> // Matrix-II: "not supported"
    test <@ plan 1uy 15uy true true = FilterWritePath.Refused @> // auto does not help on 1/2
    test <@ plan 4uy 28uy false false = FilterWritePath.AutoSet @> // CP-Z-2: always 2C 00
    test <@ plan 13uy 1uy false false = FilterWritePath.Refused @> // "not read"
    test <@ plan 13uy 1uy true false = FilterWritePath.AutoSet @>
    test <@ plan 15uy 1uy false true = FilterWritePath.Tlv @>
    test <@ plan 15uy 1uy false false = FilterWritePath.Refused @>
    test <@ plan 15uy 1uy true true = FilterWritePath.AutoSet @> // auto wins over the TLV
    test <@ plan 10uy 1uy false false = FilterWritePath.ParametersCard @> // Z-2: a parameters card
    test <@ plan 10uy 1uy true false = FilterWritePath.ParametersCard @> // auto does not apply to a card
    test <@ plan 11uy 1uy false false = FilterWritePath.ParametersCard @>
    test <@ plan 12uy 1uy false false = FilterWritePath.Refused @> // takes no codes, as in the original
    test <@ plan 12uy 1uy true false = FilterWritePath.Refused @>
    test <@ plan 6uy 1uy true false = FilterWritePath.Refused @>
    test <@ plan 3uy 1uy true true = FilterWritePath.Refused @> // unknown model

[<Fact>]
let ``filter diff uses the display captions`` () =
    let after =
        FilterSet.Default.With(FilterField.Counter, true).With(FilterField.Zero, false)

    test
        <@
            FilterPlan.changes FilterSet.Default after
            |> Array.map (fun c -> c.Caption, c.BeforeText, c.AfterText)
                =
                [| "Zero", "on", "off"; "Counter", "off", "on" |]
        @>

[<Fact>]
let ``With and Get cover every field`` () =
    for f in FilterFields.all do
        let off = FilterSet.Default.With(f, false)
        let on = off.With(f, true)
        test <@ not (off.Get f) && on.Get f @>