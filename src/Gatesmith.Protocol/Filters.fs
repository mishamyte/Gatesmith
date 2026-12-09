namespace Gatesmith.Protocol

/// One filter switch, for edits and diffs.
type FilterField =
    | Filter1 = 0
    | Filter2 = 1
    | Filter2Exception = 2
    | Zero = 3
    | Otp1 = 4
    | Otp2 = 5
    | Otp2Plus = 6
    | Mf3 = 7
    | SmKey = 8
    | SmKeyPlus = 9
    | Counter = 10
    | CounterMake = 11
    | CounterDelete = 12
    | ILogic = 13
    | MPlus = 14
    | LocalFilterEn = 15
    | AllowAllLocalFilterWork = 16

/// The filter switches V15 shows (B §2.1). Zero is "on" in the UI sense, after model polarity.
type FilterSet =
    {
        Filter1: bool
        Filter2: bool
        Filter2Exception: bool
        Zero: bool
        Otp1: bool
        Otp2: bool
        Otp2Plus: bool
        Mf3: bool
        SmKey: bool
        SmKeyPlus: bool
        Counter: bool
        CounterMake: bool
        CounterDelete: bool
        ILogic: bool
        MPlus: bool
        LocalFilterEn: bool
        AllowAllLocalFilterWork: bool
    }

    /// V15's interlock (logickFilter, B §5.3), which runs after every filter read and decides what the UI shows
    /// and the TLV write sends: Filter 2 on clears Filter 1; otherwise Filter 1 on clears Filter 2 Exc.
    /// Only checked states change; which boxes are enabled is the UI's business.
    member s.WithV15Interlocks() =
        if s.Filter2 then { s with Filter1 = false }
        elif s.Filter1 then { s with Filter2Exception = false }
        else s

    /// One switch's state.
    member s.Get(field: FilterField) =
        match field with
        | FilterField.Filter1 -> s.Filter1
        | FilterField.Filter2 -> s.Filter2
        | FilterField.Filter2Exception -> s.Filter2Exception
        | FilterField.Zero -> s.Zero
        | FilterField.Otp1 -> s.Otp1
        | FilterField.Otp2 -> s.Otp2
        | FilterField.Otp2Plus -> s.Otp2Plus
        | FilterField.Mf3 -> s.Mf3
        | FilterField.SmKey -> s.SmKey
        | FilterField.SmKeyPlus -> s.SmKeyPlus
        | FilterField.Counter -> s.Counter
        | FilterField.CounterMake -> s.CounterMake
        | FilterField.CounterDelete -> s.CounterDelete
        | FilterField.ILogic -> s.ILogic
        | FilterField.MPlus -> s.MPlus
        | FilterField.LocalFilterEn -> s.LocalFilterEn
        | FilterField.AllowAllLocalFilterWork -> s.AllowAllLocalFilterWork
        | _ -> invalidArg (nameof field) "not a filter field"

    /// A copy with one switch changed. Interlocks are not applied: see WithV15Interlocks.
    member s.With(field: FilterField, on: bool) =
        match field with
        | FilterField.Filter1 -> { s with Filter1 = on }
        | FilterField.Filter2 -> { s with Filter2 = on }
        | FilterField.Filter2Exception -> { s with Filter2Exception = on }
        | FilterField.Zero -> { s with Zero = on }
        | FilterField.Otp1 -> { s with Otp1 = on }
        | FilterField.Otp2 -> { s with Otp2 = on }
        | FilterField.Otp2Plus -> { s with Otp2Plus = on }
        | FilterField.Mf3 -> { s with Mf3 = on }
        | FilterField.SmKey -> { s with SmKey = on }
        | FilterField.SmKeyPlus -> { s with SmKeyPlus = on }
        | FilterField.Counter -> { s with Counter = on }
        | FilterField.CounterMake -> { s with CounterMake = on }
        | FilterField.CounterDelete -> { s with CounterDelete = on }
        | FilterField.ILogic -> { s with ILogic = on }
        | FilterField.MPlus -> { s with MPlus = on }
        | FilterField.LocalFilterEn -> { s with LocalFilterEn = on }
        | FilterField.AllowAllLocalFilterWork -> { s with AllowAllLocalFilterWork = on }
        | _ -> invalidArg (nameof field) "not a filter field"

    /// V15 FilterDefault (B §5.2).
    static member V15Default =
        {
            Filter1 = true
            Filter2 = false
            Filter2Exception = false
            Zero = true
            Otp1 = true
            Otp2 = true
            Otp2Plus = true
            Mf3 = true
            SmKey = true
            SmKeyPlus = true
            Counter = false
            CounterMake = false
            CounterDelete = false
            ILogic = false
            MPlus = false
            LocalFilterEn = false
            AllowAllLocalFilterWork = false
        }

