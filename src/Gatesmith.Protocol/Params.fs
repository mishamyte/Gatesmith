namespace Gatesmith.Protocol

open System

/// Where Gatesmith may write different bytes from the original configurator. Every flag is off by default,
/// which gives its bytes exactly. A flag is switched on only after a capture proves it safe (ARCHITECTURE §5).
type WritePolicy =
    {
        /// Keep d1.5, d2.5–7, d3.3–7 (cleared by default).
        KeepUnusedBits: bool
        /// Keep the HID-analysis bit d2.1 on full-path models (cleared by default).
        KeepHidAnalysis: bool
        /// Keep Bcc7Uid d3.2 where Bcc7UidVisible is false, hidden by the A §3.3 version gates (dropped by default).
        KeepHiddenBcc7Uid: bool
        /// Write an open time of 0 as 0 (0 becomes 1 by default).
        KeepZeroOpenTime: bool
        /// Keep d4 and d7 in the 13-byte frame (zero by default).
        KeepD4D7: bool
    }

    /// Byte-for-byte what the original configurator sends.
    static member Compatible =
        {
            KeepUnusedBits = false
            KeepHidAnalysis = false
            KeepHiddenBcc7Uid = false
            KeepZeroOpenTime = false
            KeepD4D7 = false
        }

/// The 2A reply data: d0 = mode, d1..d3 = the parameter block, then optional bytes (A §2.1, §4.1).
/// The reply length varies by model: a CP-Z-2 MF-I 1.7.28 sends 5 data bytes, so later bytes may be absent.
/// Immutable: every With… returns a new block that differs only in that field's bits. Two are equal when their
/// bytes are.
[<Sealed; AllowNullLiteral(false)>]
type ParamBlock(data: byte[]) =
    do
        if isNull (box data) || data.Length < 4 then
            invalidArg (nameof data) "a 2A reply carries at least 4 data bytes (mode + 3 parameter bytes)"

    let raw = Array.copy data
    let bit i (mask: byte) = raw[i] &&& mask <> 0uy

    let withBits i (mask: byte) (value: byte) =
        let c = Array.copy raw
        c[i] <- (c[i] &&& ~~~mask) ||| (value &&& mask)
        ParamBlock c

    let flag on = if on then 0xFFuy else 0uy

    let range name value lo hi =
        if value < lo || value > hi then
            raise (ArgumentOutOfRangeException(name, $"{name} must be {lo}..{hi}"))

    /// A copy of the 2A data bytes.
    member _.Raw = Array.copy raw
    member _.Length = raw.Length

    override _.Equals(other: obj) =
        match other with
        | :? ParamBlock as b -> b.Length = raw.Length && b.Raw = raw
        | _ -> false

    override _.GetHashCode() = Hex.format raw |> hash

    /// 0 reader, 1 protected, 2 "your key" (d0 & 0x7F). Not writable through 1C.
    member _.Mode = int (raw[0] &&& 0x7Fuy)
    /// Mode 1, protected mode: where a CP-Z-2 MF-I's read asks for its filters too (`Capabilities.AlsoReadsFilters`).
    member b.IsProtected = b.Mode = 1
    /// d0 bit 7. Reported as "Master KEY." on models 15/16 (A §2.1); its effect on the reader is unknown.
    member _.MasterKey = bit 0 0x80uy

    /// Wiegand protocol index 0..6; 7 = not defined.
    member _.Protocol = int (raw[1] &&& 0x07uy)
    /// 0 Auto, 1 One TM, 2 UART/RS-485, 3 Wiegand.
    member _.Interface = int ((raw[1] >>> 3) &&& 0x03uy)
    member _.Lock = bit 1 0x40uy
    member _.LockPolarity = bit 1 0x80uy

    member _.RestrictTm = bit 2 0x01uy
    member _.HidAnalysis = bit 2 0x02uy
    member _.ReverseCode = bit 2 0x04uy
    member _.WiegandNoParity = bit 2 0x08uy
    member _.Rs485 = bit 2 0x10uy

    /// 0 Direct, 1 RdAll, 2 7UID→6UID, 3 7UID reverse.
    member _.CodeType = int (raw[3] &&& 0x03uy)
    /// "Convert for Z5000".
    member _.Bcc7Uid = bit 3 0x04uy

    /// d4. On 5-byte replies a check byte the reader recomputes: d0..d4 sum to A7 on a Matrix-II 0.0.15
    /// (00 00 00 → A6, 00 04 00 → A2, 00 01 00 → A5, hardware) and on a CP-Z-2 1.7.28 (A6). Unknown on 9-byte replies.
    member _.D4 = if raw.Length > 4 then Nullable raw[4] else Nullable()

    /// d5 | d6 << 8 in 100 ms steps; meaningful on models 13–16 only.
    member _.OpenTime100ms =
        if raw.Length > 6 then
            Nullable(int raw[5] ||| (int raw[6] <<< 8))
        else
            Nullable()

    /// Bits set where no known field lives.
    member _.UnusedBitsSet =
        [|
            if bit 1 0x20uy then
                "d1.5"
            if raw[2] &&& 0xE0uy <> 0uy then
                "d2.5-7"
            if raw[3] &&& 0xF8uy <> 0uy then
                "d3.3-7"
        |]

    member _.WithProtocol(value: int) =
        range "protocol" value 0 7
        withBits 1 0x07uy (byte value)

    member _.WithInterface(value: int) =
        range "interface" value 0 3
        withBits 1 0x18uy (byte (value <<< 3))

    member _.WithLock(on: bool) = withBits 1 0x40uy (flag on)
    member _.WithLockPolarity(on: bool) = withBits 1 0x80uy (flag on)
    member _.WithRestrictTm(on: bool) = withBits 2 0x01uy (flag on)
    member _.WithHidAnalysis(on: bool) = withBits 2 0x02uy (flag on)
    member _.WithReverseCode(on: bool) = withBits 2 0x04uy (flag on)
    member _.WithWiegandNoParity(on: bool) = withBits 2 0x08uy (flag on)
    member _.WithRs485(on: bool) = withBits 2 0x10uy (flag on)

    member _.WithCodeType(value: int) =
        range "codeType" value 0 3
        withBits 3 0x03uy (byte value)

    member _.WithBcc7Uid(on: bool) = withBits 3 0x04uy (flag on)

    member _.WithOpenTime100ms(value: int) =
        range "openTime" value 0 0xFFFF

        if raw.Length < 7 then
            invalidOp "this reader's 2A reply has no open-time bytes"

        let c = Array.copy raw
        c[5] <- byte value
        c[6] <- byte (value >>> 8)
        ParamBlock c

    /// The Write param (1C) frame for this block. With WritePolicy.Compatible it is exactly what the original
    /// configurator sends after the same edits (A §4): the bytes are rebuilt and hidden settings dropped.
    member _.ToWriteFrame(caps: Capabilities, policy: WritePolicy) : byte[] =
        if not caps.ReadsParams then
            invalidOp "Gatesmith does not write parameters to Z-2 desktop readers"

        let d1, d2, d3 = raw[1], raw[2], raw[3]
        let keep on (b: byte) (mask: byte) = if on then b &&& mask else 0uy

        match caps.WritePath with
        | WritePath.Full ->
            let b0 = (d1 &&& 0xDFuy) ||| keep policy.KeepUnusedBits d1 0x20uy

            let b1 =
                (d2 &&& 0x1Duy)
                ||| keep policy.KeepHidAnalysis d2 0x02uy
                ||| keep policy.KeepUnusedBits d2 0xE0uy

            let b2 =
                (d3 &&& 0x03uy)
                ||| keep (caps.Bcc7UidVisible || policy.KeepHiddenBcc7Uid) d3 0x04uy
                ||| keep policy.KeepUnusedBits d3 0xF8uy

            if caps.LongWriteFrame then
                let t0 =
                    if raw.Length > 6 then
                        int raw[5] ||| (int raw[6] <<< 8)
                    else
                        0

                let t = if t0 = 0 && not policy.KeepZeroOpenTime then 1 else t0
                let d4 = if policy.KeepD4D7 && raw.Length > 4 then raw[4] else 0uy
                let d7 = if policy.KeepD4D7 && raw.Length > 7 then raw[7] else 0uy
                Frame.build FrameType.WriteParams Command.WriteParams [| b0; b1; b2; d4; byte t; byte (t >>> 8); d7 |]
            else
                Frame.build FrameType.WriteParams Command.WriteParams [| b0; b1; b2 |]

        | WritePath.Short ->
            Frame.build FrameType.WriteParams Command.WriteParams [| d1 &&& 0x1Fuy; d2 &&& 0x13uy; 0uy |]

        | _ -> invalidOp "unknown model: Gatesmith does not write it"

