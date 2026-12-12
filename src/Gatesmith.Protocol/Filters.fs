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

/// Names of the filter switches.
[<RequireQualifiedAccess>]
module FilterFields =

    /// Captions for diffs and messages.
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

    /// Every switch, in display order.
    [<CompiledName("All")>]
    let all: FilterField[] = [| for i in 0..16 -> enum<FilterField> i |]

    /// The switches a Z-2 parameters card carries in Gatesmith (B §5.5), in display order: the original's six boxes
    /// on a Z-2 (OTP 1, OTP 2, Only ILogic, Only MPlus and the two local filters) and five it hides there and always
    /// sends as the defaults (OTP 2 Plus, MF3, Zero, SMK, SMK Plus), each switched alone on a CP-Z-2 1.7.20 by a card
    /// (hardware, B §2.1). The filter mode and the counters stay as the original sends them.
    [<CompiledName("OnCard")>]
    let onCard: FilterField[] =
        [|
            FilterField.Otp1
            FilterField.Otp2
            FilterField.Otp2Plus
            FilterField.Mf3
            FilterField.Zero
            FilterField.SmKey
            FilterField.SmKeyPlus
            FilterField.ILogic
            FilterField.MPlus
            FilterField.LocalFilterEn
            FilterField.AllowAllLocalFilterWork
        |]

/// One filter switch that differs between two sets.
type FilterChange =
    {
        Field: FilterField
        Before: bool
        After: bool
    }

    member c.Caption = FilterFields.caption c.Field
    member c.BeforeText = if c.Before then "on" else "off"
    member c.AfterText = if c.After then "on" else "off"

/// The filter switches (B §2.1). Zero is "on" in the UI sense, after model polarity.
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

    /// The interlock (B §5.3): Filter 2 on clears Filter 1; otherwise Filter 1 on clears Filter 2 Exc. The original
    /// applies it after every decode; Gatesmith applies it to edits, backups and every TLV write, not to read output.
    /// Only checked states change; which boxes are enabled is the UI's business.
    member s.WithInterlocks() =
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

    /// A copy with one switch changed. Interlocks are not applied: see WithInterlocks.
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

    /// The default switches (B §5.2).
    static member Default =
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

/// The 32-byte block from the 2B reply. The bit map is the original's decode for models 1, 2, 15, 16 (B §2.1),
/// checked on hardware only on a Matrix-II (SPEC §8 row 11), and the CP-Z-2's own (FilterLayout.CpZ2).
/// Two are equal when their 32 bytes are.
[<Sealed; AllowNullLiteral(false)>]
type FilterBlock(data: byte[]) =
    do
        if isNull (box data) || data.Length < 32 then
            invalidArg (nameof data) "a filter block is 32 bytes"

    let raw = data[0..31]
    let bit i (mask: byte) = raw[i] &&& mask <> 0uy

    /// The "all filters installed" mask, checked only for firmware 0x010701 (B §2).
    static let allInstalledMask = [ 8, 0x02uy; 9, 0x02uy; 0x10, 0x30uy; 0x11, 0x36uy ]

    member _.Raw = Array.copy raw

    override _.Equals(other: obj) =
        match other with
        | :? FilterBlock as b -> b.Raw = raw
        | _ -> false

    override _.GetHashCode() = Hex.format raw |> hash

    /// True when the block starts AA 55, the only blocks the original decodes (B §2.1). Decode does not check
    /// this; callers must.
    member _.HasValidHeader = raw[0] = 0xAAuy && raw[1] = 0x55uy

    member _.Decode(layout: FilterLayout) : FilterSet =
        let cpz2 = layout = FilterLayout.CpZ2

        {
            Filter1 = bit 4 0x10uy
            Otp1 = bit 8 0x02uy
            Counter = bit 0x10 0x01uy
            CounterMake = bit 0x10 0x04uy
            CounterDelete = bit 0x10 0x08uy
            Zero = bit 0x10 0x10uy = (layout = FilterLayout.Standard)
            Otp2Plus = bit 0x10 0x20uy
            Filter2 = bit 0x10 0x40uy
            Filter2Exception = bit 0x10 0x80uy
            SmKeyPlus = if cpz2 then bit 0x11 0x04uy else bit 0x11 0x01uy
            SmKey = if cpz2 then bit 0x11 0x02uy else bit 0x11 0x04uy
            Otp2 = bit 0x11 0x10uy
            Mf3 = bit 0x11 0x20uy
            ILogic = bit 0x12 0x01uy
            MPlus = bit 0x12 0x02uy
            LocalFilterEn = bit 0x12 0x40uy
            AllowAllLocalFilterWork = bit 0x12 0x80uy
        }

    /// The B §2 mask is set (two of its bits have no known meaning, B §7.3). The original reports "All filters are
    /// installed." for it on firmware 1.7.1 only.
    member _.AllInstalled =
        allInstalledMask |> List.forall (fun (i, m) -> raw[i] &&& m = m)

