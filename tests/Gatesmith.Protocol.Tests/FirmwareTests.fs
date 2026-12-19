/// Firmware files: the container, the banner and whether a file is for a reader (C §2, SPEC §7).
module Gatesmith.Protocol.Tests.FirmwareTests

open System
open System.Text
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Protocol.Tests.Fixtures

/// A CP-Z-2 MF-I image's banner as the corpus has it (ironlogic_re REPORT §1); images are synthetic, as vendor files
/// stay out of the repo.
let private cpz2m = "cpz2m(1-65535) /bild 12:51 29.03.23 /code 13:00 29.03.23"

let private image (file: byte[]) =
    match (Rom.read file).Image with
    | null -> failwith "not read"
    | i -> i

let private problem (file: byte[]) = (Rom.read file).Problem

let private device hex =
    match DeviceInfo.TryDecode(Hex.parse hex) with
    | null -> failwith "not decoded"
    | d -> d

let private cpz2mf = device "00 00 00 00"
let private cpz2mfi = device "1C 07 01 04"
let private matrix2 = device "0F 00 00 01"
let private matrix3nfc = device "01 00 01 0F"
let private z2 = device "01 00 01 0B"

[<Fact>]
let ``a CP-Z-2 image is read whole, in old-type records with the trailer in the last`` () =
    let file = rom cpz2m (223 * Rom.OldRecord)
    let i = image file
    let built = i.Built.GetValueOrDefault()
    let mode = i.Mode.GetValueOrDefault()
    let stream = i.Stream.ToArray()

    test <@ i.Product = "cpz2m" && i.Banner = cpz2m @>
    test <@ stream = file && i.Size = file.Length @>
    test <@ mode = BootMode.Old && i.Records = 224 @>
    test <@ built = DateTime(2023, 3, 29, 12, 51, 0) @>
    test <@ Rom.madeFor i = [| "CP-Z-2 MF-I" |] @>

[<Fact>]
let ``only the last N bytes the trailer names are sent, as the original does`` () =
    let file = Array.append [| 0xEEuy; 0xEEuy |] (rom cpz2m (2 * Rom.OldRecord))
    let stream = (image file).Stream.ToArray()
    test <@ stream = file[2..] @>

[<Fact>]
let ``files that are not firmware say why`` () =
    let file = rom cpz2m Rom.OldRecord
    let badSize = Array.copy file
    badSize[badSize.Length - 4] <- 0xFFuy
    let badBanner = Array.copy file
    badBanner[Rom.OldRecord + 3] <- 0x07uy

    test <@ problem [| 1uy; 2uy |] = RomProblem.TooShort @>
    test <@ problem badSize = RomProblem.BadTrailer @>
    test <@ problem badBanner = RomProblem.BadBanner @>
    test <@ problem (rom cpz2m (Rom.OldRecord + 1)) = RomProblem.BadLength @>
    test <@ problem (rom "cpz2nfc_2(1) /build 10:00 01.02.24" Rom.OldRecord) = RomProblem.BadLength @>
    test <@ problem file = RomProblem.None @>

[<Fact>]
let ``a file with no payload, broken size fields or too many records is not read`` () =
    let file = rom cpz2m Rom.OldRecord
    let bannerLength = Encoding.ASCII.GetByteCount cpz2m

    let withU32 at (value: uint32) =
        let copy = Array.copy file
        BitConverter.GetBytes(value).CopyTo(copy, copy.Length - at)
        copy

    let padded =
        Array.concat
            [
                Array.init Rom.OldRecord byte
                Encoding.ASCII.GetBytes cpz2m
                [| 0uy; 0uy |]
                BitConverter.GetBytes(uint32 (bannerLength + 2))
                BitConverter.GetBytes(uint32 (Rom.OldRecord + bannerLength + 10))
            ]

    let inner = Array.copy padded
    inner[Rom.OldRecord + 5] <- 0uy

    test <@ problem (rom cpz2m 0) = RomProblem.BadLength @>
    test <@ problem (withU32 8 0u) = RomProblem.BadTrailer @>
    test <@ problem (withU32 8 256u) = RomProblem.BadTrailer @>
    test <@ problem (withU32 4 (uint32 (bannerLength + 7))) = RomProblem.BadTrailer @>
    test <@ problem padded = RomProblem.None && (image padded).Banner = cpz2m @>
    test <@ problem inner = RomProblem.BadBanner @>
    // The old bootloader's record index is one byte (C §5.1): 256 records go, 257 do not.
    test <@ problem (rom "Z397V2(1) /bild 10:00 01.02.19" (255 * Rom.OldRecord)) = RomProblem.None @>
    test <@ problem (rom "Z397V2(1) /bild 10:00 01.02.19" (256 * Rom.OldRecord)) = RomProblem.BadLength @>

[<Fact>]
let ``a banner may be up to 255 bytes long`` () =
    // "MIIimfi(1-65535) " is 17 bytes.
    let banner length =
        "MIIimfi(1-65535) " + String('x', length - 17)

    test <@ problem (rom (banner 255) Rom.OldRecord) = RomProblem.None @>
    test <@ problem (rom (banner 256) Rom.OldRecord) = RomProblem.BadTrailer @>

