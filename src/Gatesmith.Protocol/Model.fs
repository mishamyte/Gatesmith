namespace Gatesmith.Protocol

open System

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

/// What the 28 (version) reply says about the reader. Two are equal when their 28 data is.
[<Sealed; AllowNullLiteral(false)>]
type DeviceInfo private (raw: byte[]) =
    static let known = set [ 0; 1; 2; 4; 6; 7; 10; 11; 12; 13; 14; 15; 16 ]

    let modelByte = raw[3]

    let model =
        if known.Contains(int modelByte) then
            Nullable(enum<Model>(int modelByte))
        else
            Nullable()

    /// Byte 3 of the 28 data.
    member _.ModelByte = modelByte

    /// The model, or null for a model byte Gatesmith does not know (3, 5, 8, 9 and above 16): such a reader is read
    /// but never written.
    member _.Model: Nullable<Model> = model

    member _.Firmware =
        {
            Major = raw[2]
            Minor = raw[1]
            Build = raw[0]
        }

    /// A copy of the 28 data.
    member _.Raw = Array.copy raw

    /// Model byte and firmware as one dotted string, d3.d2.d1.d0 in decimal, e.g. "4.1.7.28".
    member _.VersionText = $"{modelByte}.{raw[2]}.{raw[1]}.{raw[0]}"

    /// True when the model is known and is `m`.
    member _.Is(m: Model) = model.HasValue && model.Value = m

    override _.Equals(other: obj) =
        match other with
        | :? DeviceInfo as d -> d.RawEquals raw
        | _ -> false

    override _.GetHashCode() = BitConverter.ToInt32(raw, 0)

    member private _.RawEquals(other: byte[]) = raw = other

    /// Decodes 28 reply data (4 bytes; Raw keeps any more). Null if it is too short.
    static member TryDecode(data: byte[]) : DeviceInfo | null =
        if isNull (box data) || data.Length < 4 then
            null
        else
            DeviceInfo(Array.copy data)

[<RequireQualifiedAccess>]
module DeviceInfo =

    /// TryDecode for F#.
    let tryDecode (data: byte[]) =
        DeviceInfo.TryDecode data |> Option.ofObj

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

    /// The reader's code name, or "unknown".
    [<CompiledName("Of")>]
    let ofDevice (d: DeviceInfo) =
        if d.Model.HasValue then code d.Model.Value else "unknown"

    /// The product name, e.g. "CP-Z-2 MF-I": the code name written out.
    [<CompiledName("Display")>]
    let display (m: Model) =
        match m with
        | Model.Cpz2Mf -> "CP-Z-2 MF"
        | Model.Matrix2Mfi -> "Matrix-II MF-I"
        | Model.Matrix3Mfi -> "Matrix-III MF-I"
        | Model.Cpz2Mfi -> "CP-Z-2 MF-I"
        | Model.Cpz2Eh -> "CP-Z-2 EH"
        | Model.Matrix6Eh -> "Matrix-VI EH"
        | Model.Z2UsbMf -> "Z-2 USB MF"
        | Model.Z2Mfi -> "Z-2 MF-I"
        | Model.Z2UsbCcid -> "Z-2 USB CCID"
        | Model.Cpz2Nfc -> "CP-Z-2 NFC"
        | Model.Matrix2Mfk -> "Matrix-II MF-K"
        | Model.Matrix3Nfc -> "Matrix-III NFC"
        | Model.Cpz3Nfc -> "CP-Z-3 NFC"
        | _ -> invalidArg (nameof m) "not a known model"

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

/// Where a reader keeps its filter switches in the 2B block (B §2.1).
type FilterLayout =
    /// The original's decode for models 15 and 16: the Zero bit set means on.
    | Standard = 0
    /// Models 1 and 2: as Standard, but the Zero bit set means off.
    | ZeroInverted = 1
    /// The CP-Z-2 MF-I (model 4), mapped one switch at a time with parameters cards on hardware (B §2.1): the Zero bit
    /// set means off, SMK is 0x11.1 and SMK+ 0x11.2. ILogic, MPlus, the local filters, the filter modes and the
    /// counters are read as Standard, unchecked.
    | CpZ2 = 2

/// A bootloader transfer mode (C §4.2): Old = 132-byte records, New = "PROG" + SLIP blocks (C §5).
/// `Capabilities.BootMode` is the one the original pre-selects per model (C §4.1); a firmware file takes its family's
/// (`RomImage.Mode`).
type BootMode =
    | Old = 0
    | New = 1

/// The original configurator's per-model rules (A §3, B §2–3, C §4.1), checked against the reference runs where
/// they show. Gatesmith sends a Z-2 a parameters card's codes only (with five switches the original hides there, each
/// proven on hardware, B §2.1), can probe beyond the read rules, and reads 2B on the CP-Z-2 MF-I (`AlsoReadsFilters`).
/// They are not proof of what a reader accepts: read-only probes can show more.
type Capabilities =
    {
        /// Parameters (2A) are read. False for Z-2 desktop readers (10, 11, 12).
        ReadsParams: bool
        WritePath: WritePath
        /// 13-byte Write param frame with the open time (models 13–16).
        LongWriteFrame: bool
        /// Filters (2B) are read, and only in protected mode (models 1, 2, 15, 16).
        ReadsFilters: bool
        /// Gatesmith also reads 2B in protected mode where the original does not, as the reader answers it: the CP-Z-2
        /// MF-I (model 4; fw 1.7.28 and 1.6.13 on hardware, SPEC §8 rows 6, 19, 24; 1.6.5 refuses it, row 23), whose
        /// filters are otherwise set only automatically. Its bits are FilterLayout.CpZ2.
        AlsoReadsFilters: bool
        FilterLayout: FilterLayout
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

    /// The reader takes a parameters card's 1F codes and writes them on a key card for other readers; it sets no
    /// filters of its own (a Z-2 of model 10 or 11, B §5.5).
    member c.MakesCards = c.FilterWrite = FilterWriteKind.OpCodes

    /// Gatesmith installs firmware on the reader: the 8-bit family's bootloader (`Boot`, C §4). Models 10 and up (the
    /// Z-2 desktop readers and the 32-bit family) take the newer one, not written yet, so `Rom.fit` finds a file for
    /// one `NotYet`.
    member c.UpdatesFirmware = c.BootMode = BootMode.Old

[<RequireQualifiedAccess>]
module Capabilities =

    /// Per-model rules and version gates (A §3, B §2–3, C §4.1).
    [<CompiledName("Of")>]
    let ofDevice (d: DeviceInfo) : Capabilities =
        let m = if d.Model.HasValue then int d.ModelByte else -1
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
            AlsoReadsFilters = m = 4
            FilterLayout =
                if matrix23 then FilterLayout.ZeroInverted
                elif m = 4 then FilterLayout.CpZ2
                else FilterLayout.Standard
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