/// The 32-byte block from the 2B reply. V15's bit map is confirmed only for the models V15 reads it on
/// (1, 2, 15, 16); on others, e.g. CP-Z-2, it is a working assumption.
[<Sealed>]
type FilterBlock(data: byte[]) =
    do
        if isNull (box data) || data.Length < 32 then
            invalidArg (nameof data) "a filter block is 32 bytes"

    let raw = data[0..31]
    let bit i (mask: byte) = raw[i] &&& mask <> 0uy

    /// V15's "all filters installed" mask, checked only for firmware 0x010701 (B §2).
    static let allInstalledMask = [ 8, 0x02uy; 9, 0x02uy; 0x10, 0x30uy; 0x11, 0x36uy ]

    member _.Raw = Array.copy raw

    /// V15 parses the block only after an AA 55 header.
    member _.HasValidHeader = raw[0] = 0xAAuy && raw[1] = 0x55uy

    member _.Decode(zeroInverted: bool) : FilterSet =
        {
            Filter1 = bit 4 0x10uy
            Otp1 = bit 8 0x02uy
            Counter = bit 0x10 0x01uy
            CounterMake = bit 0x10 0x04uy
            CounterDelete = bit 0x10 0x08uy
            Zero = bit 0x10 0x10uy <> zeroInverted
            Otp2Plus = bit 0x10 0x20uy
            Filter2 = bit 0x10 0x40uy
            Filter2Exception = bit 0x10 0x80uy
            SmKeyPlus = bit 0x11 0x01uy
            SmKey = bit 0x11 0x04uy
            Otp2 = bit 0x11 0x10uy
            Mf3 = bit 0x11 0x20uy
            ILogic = bit 0x12 0x01uy
            MPlus = bit 0x12 0x02uy
            LocalFilterEn = bit 0x12 0x40uy
            AllowAllLocalFilterWork = bit 0x12 0x80uy
        }

    /// V15 logs "All filters are installed." when this holds and the firmware is 1.7.1.
    member _.V15AllInstalled =
        allInstalledMask |> List.forall (fun (i, m) -> raw[i] &&& m = m)

/// Filter write frames (B §3).
[<RequireQualifiedAccess>]
module FilterWrite =

    /// Tag order exactly as V15 sends it. SmKey goes twice (tags 90 and 91); Filter1 is not sent.
    let private tags (s: FilterSet) =
        [|
            0x83uy, s.Otp1
            0x88uy, s.ILogic
            0x82uy, s.Zero
            0x84uy, s.Otp2
            0x89uy, s.Mf3
            0x85uy, s.Filter2
            0x86uy, s.Filter2Exception
            0x87uy, s.Otp2Plus
            0x90uy, s.SmKey
            0x91uy, s.SmKey
            0x92uy, s.SmKeyPlus
            0x93uy, s.Counter
            0x95uy, s.CounterDelete
            0x94uy, s.CounterMake
            0x8Auy, s.MPlus
            0x8Buy, s.LocalFilterEn
            0x8Cuy, s.AllowAllLocalFilterWork
        |]

    /// 02 07 3C 2C 02 EB 33 [tag 01 val]×17 SUM16. Zero is sent as "1 = on".
    [<CompiledName("Tlv")>]
    let tlv (s: FilterSet) =
        let items =
            tags s
            |> Array.collect (fun (tag, on) -> [| tag; 1uy; (if on then 1uy else 0uy) |])

        Frame.request Command.WriteFilters (Array.append [| 0x02uy; 0xEBuy; byte items.Length |] items)

    /// V15's Z-2 op-code list (getFilterCmd, B §4), in send order. After Read param V15 forces the Z-2 UI to
    /// FilterSet.V15Default, so an unedited Set filter sends 01 08 0D 13 19 17 (v15-traffic, harness).
    [<CompiledName("Z2OpCodes")>]
    let z2OpCodes (s: FilterSet) : byte list =
        [
            if s.Filter1 then
                0x01uy

                if not s.Zero then
                    0x03uy

                if not s.Otp1 then
                    0x04uy

                if not s.Otp2 then
                    0x05uy

                if not s.Mf3 then
                    0x11uy

                if not s.Otp2Plus then
                    0x07uy
            elif s.Filter2 then
                yield! [ 0x02uy; 0x05uy; 0x11uy; 0x07uy ]

                if s.Filter2Exception then
                    0x06uy
            else
                yield! [ 0x01uy; 0x03uy; 0x04uy; 0x05uy; 0x11uy; 0x07uy ]

            if s.Counter then
                0x0Euy

                if s.CounterDelete then
                    0x0Fuy

                if s.CounterMake then
                    0x10uy

            if s.SmKey then 0x08uy else 0x0Auy

            if not s.SmKeyPlus then
                0x0Buy

            if s.ILogic then 0x0Cuy else 0x0Duy
            if s.MPlus then 0x12uy else 0x13uy
            if s.AllowAllLocalFilterWork then 0x18uy else 0x19uy
            if s.LocalFilterEn then 0x16uy else 0x17uy
        ]

    /// One 1F frame per op-code: 02 07 07 1F code SUM16.
    [<CompiledName("Z2Frames")>]
    let z2Frames (s: FilterSet) =
        z2OpCodes s
        |> List.map (fun code -> Frame.request Command.Z2FilterCode [| code |])

    /// 2C 00: "Avto set filter". Its effect is unknown (B §7.1).
    [<CompiledName("AutoSet")>]
    let autoSet () = Requests.filterAutoSet ()

