namespace Gatesmith.Protocol

open System
open System.Buffers.Binary
open System.Globalization
open System.Text
open System.Text.RegularExpressions

/// Why a file is not a firmware image Gatesmith can read (C §2).
type RomProblem =
    | None = 0
    /// Shorter than the two u32 size fields at its end (8 bytes).
    | TooShort = 1
    /// The size fields do not fit the file, or the banner length is 0 or over 255 (known banners are 56-68 bytes,
    /// REPORT §14).
    | BadTrailer = 2
    /// The build banner is not plain text.
    | BadBanner = 3
    /// The payload is empty or not whole records of its family (132 bytes for the 8-bit family, 262 for the 32-bit
    /// one), or longer than the 8-bit family's record index counts (256 records, C §5.1): a file damaged or cut
    /// short, as only a known banner gets here.
    | BadLength = 4

/// Whether a firmware image is for a reader, by its banner and, for "cpz2m", its size (SPEC §7, audit item 2).
type RomFit =
    /// Images with this banner (and, for "cpz2m", of this size) are made for this reader's model only.
    | Fits = 0
    /// Images for this reader's model and for others carry this banner, so the file may be for another reader (a
    /// "cpz2m" image of 16 KB or less may be for a CP-Z-2 or an old Matrix-II MF-I).
    | Unsure = 1
    /// Made for another product.
    | OtherProduct = 2
    /// For this reader, or possibly for it, but Gatesmith does not install it yet: the 32-bit family (no capture
    /// yet), or a Z-2 desktop reader (no updates in v1).
    | NotYet = 3
    /// The banner names no product Gatesmith knows, or the reader's model is unknown.
    | Unknown = 4

/// A firmware file (`.rom`, C §2): encrypted payload, then the trailer: ASCII build banner, u32 banner length, u32
/// size. The original configurator streams the last `size` bytes of the file (in every known image, the whole file).
[<Sealed; AllowNullLiteral(false)>]
type RomImage
    internal
    (stream: byte[], banner: string, product: string, built: Nullable<DateTime>, mode: Nullable<BootMode>, records: int)
    =

    /// The last `size` bytes of the file, as the original configurator streams them (C §2), read-only. The 8-bit
    /// family sends all of them in old-type records, the 32-bit family only the payload's blocks.
    member _.Stream = ReadOnlyMemory<byte> stream

    /// The length of `Stream` (the size field at the end of the file).
    member _.Size = stream.Length

    /// The build banner, e.g. "cpz2m(1-65535) /bild 12:51 29.03.23 /code 13:00 29.03.23".
    member _.Banner = banner

    /// The banner's first word, which names the product ("cpz2m"). Matched whole: "cpz2" starts banners of both
    /// families.
    member _.Product = product

    /// When it was built ("/bild" or "/build" in the banner), when the banner says.
    member _.Built = built

    /// The bootloader mode of the banner's family (C §2, container sizes; REPORT §14), when the product is known.
    member _.Mode = mode

    /// The records it is sent in (132 bytes each in the old mode, 262-byte blocks in the new one); 0 when the product
    /// is unknown.
    member _.Records = records

/// A file read as a firmware image: the image, or why it is not one.
type RomRead =
    {
        Image: RomImage | null
        Problem: RomProblem
    }

