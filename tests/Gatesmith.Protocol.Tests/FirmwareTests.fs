/// Firmware files: the container, the banner and whether a file is for a reader (C §2, SPEC §7).
module Gatesmith.Protocol.Tests.FirmwareTests

open System
open System.Text
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol

/// A CP-Z-2 MF-I image's banner as the corpus has it (ironlogic_re REPORT §1); images are synthetic, as vendor files
/// stay out of the repo.
let private cpz2m = "cpz2m(1-65535) /bild 12:51 29.03.23 /code 13:00 29.03.23"

/// payload, banner, u32 banner length, u32 size (C §2).
let private rom (banner: string) (payload: int) =
    let text = Encoding.ASCII.GetBytes banner
    let size = payload + text.Length + 8

    Array.concat
        [
            Array.init payload byte
            text
            BitConverter.GetBytes(uint32 text.Length)
            BitConverter.GetBytes(uint32 size)
        ]

let private image (file: byte[]) =
    match (Rom.read file).Image with
    | null -> failwith "not read"
    | i -> i

let private device hex =
    match DeviceInfo.TryDecode(Hex.parse hex) with
    | null -> failwith "not decoded"
    | d -> d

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

    test <@ i.Product = "cpz2m" && i.Banner = cpz2m @>
    test <@ i.Stream = file && i.Size = file.Length @>
    test <@ mode = BootMode.Old && i.Records = 224 @>
    test <@ built = DateTime(2023, 3, 29, 12, 51, 0) @>
    test <@ Rom.madeFor i = [| "CP-Z-2 MF"; "CP-Z-2 MF-I" |] @>

[<Fact>]
let ``only the last N bytes the trailer names are sent, as the original does`` () =
    let file = Array.append [| 0xEEuy; 0xEEuy |] (rom cpz2m (2 * Rom.OldRecord))
    test <@ (image file).Stream = file[2..] @>

[<Fact>]
let ``files that are not firmware say why`` () =
    let problem (file: byte[]) = (Rom.read file).Problem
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
let ``a file fits only the readers its banner names, matched whole`` () =
    let cpz2 = image (rom cpz2m Rom.OldRecord)

    let matrix =
        image (rom "MIIimfi(1-65535) /bild 10:00 01.02.19 /code 10:00 01.02.19" Rom.OldRecord)

    let nfc = image (rom "cpz2nfc_2(1-65535) /build 10:00 01.02.24" Rom.NewRecord)
    let converter = image (rom "Z397V2(1-65535) /bild 10:00 01.02.19" Rom.OldRecord)
    let unknown = image (rom "cpz2(1-65535) /bild 10:00 01.02.19" Rom.OldRecord)

    test <@ Rom.fit cpz2mfi cpz2 = RomFit.Fits @>
    test <@ Rom.fit matrix2 matrix = RomFit.Fits @>
    // An old Matrix-II image says "cpz2m" too.
    test <@ Rom.fit matrix2 cpz2 = RomFit.Unsure @>
    test <@ Rom.fit cpz2mfi matrix = RomFit.OtherProduct @>
    test <@ Rom.fit cpz2mfi nfc = RomFit.OtherProduct @>

    test
        <@
            Rom.fit cpz2mfi converter = RomFit.OtherProduct
            && Rom.madeFor converter = [| "Z-397" |]
        @>

    test <@ Rom.fit cpz2mfi unknown = RomFit.Unknown && Rom.madeFor unknown = [||] @>
    test <@ (Rom.read (rom "cpz2(1-65535)" 5)).Problem = RomProblem.None @>

[<Fact>]
let ``the 32-bit family and Z-2 desktop readers are not installed yet`` () =
    let nfc = image (rom "cpz2nfc_2(1-65535) /build 10:00 01.02.24" (3 * Rom.NewRecord))
    let z2Image = image (rom "Z2_USB_MF-I_ST25 /build 10:00 01.02.24" Rom.NewRecord)
    let mode = nfc.Mode.GetValueOrDefault()

    test <@ mode = BootMode.New && nfc.Records = 3 @>
    test <@ Rom.fit matrix3nfc nfc = RomFit.NotYet @>
    test <@ Rom.fit z2 z2Image = RomFit.NotYet @>

[<Fact>]
let ``the time estimate follows the original's waits per record`` () =
    let i = image (rom cpz2m (223 * Rom.OldRecord))
    let seconds = (Rom.estimate i).TotalSeconds
    test <@ seconds > 120.0 && seconds < 135.0 @>