/// What Gatesmith does for "Set filter" on a reader, following V15 (B §3).
type FilterWritePath =
    /// Refused; the plan's Reason says why.
    | Refused = 0
    /// The 17-tag TLV frame with the edited switches.
    | Tlv = 1
    /// The parameterless 2C 00 ("Avto set filter"): the reader picks the set itself.
    | AutoSet = 2

type FilterWritePlan =
    {
        Path: FilterWritePath
        Reason: string
    }

[<RequireQualifiedAccess>]
module FilterPlan =

    /// V15's captions, for diffs and messages.
    [<CompiledName("Caption")>]
    let caption (field: FilterField) =
        match field with
        | FilterField.Filter1 -> "Filter 1"
        | FilterField.Filter2 -> "Filter 2"
        | FilterField.Filter2Exception -> "Filter 2 Exc"
        | FilterField.Zero -> "Zero"
        | FilterField.Otp1 -> "OTP 1"
        | FilterField.Otp2 -> "OTP 2"
        | FilterField.Otp2Plus -> "OTP 2 Plus"
        | FilterField.Mf3 -> "MF3"
        | FilterField.SmKey -> "SMK"
        | FilterField.SmKeyPlus -> "SMK Plus"
        | FilterField.Counter -> "Counter"
        | FilterField.CounterMake -> "cMake"
        | FilterField.CounterDelete -> "cDelete"
        | FilterField.ILogic -> "Only ILogic"
        | FilterField.MPlus -> "Only MPlus"
        | FilterField.LocalFilterEn -> "Local filter EN"
        | FilterField.AllowAllLocalFilterWork -> "Allow all local filters"
        | _ -> invalidArg (nameof field) "not a filter field"

    /// Every switch, in V15's order.
    [<CompiledName("Fields")>]
    let fields: FilterField list = [ for i in 0..16 -> enum<FilterField> i ]

    /// The switches that differ, as on/off text.
    [<CompiledName("Changes")>]
    let changes (before: FilterSet) (after: FilterSet) : ParamChange list =
        [
            for f in fields do
                let a, b = before.Get f, after.Get f

                if a <> b then
                    {
                        Field = caption f
                        Before = (if a then "on" else "off")
                        After = (if b then "on" else "off")
                    }
        ]

    let private plan path reason = { Path = path; Reason = reason }

    /// btSetFilterClick's decision tree (B §3): model 4 always gets 2C 00, models 13–16 get it when "Avto set
    /// filter" is ticked (`auto`); otherwise only 15/16 get the TLV, and only after a filter read
    /// (`filtersRead`: 2B answered with an AA 55 block in protected mode).
    [<CompiledName("Decide")>]
    let decide (device: DeviceInfo) (caps: Capabilities) (auto: bool) (filtersRead: bool) =
        match caps.V15FilterWrite with
        | FilterWriteKind.OpCodes ->
            plan FilterWritePath.Refused "Z-2 desktop readers are read-only in Gatesmith (V15 sends inferred 1F codes)"
        | FilterWriteKind.NotSupported ->
            plan FilterWritePath.Refused "V15: \"This command is not supported by this device.\""
        | _ when device.Model = Model.Cpz2Mfi ->
            plan FilterWritePath.AutoSet "on CP-Z-2 V15's Set filter always sends 2C 00"
        | _ when auto -> plan FilterWritePath.AutoSet "\"Avto set filter\" ticked: V15 sends 2C 00"
        | FilterWriteKind.AutoOnly -> plan FilterWritePath.Refused "V15 sends only 2C 00 to this model: pass --auto"
        | FilterWriteKind.Tlv when filtersRead -> plan FilterWritePath.Tlv "V15 sends the 17-tag TLV frame"
        | _ -> plan FilterWritePath.Refused "V15: \"The filter parameters were not read.\" (needs protected mode)"