/// Filter write frames (B §3).
[<RequireQualifiedAccess>]
module FilterWrite =

    /// Tag order exactly as in the reference recordings. SmKey goes twice (tags 90 and 91); Filter1 is not sent.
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

    /// 02 07 3C 2C 02 EB 33 [tag 01 val]×17 SUM16, for the switches after the interlocks. Zero is sent as "1 = on".
    [<CompiledName("Tlv")>]
    let tlv (s: FilterSet) =
        let items =
            tags (s.WithInterlocks())
            |> Array.collect (fun (tag, on) -> [| tag; 1uy; (if on then 1uy else 0uy) |])

        Frame.request Command.WriteFilters (Array.append [| 0x02uy; 0xEBuy; byte items.Length |] items)

    /// The Z-2 op-code list (B §4), in send order. FilterSet.Default gives 01 08 0D 13 19 17, which the original
    /// configurator sends for an unedited Set filter (reference-traffic, harness).
    [<CompiledName("Z2OpCodes")>]
    let z2OpCodes (s: FilterSet) : byte[] =
        [|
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
        |]

    /// One 1F frame per op-code: 02 07 07 1F code SUM16.
    [<CompiledName("Z2Frames")>]
    let z2Frames (s: FilterSet) =
        z2OpCodes s
        |> Array.map (fun code -> Frame.request Command.Z2FilterCode [| code |])

    /// What a reader is expected to hold after taking a parameters card made from `s` (CP-Z-2 1.7.20, B §2.1): `s`,
    /// except that OTP 2 Plus stays off without OTP 2. ILogic, MPlus, the local filters and the filter mode are
    /// untested there.
    [<CompiledName("CardResult")>]
    let cardResult (s: FilterSet) =
        { s with
            Otp2Plus = s.Otp2Plus && s.Otp2
        }

    /// A parameters card's codes (B §5.5): those of `s`, except that without OTP 2, OTP 2 Plus goes as the original
    /// sends it (on), since a reader keeps it off then either way. So two cards a reader takes alike send the same
    /// codes, whatever order their switches were set in.
    [<CompiledName("CardCodes")>]
    let cardCodes (s: FilterSet) =
        z2OpCodes (
            if s.Otp2 then
                s
            else
                { s with
                    Otp2Plus = FilterSet.Default.Otp2Plus
                }
        )

    /// One 1F frame per code of the card: 02 07 07 1F code SUM16.
    [<CompiledName("CardFrames")>]
    let cardFrames (s: FilterSet) =
        cardCodes s
        |> Array.map (fun code -> Frame.request Command.Z2FilterCode [| code |])

    /// Whether a parameters card made from `s` can set `field`: only a switch the card carries, and OTP 2 Plus only
    /// while OTP 2 is on, as a reader keeps it off without OTP 2 (B §2.1).
    [<CompiledName("CardAllows")>]
    let cardAllows (s: FilterSet) (field: FilterField) =
        Array.contains field FilterFields.onCard
        && (field <> FilterField.Otp2Plus || s.Otp2)

    /// 2C 00: automatic setup. Known effect: SPEC §8 row 19, B §2.1; open question B §7.1.
    [<CompiledName("AutoSet")>]
    let autoSet () = Requests.filterAutoSet ()

