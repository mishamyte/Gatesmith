namespace Gatesmith.Protocol

/// Reader models, as reported in byte 3 of the 28 reply (00_core §4). 3, 5, 8, 9 and >16 are unknown.
type Model =
    | Cpz2Mf = 0
    | Matrix2Mfi = 1
    | Matrix3Mfi = 2
    | Cpz2Mfi = 4
    | Cpz2Eh = 6
    | Matrix6Eh = 7
    | Z2UsbMf = 10
    | Z2Mfi = 11
    | Z2UsbCcid = 12
    | Cpz2Nfc = 13
    | Matrix2Mfk = 14
    | Matrix3Nfc = 15
    | Cpz3Nfc = 16

/// Firmware version from the 28 reply: data[2].data[1].data[0].
type FirmwareVersion =
    {
        Major: byte
        Minor: byte
        Build: byte
    }

    override v.ToString() = $"{v.Major}.{v.Minor}.{v.Build}"

/// What the 28 (version) reply says about the reader.
type DeviceInfo =
    {
        ModelByte: byte
        Model: Model
        IsKnownModel: bool
        Firmware: FirmwareVersion
        Raw: byte[]
    }

    /// Model byte and firmware as one dotted string, d3.d2.d1.d0 in decimal, e.g. "4.1.7.28".
    member d.VersionText =
        $"{d.ModelByte}.{d.Firmware.Major}.{d.Firmware.Minor}.{d.Firmware.Build}"

[<RequireQualifiedAccess>]
module DeviceInfo =

    let private known = set [ 0; 1; 2; 4; 6; 7; 10; 11; 12; 13; 14; 15; 16 ]

    /// Decodes 28 reply data (4 bytes). None if it is too short.
    [<CompiledName("TryDecode")>]
    let tryDecode (data: byte[]) : DeviceInfo option =
        if data.Length < 4 then
            None
        else
            let b = data[3]

            Some
                {
                    ModelByte = b
                    Model = enum<Model>(int (b &&& 0x1Fuy))
                    IsKnownModel = b <= 0x10uy && known.Contains(int b)
                    Firmware =
                        {
                            Major = data[2]
                            Minor = data[1]
                            Build = data[0]
                        }
                    Raw = Array.copy data
                }

[<RequireQualifiedAccess>]
module ModelName =

    /// The model's code name, e.g. "CPZ2MFI".
    [<CompiledName("Code")>]
    let code (m: Model) =
        match m with
        | Model.Cpz2Mf -> "CPZ2MF"
        | Model.Matrix2Mfi -> "MatrixII_MFI"
        | Model.Matrix3Mfi -> "MatrixIII_MFI"
        | Model.Cpz2Mfi -> "CPZ2MFI"
        | Model.Cpz2Eh -> "CPZ2EH"
        | Model.Matrix6Eh -> "Matrix6EH"
        | Model.Z2UsbMf -> "Z2USB-MF"
        | Model.Z2Mfi -> "Z2-MFI"
        | Model.Z2UsbCcid -> "Z2USB-CCID"
        | Model.Cpz2Nfc -> "CPZ2NFC"
        | Model.Matrix2Mfk -> "Matrix2-MFK"
        | Model.Matrix3Nfc -> "Matrix3-NFC"
        | Model.Cpz3Nfc -> "CPZ3NFC"
        | _ -> "unknown"

/// How the Write param frame is built (A §4).
type WritePath =
    /// Models 0, 1, 2, 4, 13–16: lock bits, reverse, parity, code type, Bcc7Uid; 13–16 add the open time.
    | Full = 0
    /// Models 6, 7, 10, 11, 12: protocol, interface, RestrictTm, HidAnalysis, Rs485; b2 = 0.
    | Short = 1
    /// Unknown models: no write.
    | Blocked = 2

/// How filters are written (B §3).
type FilterWriteKind =
    | NotSupported = 0
    /// Only the parameterless 2C 00.
    | AutoOnly = 1
    /// The 17-tag TLV frame (after a filter read).
    | Tlv = 2
    /// Z-2 op-code list (1F frames).
    | OpCodes = 3

/// The flashing mode the original pre-selects per model with "PROG pgm" (C §4.1): Old = 132-byte records, New =
/// "PROG" + SLIP blocks (C §5). Unused until flashing exists.
type BootMode =
    | Old = 0
    | New = 1

/// The original configurator's per-model rules (A §3, B §2–3, C §4.1), checked against the reference runs where
/// they show. Gatesmith is stricter for Z-2 filter writes and can probe beyond the read rules. They are not proof
/// of what a reader accepts: read-only probes (e.g. 2B on CP-Z-2) can show more.
type Capabilities =
    {
        /// Parameters (2A) are read. False for Z-2 desktop readers (10, 11, 12).
        ReadsParams: bool
        WritePath: WritePath
        /// 13-byte Write param frame with the open time (models 13–16).
        LongWriteFrame: bool
        /// Filters (2B) are read, and only in protected mode (models 1, 2, 15, 16).
        ReadsFilters: bool
        /// The Zero filter bit means "off" (models 1, 2).
        ZeroInverted: bool
        FilterWrite: FilterWriteKind
        BootMode: BootMode
        /// Number of entries in the Wiegand protocol list.
        WiegandCount: int
        Bcc7UidVisible: bool
        PulseOnlyTmVisible: bool
        WiegandNoParityVisible: bool
        OpenTimeVisible: bool
        LockVisible: bool
        HidAnalysisVisible: bool
    }

[<RequireQualifiedAccess>]
module Capabilities =

    /// Per-model rules and version gates (A §3, B §2–3, C §4.1).
    [<CompiledName("Of")>]
    let ofDevice (d: DeviceInfo) : Capabilities =
        let m = if d.IsKnownModel then int d.ModelByte else -1
        let build = int d.Firmware.Build
        let minor = int d.Firmware.Minor
        let z2 = m = 10 || m = 11 || m = 12
        let nfc = m >= 13 && m <= 16
        let matrix23 = m = 1 || m = 2

        {
            ReadsParams = not z2
            WritePath =
                if m < 0 then WritePath.Blocked
                elif m = 6 || m = 7 || z2 then WritePath.Short
                else WritePath.Full
            LongWriteFrame = nfc
            ReadsFilters = matrix23 || m = 15 || m = 16
            ZeroInverted = matrix23
            FilterWrite =
                match m with
                | 10
                | 11 -> FilterWriteKind.OpCodes
                | 4
                | 13
                | 14 -> FilterWriteKind.AutoOnly
                | 15
                | 16 -> FilterWriteKind.Tlv
                | _ -> FilterWriteKind.NotSupported
            BootMode = if m >= 10 then BootMode.New else BootMode.Old
            WiegandCount =
                match m with
                | 0 -> 7
                | 1
                | 2 -> if build < 7 then 5 else 6
                | 4 -> if minor = 7 || build > 22 then 6 else 5
                | 6
                | 7 -> 5
                | _ when nfc || z2 -> 6
                | _ -> 5
            Bcc7UidVisible = (matrix23 && build >= 11) || (m = 4 && (minor = 7 || build >= 28))
            PulseOnlyTmVisible = m = 4 && (minor = 7 || build > 22)
            WiegandNoParityVisible = matrix23 && build >= 10
            OpenTimeVisible = nfc
            LockVisible = nfc
            HidAnalysisVisible = m = 6 || m = 7
        }