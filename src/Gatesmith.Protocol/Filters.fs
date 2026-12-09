namespace Gatesmith.Protocol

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

    /// 2C 00: "Avto set filter". Its effect is unknown (B §7.1).
    [<CompiledName("AutoSet")>]
    let autoSet () = Requests.filterAutoSet ()