[<Fact>]
let ``a file fits only the readers its banner names, matched whole`` () =
    let matrix =
        image (rom "MIIimfi(1-65535) /bild 10:00 01.02.19 /code 10:00 01.02.19" Rom.OldRecord)

    let nfc = image (rom "cpz2nfc_2(1-65535) /build 10:00 01.02.24" Rom.NewRecord)
    let converter = image (rom "Z397V2(1-65535) /bild 10:00 01.02.19" Rom.OldRecord)
    let unknown = image (rom "cpz2(1-65535) /bild 10:00 01.02.19" Rom.OldRecord)

    test <@ Rom.fit matrix2 matrix = RomFit.Fits @>
    test <@ Rom.fit cpz2mfi matrix = RomFit.OtherProduct @>
    test <@ Rom.fit cpz2mfi nfc = RomFit.OtherProduct @>

    test
        <@
            Rom.fit cpz2mfi converter = RomFit.OtherProduct
            && Rom.madeFor converter = [| "Z-397" |]
        @>

    test <@ Rom.fit cpz2mfi unknown = RomFit.Unknown && Rom.madeFor unknown = [||] @>
    test <@ problem (rom "cpz2(1-65535)" 5) = RomProblem.None @>

[<Fact>]
let ``a "cpz2m" file over 16 KB is for the CP-Z-2 MF-I alone, one of 16 KB or less may be for any of three`` () =
    // CP-Z-2 images say "cpz2m", and so do two small ones, an old Matrix-II one among them. 124 records of 132 bytes,
    // an 8- or 9-byte banner and its two u32 fields: 16 384 bytes and one more, in as many records.
    let small = image (rom "cpz2m(1)" (124 * Rom.OldRecord))
    let large = image (rom "cpz2m(12)" (124 * Rom.OldRecord))

    test
        <@
            small.Size = Rom.SmallImage
            && large.Size = Rom.SmallImage + 1
            && small.Records = large.Records
        @>

    test
        <@
            Rom.fit cpz2mf small = RomFit.Unsure
            && Rom.fit cpz2mfi small = RomFit.Unsure
            && Rom.fit matrix2 small = RomFit.Unsure
        @>

    test <@ Rom.madeFor small = [| "CP-Z-2 MF"; "CP-Z-2 MF-I"; "Matrix-II MF-I" |] @>
    test <@ Rom.fit cpz2mfi large = RomFit.Fits && Rom.madeFor large = [| "CP-Z-2 MF-I" |] @>

    test
        <@
            Rom.fit matrix2 large = RomFit.OtherProduct
            && Rom.fit cpz2mf large = RomFit.OtherProduct
        @>

[<Fact>]
let ``a banner whose first word only starts like a known one is not that product`` () =
    let fit (reader: DeviceInfo) banner =
        Rom.fit reader (image (rom banner Rom.OldRecord))

    test <@ fit cpz2mfi "cpz2mx(1-65535)" = RomFit.Unknown @>
    test <@ fit cpz2mfi "cpz2m_2(1-65535)" = RomFit.Unknown @>
    test <@ fit matrix2 "MIIimfi2(1-65535)" = RomFit.Unknown @>
    test <@ fit matrix3nfc "cpz2nfc(1-65535)" = RomFit.Unknown @>
    test <@ fit matrix2 "MIIimfi /bild 10:00 01.02.19" = RomFit.Fits @>
    test <@ fit matrix2 "MIIimfi/bild 10:00 01.02.19" = RomFit.Fits @>

[<Fact>]
let ``the 32-bit family and Z-2 desktop readers are not installed yet`` () =
    let nfc = image (rom "cpz2nfc_2(1-65535) /build 10:00 01.02.24" (3 * Rom.NewRecord))
    let z2Image = image (rom "Z2_USB_MF-I_ST25 /build 10:00 01.02.24" Rom.NewRecord)
    let mode = nfc.Mode.GetValueOrDefault()

    test <@ mode = BootMode.New && nfc.Records = 3 @>
    test <@ Rom.fit matrix3nfc nfc = RomFit.NotYet @>
    test <@ Rom.fit z2 z2Image = RomFit.NotYet @>

[<Fact>]
let ``a reader says before any file whether Gatesmith updates it: the 8-bit family only`` () =
    let updates (d: DeviceInfo) =
        (Capabilities.ofDevice d).UpdatesFirmware

    test <@ updates cpz2mf && updates cpz2mfi && updates matrix2 @>
    test <@ not (updates matrix3nfc) && not (updates z2) @>
    test <@ not (updates (device "01 00 01 0D")) && not (updates (device "01 00 01 10")) @>

[<Fact>]
let ``the time estimate counts old-type records as a reader took them`` () =
    let i = image (rom cpz2m (223 * Rom.OldRecord))
    let seconds = (Rom.estimate i).TotalSeconds
    // 224 records at 0.51 s, as a CP-Z-2 MF-I took them (TESTPLAN L7).
    test <@ abs (seconds - 224.0 * 0.51) < 0.001 @>

[<Fact>]
let ``the time estimate counts SLIP blocks from the waits and the frame`` () =
    let i = image (rom "cpz2nfc_2(1-65535) /build 10:00 01.02.24" (3 * Rom.NewRecord))
    let seconds = (Rom.estimate i).TotalSeconds
    // 3 blocks of 20 + 400 ms plus a 264-byte frame at 960 bytes a second (C §5, §7).
    test <@ abs (seconds - 3.0 * (0.42 + 264.0 / 960.0)) < 0.001 @>