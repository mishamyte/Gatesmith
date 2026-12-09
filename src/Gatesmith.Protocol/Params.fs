namespace Gatesmith.Protocol

open System

/// Where Gatesmith may write different bytes from V15. Every flag is off by default, which gives V15's
/// bytes exactly. A flag is switched on only after a capture proves it safe (ARCHITECTURE §5).
type WritePolicy =
    {
        /// Keep d1.5, d2.5–7, d3.3–7 (V15 writes 0).
        KeepUnusedBits: bool
        /// Keep the HID-analysis bit d2.1 on full-path models (V15 clears it).
        KeepHidAnalysis: bool
        /// Keep Bcc7Uid d3.2 when V15 would hide its checkbox (V15 drops it).
        KeepHiddenBcc7Uid: bool
        /// Write an open time of 0 as 0 (V15 turns 0 into 1).
        KeepZeroOpenTime: bool
        /// Keep d4 and d7 in the 13-byte frame (V15 writes 0).
        KeepD4D7: bool
    }

    /// Byte-for-byte what V15 sends.
    static member V15 =
        {
            KeepUnusedBits = false
            KeepHidAnalysis = false
            KeepHiddenBcc7Uid = false
            KeepZeroOpenTime = false
            KeepD4D7 = false
        }

/// The 2A reply data: d0 = mode, d1..d3 = the parameter block, then optional bytes (A §2.1, §4.1).
/// The reply length varies by model: a CP-Z-2 MF-I 1.7.28 sends 5 data bytes, so later bytes may be absent.
/// Immutable: every With… returns a new block that differs only in that field's bits.
[<Sealed>]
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

    /// 0 reader, 1 protected, 2 "your key" (d0 & 0x7F). Not writable through 1C.
    member _.Mode = int (raw[0] &&& 0x7Fuy)
    /// d0 bit 7: V15 logs "Master KEY." on models 15/16.
    member _.MasterKey = bit 0 0x80uy

    /// Wiegand protocol index 0..6; 7 = not defined.
    member _.Protocol = int (raw[1] &&& 0x07uy)
    /// 0 Avto, 1 One TM, 2 UART/RS-485, 3 Wiegand.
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

    /// d4, meaning unknown (CP-Z-2 1.7.28: A6).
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

    /// The Write param (1C) frame for this block. With WritePolicy.V15 it is exactly what V15 sends
    /// after Read param plus the same UI edits (A §4): it rebuilds the bytes and drops what it never shows.
    member _.ToWriteFrame(caps: Capabilities, policy: WritePolicy) : byte[] =
        if not caps.ReadsParams then
            invalidOp "V15 never reads parameters from this model; Gatesmith does not write them"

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

        | _ -> invalidOp "unknown model: V15 blocks writing, and so does Gatesmith"