namespace Gatesmith.Protocol

open System
open System.Buffers.Binary
open System.Globalization
open System.Text
open System.Text.RegularExpressions

/// Why a file is not a firmware image Gatesmith can read (C §2).
type RomProblem =
    | None = 0
    /// Shorter than its 8-byte trailer.
    | TooShort = 1
    /// The trailer's sizes do not fit the file.
    | BadTrailer = 2
    /// The build banner is not plain text.
    | BadBanner = 3
    /// The payload is not whole records of its family: 132 bytes for the 8-bit family, 262 for the 32-bit one.
    | BadLength = 4

/// Whether a firmware image is for a reader. The original never checks (SPEC §7, audit item 2).
type RomFit =
    /// The banner names this reader's product.
    | Fits = 0
    /// The banner names this reader's product and others too, so the file may be for another one.
    | Unsure = 1
    /// Made for another product.
    | OtherProduct = 2
    /// Made for this reader, but Gatesmith does not install it yet: the 32-bit family (no capture yet), or a Z-2
    /// desktop reader (read-only in v1).
    | NotYet = 3
    /// The banner names no product Gatesmith knows, or the reader's model is unknown.
    | Unknown = 4

/// A firmware file (`.rom`, C §2): encrypted payload, ASCII build banner, u32 banner length, u32 size. The original
/// streams the last `size` bytes of the file, trailer included (in every known image, the whole file).
[<Sealed; AllowNullLiteral(false)>]
type RomImage
    internal
    (stream: byte[], banner: string, product: string, built: Nullable<DateTime>, mode: Nullable<BootMode>, records: int)
    =

    /// The bytes sent to the reader (a copy).
    member _.Stream = Array.copy stream

    /// How many bytes are sent.
    member _.Size = stream.Length

    /// The build banner, e.g. "cpz2m(1-65535) /bild 12:51 29.03.23 /code 13:00 29.03.23".
    member _.Banner = banner

    /// The banner's first word, which names the product ("cpz2m"). Matched whole: "cpz2" starts banners of both
    /// families.
    member _.Product = product

    /// When it was built ("/bild" or "/build" in the banner), when the banner says.
    member _.Built = built

    /// The bootloader mode its family takes (C §4.1), when the product is known.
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

    /// Bytes per old-type record (C §5.1).
    [<Literal>]
    let OldRecord = 132

    /// Bytes per block of the 32-bit family (C §2, container sizes).
    [<Literal>]
    let NewRecord = 262

    type private Product =
        {
            Token: string
            Mode: BootMode
            /// The readers it is made for.
            For: Model list
            /// Readers whose images carry the same banner too, or that it may be for.
            Shared: Model list
            /// A product that is not one of the readers, by name.
            Name: string
        }

    /// The banners of the known images (ironlogic_re REPORT §14). An old Matrix-II MF-I image (2017) says "cpz2m".
    let private products =
        [
            {
                Token = "cpz2m"
                Mode = BootMode.Old
                For = [ Model.Cpz2Mf; Model.Cpz2Mfi ]
                Shared = [ Model.Matrix2Mfi ]
                Name = ""
            }
            {
                Token = "MIIimfi"
                Mode = BootMode.Old
                For = [ Model.Matrix2Mfi ]
                Shared = []
                Name = ""
            }
            {
                Token = "cpz2nfc_2"
                Mode = BootMode.New
                For = [ Model.Matrix3Nfc ]
                Shared = [ Model.Cpz2Nfc ]
                Name = ""
            }
            {
                Token = "Z2_USB_MF-I_ST25"
                Mode = BootMode.New
                For = []
                Shared = [ Model.Z2UsbMf; Model.Z2Mfi ]
                Name = "Z-2 USB MF-I"
            }
            {
                Token = "Z397V2"
                Mode = BootMode.Old
                For = []
                Shared = []
                Name = "Z-397"
            }
            {
                Token = "CP-Z-1-GSM"
                Mode = BootMode.New
                For = []
                Shared = []
                Name = "CP-Z-1 GSM"
            }
        ]

    let private productOf (token: string) =
        products |> List.tryFind (fun p -> p.Token = token)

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

    /// Reads `file` as the original does (C §2: the last N bytes, N from the final u32), and checks what the original
    /// does not: the trailer, the banner, and that the payload is whole records of the banner's family.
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
                // Padding after the text is allowed; anything else must be printable ASCII.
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
                        let unit = if p.Mode = BootMode.Old then OldRecord else NewRecord

                        if payload <= 0 || payload % unit <> 0 then
                            fail RomProblem.BadLength
                        else
                            // Old-type records cover the whole stream, the trailer in the last one (C §5.1); the
                            // 32-bit bootloader asks for the payload's blocks (C §4.3).
                            let records =
                                if p.Mode = BootMode.Old then
                                    (size + OldRecord - 1) / OldRecord
                                else
                                    payload / NewRecord

                            {
                                Image = image (Nullable p.Mode) records
                                Problem = RomProblem.None
                            }

    /// Whether `image` is for `device`, by its banner.
    [<CompiledName("Fit")>]
    let fit (device: DeviceInfo) (image: RomImage) : RomFit =
        match productOf image.Product with
        | Some p when device.Model.HasValue ->
            let m = device.Model.Value

            if not (List.contains m p.For || List.contains m p.Shared) then
                RomFit.OtherProduct
            elif p.Mode = BootMode.New || not (Capabilities.ofDevice device).ReadsParams then
                RomFit.NotYet
            elif List.contains m p.Shared then
                RomFit.Unsure
            else
                RomFit.Fits
        | _ -> RomFit.Unknown

    /// The products `image` is made for, by name; empty when its banner is unknown.
    [<CompiledName("MadeFor")>]
    let madeFor (image: RomImage) : string[] =
        match productOf image.Product with
        | Some p ->
            [|
                yield! p.For |> List.map ModelName.display
                if p.Name <> "" then
                    yield p.Name
            |]
        | Option.None -> [||]

    /// About how long sending `image` takes, from the original's waits per record (C §7: 20 + 400 ms, plus the
    /// frame at 9600 baud, about 1 ms a byte). Spec-only until flashing measures it.
    [<CompiledName("Estimate")>]
    let estimate (image: RomImage) : TimeSpan =
        let frame =
            if image.Mode.HasValue && image.Mode.Value = BootMode.Old then
                139
            else
                NewRecord + 2

        TimeSpan.FromSeconds(float image.Records * (0.42 + float frame / 960.0))