[<RequireQualifiedAccess>]
module Rom =

    /// File bytes per old-type record (the frame is 139 bytes, C §5.1).
    [<Literal>]
    let OldRecord = 132

    /// Bytes per block of the 32-bit family (C §2, container sizes).
    [<Literal>]
    let NewRecord = 262

    /// The most old-type records the bootloader's one-byte index counts (C §5.1).
    [<Literal>]
    let MaxOldRecords = 256

    type private Product =
        {
            Token: string
            Mode: BootMode
            /// The readers images with this banner are made for, or may be (with `Large` set: those of `SmallImage`
            /// bytes or less).
            Models: Model list
            /// The readers, some of `Models`, images over `SmallImage` bytes with this banner are made for; None when
            /// the size makes no difference.
            Large: Model list option
            /// A product that is not one of the readers, by name.
            Name: string
        }

    /// The image size (`RomImage.Size`, the whole file in every known one) above which a "cpz2m" image is the CP-Z-2
    /// MF-I's (see `products`): an old CP-Z-2 board's ATmega168 has 16 KB of flash, its bootloader included
    /// (ironlogic_re REPORT, addendum 3), so no larger image fits one. It splits the known images: 14 848 and 14 980
    /// bytes below, 21 976 and up above.
    [<Literal>]
    let SmallImage = 16384

    /// The banners of the known images (ironlogic_re REPORT §14). "cpz2m" is on the CP-Z-2 MF-I images (21 976 to
    /// 29 632 bytes), on an old Matrix-II MF-I image (2017, 14 848 bytes) and on one said to be for
    /// newer readers (14 980 bytes; REPORT, addendum 3): no reader can be sure of a file that small. A larger one is
    /// taken as the CP-Z-2 MF-I's: every known one is, and it is larger than any known Matrix-II image.
    let private products =
        [
            {
                Token = "cpz2m"
                Mode = BootMode.Old
                Models = [ Model.Cpz2Mf; Model.Cpz2Mfi; Model.Matrix2Mfi ]
                Large = Some [ Model.Cpz2Mfi ]
                Name = ""
            }
            {
                Token = "MIIimfi"
                Mode = BootMode.Old
                Models = [ Model.Matrix2Mfi ]
                Large = None
                Name = ""
            }
            {
                Token = "cpz2nfc_2"
                Mode = BootMode.New
                Models = [ Model.Matrix3Nfc; Model.Cpz2Nfc ]
                Large = None
                Name = ""
            }
            {
                Token = "Z2_USB_MF-I_ST25"
                Mode = BootMode.New
                Models = [ Model.Z2UsbMf; Model.Z2Mfi ]
                Large = None
                Name = ""
            }
            {
                Token = "Z397V2"
                Mode = BootMode.Old
                Models = []
                Large = None
                Name = "Z-397"
            }
            {
                Token = "CP-Z-1-GSM"
                Mode = BootMode.New
                Models = []
                Large = None
                Name = "CP-Z-1 GSM"
            }
        ]

    let private productOf (token: string) =
        products |> List.tryFind (fun p -> p.Token = token)

    /// The readers `image`, of product `p`, is made for, or may be.
    let private modelsFor (p: Product) (image: RomImage) =
        match p.Large with
        | Some models when image.Size > SmallImage -> models
        | _ -> p.Models

    let private builtAt =
        Regex(@"/bu?ild (\d\d:\d\d \d\d\.\d\d\.\d\d)", RegexOptions.CultureInvariant)

    let private built (banner: string) =
        let m = builtAt.Match banner

        match
            DateTime.TryParseExact(
                m.Groups[1].Value,
                "HH:mm dd.MM.yy",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None
            )
        with
        | true, at when m.Success -> Nullable at
        | _ -> Nullable()

    /// Takes the last N bytes of `file`, N from the final u32, as the original configurator streams them (C §2), and
    /// checks the size fields, the banner and, for a known banner, that the payload is whole records of its family
    /// (SPEC §7 item 2). An unknown banner reads with no mode and 0 records.
    [<CompiledName("Read")>]
    let read (file: byte[]) : RomRead =
        let fail problem = { Image = null; Problem = problem }

        if isNull (box file) || file.Length < 8 then
            fail RomProblem.TooShort
        else
            let u32 at =
                int64 (BinaryPrimitives.ReadUInt32LittleEndian(ReadOnlySpan(file, at, 4)))

            let size = u32 (file.Length - 4)
            let bannerLength = u32 (file.Length - 8)

            if
                size > int64 file.Length
                || bannerLength < 1L
                || bannerLength > 255L
                || bannerLength + 8L > size
            then
                fail RomProblem.BadTrailer
            else
                let size = int size
                let bannerLength = int bannerLength
                let text = file[file.Length - 8 - bannerLength .. file.Length - 9]
                // Zero bytes after the text are allowed; anything else must be printable ASCII.
                let trimmed = Array.rev text |> Array.skipWhile ((=) 0uy) |> Array.rev

                if
                    trimmed.Length = 0
                    || trimmed |> Array.exists (fun b -> b < 0x20uy || b > 0x7Euy)
                then
                    fail RomProblem.BadBanner
                else
                    let banner = Encoding.ASCII.GetString trimmed
                    let token = banner.Split([| '('; ' '; '/' |], 2)[0]
                    let stream = file[file.Length - size ..]
                    let payload = size - bannerLength - 8

                    let image mode records =
                        RomImage(stream, banner, token, built banner, mode, records)

                    match productOf token with
                    | Option.None ->
                        {
                            Image = image (Nullable()) 0
                            Problem = RomProblem.None
                        }
                    | Some p ->
                        // Old-type records cover the whole stream, the trailer in the last one, as the original
                        // configurator sends it (C §5.1; SPEC §4 item 14). The 32-bit bootloader pulls blocks by
                        // number, and only the payload's are sent (C §4.3, §6.4).
                        let unit, records =
                            if p.Mode = BootMode.Old then
                                OldRecord, (size + OldRecord - 1) / OldRecord
                            else
                                NewRecord, payload / NewRecord

                        if
                            payload <= 0
                            || payload % unit <> 0
                            || (p.Mode = BootMode.Old && records > MaxOldRecords)
                        then
                            fail RomProblem.BadLength
                        else
                            {
                                Image = image (Nullable p.Mode) records
                                Problem = RomProblem.None
                            }

    /// Whether `image` is for `device`, by its banner and, for "cpz2m", its size.
    [<CompiledName("Fit")>]
    let fit (device: DeviceInfo) (image: RomImage) : RomFit =
        match productOf image.Product with
        | Some p when device.Model.HasValue ->
            let m = device.Model.Value
            let models = modelsFor p image

            if not (List.contains m models) then
                RomFit.OtherProduct
            elif p.Mode = BootMode.New || not (Capabilities.ofDevice device).ReadsParams then
                RomFit.NotYet
            elif models = [ m ] then
                RomFit.Fits
            else
                RomFit.Unsure
        | _ -> RomFit.Unknown

    /// The products `image` is made for, or may be, by name; empty when its banner is unknown.
    [<CompiledName("MadeFor")>]
    let madeFor (image: RomImage) : string[] =
        match productOf image.Product with
        | Some p ->
            [|
                yield! modelsFor p image |> List.map ModelName.display
                if p.Name <> "" then
                    yield p.Name
            |]
        | Option.None -> [||]

    /// About how long sending `image` takes. Old-type records at the pace measured in TESTPLAN L7 (a CP-Z-2 MF-I took
    /// 225 in 114.7 s, 0.51 s each, its answer included; Gatesmith keeps that pacing, L8 measures its own). SLIP
    /// blocks from the waits per block (C §7: 20 + 400 ms) plus the frame at 9600 baud, about 1 ms a byte, 264 bytes
    /// a block (at least 263, C §5); replies are not counted.
    [<CompiledName("Estimate")>]
    let estimate (image: RomImage) : TimeSpan =
        let each =
            if image.Mode.HasValue && image.Mode.Value = BootMode.Old then
                0.51
            else
                0.42 + float (NewRecord + 2) / 960.0

        TimeSpan.FromSeconds(float image.Records * each)