/// What Gatesmith does for "Set filter" on a reader (B §3).
type FilterWritePath =
    /// Refused; the plan's Reason says why.
    | Refused = 0
    /// The 17-tag TLV frame with the edited switches.
    | Tlv = 1
    /// The parameterless 2C 00 (automatic setup): no switches are sent. On a CP-Z-2 1.7.20 in master mode it set the
    /// factory defaults from every clone filter off (B §2.1); on 1.7.28, already at the defaults, it set only bit
    /// 0x11.6 (SPEC §8 row 19). Other firmware and models are unmeasured.
    | AutoSet = 2
    /// One 1F frame per code to a Z-2 desktop reader (models 10 and 11), which then writes the switches on the next
    /// key card made with its Object card, or old parameters card, shown to it: a parameters card, which a reader in
    /// protected mode takes after its Object card (B §5.5). Nothing can be read back.
    | ParametersCard = 3

type FilterWritePlan =
    {
        Path: FilterWritePath
        Reason: string
    }

/// What the Set filter decision needs to know about the reader and the request.
type FilterPlanInput =
    {
        Device: DeviceInfo
        /// Automatic setup (2C 00) was asked for.
        Auto: bool
        /// 2B answered with an AA 55 block in protected mode, so the TLV write has switches to start from.
        FiltersRead: bool
    }

[<RequireQualifiedAccess>]
module FilterPlan =

    /// The switches that differ.
    [<CompiledName("Changes")>]
    let changes (before: FilterSet) (after: FilterSet) : FilterChange[] =
        [|
            for f in FilterFields.all do
                let a, b = before.Get f, after.Get f

                if a <> b then
                    { Field = f; Before = a; After = b }
        |]

    /// What a parameters card made from `card` changes on the reader that takes it: the switches of
    /// FilterWrite.cardResult that differ from the factory settings. The review lists them and the record keeps them.
    [<CompiledName("CardChanges")>]
    let cardChanges (card: FilterSet) =
        changes FilterSet.Default (FilterWrite.cardResult card)

    /// Whether `card` differs from the factory settings only in switches a parameters card carries.
    [<CompiledName("IsCard")>]
    let isCard (card: FilterSet) =
        changes FilterSet.Default card
        |> Array.forall (fun c -> Array.contains c.Field FilterFields.onCard)

    let private plan path reason = { Path = path; Reason = reason }

    /// The Set filter decision tree (B §3): a Z-2 desktop reader (models 10 and 11) always makes a parameters card,
    /// whatever Auto says, as the original sends it the codes; model 4 always gets 2C 00 (the CLI still asks for
    /// --auto), models 13–16 get it when automatic setup is asked for; otherwise only 15/16 get the TLV, and only
    /// after a filter read.
    [<CompiledName("Decide")>]
    let decide (input: FilterPlanInput) =
        match (Capabilities.ofDevice input.Device).FilterWrite with
        | FilterWriteKind.OpCodes ->
            plan FilterWritePath.ParametersCard "a Z-2 writes the switches on a parameters card for another reader"
        | FilterWriteKind.NotSupported -> plan FilterWritePath.Refused "filter writes are not supported on this model"
        | _ when input.Device.Is Model.Cpz2Mfi ->
            plan FilterWritePath.AutoSet "CP-Z-2 sets its filters only automatically"
        | _ when input.Auto -> plan FilterWritePath.AutoSet "automatic setup asked for"
        | FilterWriteKind.AutoOnly ->
            plan FilterWritePath.Refused "this model sets its filters only automatically: pass --auto"
        | FilterWriteKind.Tlv when input.FiltersRead -> plan FilterWritePath.Tlv "every switch is sent in one frame"
        | _ -> plan FilterWritePath.Refused "the filter settings were not read: the reader must be in protected mode"