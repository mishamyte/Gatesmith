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