/// One field of the 2A data (A §2.1), for edits and diffs. The D… fields hold bits and bytes with no known meaning
/// (D4 is a check byte on 5-byte replies); Length is the number of data bytes, which only a read-back can show changed.
type ParamField =
    | Mode = 0
    | MasterKey = 1
    | Protocol = 2
    | Interface = 3
    | Lock = 4
    | LockPolarity = 5
    | RestrictTm = 6
    | HidAnalysis = 7
    | ReverseCode = 8
    | WiegandNoParity = 9
    | Rs485 = 10
    | CodeType = 11
    | Bcc7Uid = 12
    | OpenTime = 13
    | D1Unused = 14
    | D2Unused = 15
    | D3Unused = 16
    | D4 = 17
    | D7 = 18
    | D8 = 19
    | Length = 20

/// What each parameter field holds and how it reads. A field's value is a number: 0 or 1 for a switch (d1.5 reads as
/// one), the list index for a choice, milliseconds for the open time, the masked bits for d2.5-7, d3.3-7 and the
/// unknown bytes; null where the reader sent no such byte.
[<RequireQualifiedAccess>]
module ParamFields =

    type private Kind =
        | Switch
        | Number
        | Bits
        | Milliseconds

    let private at i (raw: byte[]) f =
        if raw.Length > i then Nullable(f raw[i]) else Nullable()

    let private flag i (mask: byte) =
        Switch, (fun raw -> at i raw (fun b -> if b &&& mask <> 0uy then 1 else 0))

    let private number i (mask: byte) (shift: int) =
        Number, (fun raw -> at i raw (fun b -> int ((b &&& mask) >>> shift)))

    let private bits i (mask: byte) =
        Bits, (fun raw -> at i raw (fun b -> int (b &&& mask)))

    let private openTime =
        Milliseconds,
        fun (raw: byte[]) ->
            if raw.Length > 6 then
                Nullable((int raw[5] ||| (int raw[6] <<< 8)) * 100)
            else
                Nullable()

    /// Every field of the 2A data in display order, with the data indexes it lives in.
    let private table: (ParamField * string * int list * (Kind * (byte[] -> Nullable<int>))) list =
        [
            ParamField.Mode, "Mode", [ 0 ], number 0 0x7Fuy 0
            ParamField.MasterKey, "Master key", [ 0 ], flag 0 0x80uy
            ParamField.Protocol, "Protocol", [ 1 ], number 1 0x07uy 0
            ParamField.Interface, "Interface", [ 1 ], number 1 0x18uy 3
            ParamField.D1Unused, "d1.5 (unused)", [ 1 ], flag 1 0x20uy
            ParamField.Lock, "Lock", [ 1 ], flag 1 0x40uy
            ParamField.LockPolarity, "Lock polarity", [ 1 ], flag 1 0x80uy
            ParamField.RestrictTm, "Restrict TM", [ 2 ], flag 2 0x01uy
            ParamField.HidAnalysis, "HID analysis", [ 2 ], flag 2 0x02uy
            ParamField.ReverseCode, "Reverse code", [ 2 ], flag 2 0x04uy
            ParamField.WiegandNoParity, "Wiegand no parity", [ 2 ], flag 2 0x08uy
            ParamField.Rs485, "RS-485", [ 2 ], flag 2 0x10uy
            ParamField.D2Unused, "d2.5-7 (unused)", [ 2 ], bits 2 0xE0uy
            ParamField.CodeType, "Code type", [ 3 ], number 3 0x03uy 0
            ParamField.Bcc7Uid, "Convert for Z5000", [ 3 ], flag 3 0x04uy
            ParamField.D3Unused, "d3.3-7 (unused)", [ 3 ], bits 3 0xF8uy
            ParamField.D4, "d4", [ 4 ], bits 4 0xFFuy
            ParamField.OpenTime, "Open time", [ 5; 6 ], openTime
            ParamField.D7, "d7 (unknown)", [ 7 ], bits 7 0xFFuy
            ParamField.D8, "d8 (unknown)", [ 8 ], bits 8 0xFFuy
        ]

    let private entry (field: ParamField) =
        match table |> List.tryFind (fun (f, _, _, _) -> f = field) with
        | Some e -> e
        | None when field = ParamField.Length -> field, "2A length", [], (Number, (fun raw -> Nullable raw.Length))
        | None -> invalidArg (nameof field) "not a parameter field"

    /// Every field of the 2A data in display order, with the data indexes each lives in (Length is not one).
    let internal layout = table |> List.map (fun (f, _, bytes, _) -> f, bytes)

    /// The field's English name, as the CLI, the logs and the session record show it.
    [<CompiledName("Caption")>]
    let caption field =
        let _, name, _, _ = entry field
        name

    /// The field's value in 2A data; null where the data has no such byte.
    let internal read field (raw: byte[]) =
        let _, _, _, (_, reader) = entry field
        reader raw

    /// The field's value in a block; null where the block has no such byte.
    [<CompiledName("Value")>]
    let value (block: ParamBlock) field = read field block.Raw

    /// A value as English text: "on"/"off" for a switch (d1.5 too), "N ms" for the open time, hex for the other unknown
    /// bits and bytes, "absent" for null.
    [<CompiledName("Text")>]
    let text field (v: Nullable<int>) =
        let _, _, _, (kind, _) = entry field

        if not v.HasValue then
            "absent"
        else
            match kind with
            | Switch -> if v.Value <> 0 then "on" else "off"
            | Number -> string v.Value
            | Bits -> v.Value.ToString("X2")
            | Milliseconds -> $"{v.Value} ms"

    /// The Wiegand format a protocol index names, as its bit counts ("26", "34/58"); with `noParity`, the counts
    /// without parity bits, as the reader's Wiegand-no-parity switch sends them. Null for 0 (factory settings) and
    /// for an index past the list.
    [<CompiledName("WiegandBits")>]
    let wiegandBits (protocol: int) (noParity: bool) : string | null =
        let names =
            if noParity then
                [| "24"; "32"; "40"; "48"; "56"; "34/58" |]
            else
                [| "26"; "34"; "42"; "50"; "58"; "34/58" |]

        if protocol >= 1 && protocol <= names.Length then
            names[protocol - 1]
        else
            null

/// One parameter field that differs between two blocks. Values as ParamFields.value reads them.
type ParamChange =
    {
        Field: ParamField
        Before: Nullable<int>
        After: Nullable<int>
    }

    member c.Caption = ParamFields.caption c.Field
    member c.BeforeText = ParamFields.text c.Field c.Before
    member c.AfterText = ParamFields.text c.Field c.After

/// What a Write param (1C) does to the stored block, and whether a read-back shows it (A §4).
[<RequireQualifiedAccess>]
module ParamWrite =

    let private compare (include': int list -> bool) (a: ParamBlock) (b: ParamBlock) =
        let ra, rb = a.Raw, b.Raw

        [|
            for field, bytes in ParamFields.layout do
                if include' bytes then
                    let before, after = ParamFields.read field ra, ParamFields.read field rb

                    if before <> after then
                        {
                            Field = field
                            Before = before
                            After = after
                        }
        |]

    /// The 1C data bytes of a write frame.
    let private payload (frame: byte[]) =
        if isNull (box frame) || frame.Length < 7 || frame[3] <> Command.WriteParams then
            invalidArg (nameof frame) "not a Write param (1C) frame"

        frame[4 .. frame.Length - 3]

    /// The 2A data indexes a frame writes: its data bytes land on d1, d2, … in order.
    [<CompiledName("WrittenIndexes")>]
    let writtenIndexes (before: ParamBlock) (frame: byte[]) =
        [| 1 .. min (payload frame).Length (before.Length - 1) |]

    /// On a 5-byte reply d4 is a check byte the reader keeps so that d0..d4 sum to the same value (hardware:
    /// Matrix-II 0.0.15 and CP-Z-2 1.7.28, SPEC §8 rows 16–17). A 1C frame never writes it there.
    let private derivedCheckByte (before: ParamBlock) = before.Length = 5

    /// The block the reader should hold after accepting `frame`: the frame's bytes on d1.., d0 unchanged, and
    /// on 5-byte replies d4 moved so the block sum stays the same.
    [<CompiledName("ExpectedAfter")>]
    let expectedAfter (before: ParamBlock) (frame: byte[]) =
        let old = before.Raw
        let raw = before.Raw
        let data = payload frame
        let n = min data.Length (raw.Length - 1)
        Array.blit data 0 raw 1 n

        if derivedCheckByte before then
            let sum (b: byte[]) = int b[1] + int b[2] + int b[3]
            raw[4] <- byte ((int old[4] + sum old - sum raw) &&& 0xFF)

        ParamBlock raw

    /// Every field where two blocks differ. A derived check byte (d4 on 5-byte replies) is not listed: it follows
    /// the other bytes.
    [<CompiledName("Differences")>]
    let differences (a: ParamBlock) (b: ParamBlock) =
        compare (fun bytes -> not (derivedCheckByte a && bytes = [ 4 ])) a b

    /// Every field the write changes, including what the rebuild drops without being asked
    /// (a hidden Convert for Z5000, the HID-analysis bit, unused bits). A derived check byte is not listed.
    [<CompiledName("Changes")>]
    let changes (before: ParamBlock) (frame: byte[]) =
        differences before (expectedAfter before frame)

    /// Fields where the reader will still differ from `target` after accepting `frame`: what a restore cannot set.
    [<CompiledName("NotRestorable")>]
    let notRestorable (before: ParamBlock) (frame: byte[]) (target: ParamBlock) =
        differences (expectedAfter before frame) target

    /// True when some field the write changes ends as `target` has it. A frame always rewrites some fields (open
    /// time 0 is sent as 100 ms, dropped bits), so only then is a restore worth sending.
    [<CompiledName("BringsCloser")>]
    let bringsCloser (before: ParamBlock) (frame: byte[]) (target: ParamBlock) =
        let left = notRestorable before frame target |> Array.map _.Field |> set
        changes before frame |> Array.exists (fun c -> not (left.Contains c.Field))

    /// Fields in the written bytes where the read-back is not what was written.
    [<CompiledName("Mismatches")>]
    let mismatches (before: ParamBlock) (frame: byte[]) (readBack: ParamBlock) =
        let written = set (writtenIndexes before frame)

        let result =
            compare (List.forall written.Contains) (expectedAfter before frame) readBack

        if readBack.Length <> before.Length then
            Array.append
                result
                [|
                    {
                        Field = ParamField.Length
                        Before = Nullable before.Length
                        After = Nullable readBack.Length
                    }
                |]
        else
            result

    /// Fields outside the written bytes that the read-back shows differently from what was expected
    /// (d0, a check byte that broke its rule, …). Before = expected, After = read back.
    [<CompiledName("ChangedElsewhere")>]
    let changedElsewhere (before: ParamBlock) (frame: byte[]) (readBack: ParamBlock) =
        let written = set (writtenIndexes before frame)
        compare (List.exists (written.Contains >> not)) (expectedAfter before frame) readBack