namespace Gatesmith.Protocol

open System
open System.Text

/// What the bootloader answered a frame with (C §6.3, §6.4).
type BootReply =
    /// Four bytes whose check byte matches: the first is the status (`BootStatus`).
    | Status of code: byte
    /// "ASK1" and a block number: the 32-bit family's bootloader asking for a block (C §6.4); -1 when a digit is not
    /// one.
    | Ask of block: int
    /// Fewer than four bytes, or four whose check byte does not match: the original configurator's "No connection".
    | NoStatus

/// The status codes of the bootloader's 4-byte answer (C §6.3).
[<RequireQualifiedAccess>]
module BootStatus =

    /// Send the same record again.
    [<Literal>]
    let Refused = 0x02uy

    /// Record taken.
    [<Literal>]
    let Taken = 0xABuy

    /// Record taken; one more is expected, and the update ends on the answer to it.
    [<Literal>]
    let TakenEnding = 0xACuy

    /// Record taken; go on in the 32-bit family's blocks.
    [<Literal>]
    let TakenBlocks = 0xADuy

/// The next thing to send in an old-type update (C §4.3).
type OldBootStep =
    /// Record `index`: the next one, or the same again after a refusal or no answer.
    | SendRecord of index: int
    /// Every record was taken, or the reader asked to end: the end of programming (E1, C §4.4).
    | SendEnd
    /// Stop: the reader refused the same record too often, stopped answering, or asked for what Gatesmith does not
    /// send. Why, in English.
    | Fail of why: string

/// Where an old-type update is (C §4.2): the record sent last, the records the reader took, whether it asked to end
/// (AC), and the refusals and the frames without an answer in a row.
type OldBootState =
    {
        Index: int
        Taken: int
        Ending: bool
        Refusals: int
        Unanswered: int
    }

/// The 8-bit family's bootloader (C §4–§6): its frames, its answers and the order of an update, without I/O.
[<RequireQualifiedAccess>]
module Boot =

    /// Tries for one record that gets no answer: the original configurator stops after 7 (C §4.3, "Stop scan").
    [<Literal>]
    let Tries = 7

    /// Refusals of one record in a row before Gatesmith stops; the original configurator never stops (SPEC §4 item 9).
    [<Literal>]
    let MaxRefusals = 10

    /// The 16-bit sum seeded with 0x55AA that ends bootloader frames, little-endian (`getCRC16`, C §5.1, §4.4).
    let private seeded (frame: byte[]) (count: int) =
        let s = (0x55AA + int (Checksum.sum16 frame 0 count)) &&& 0xFFFF
        frame[count] <- byte (s &&& 0xFF)
        frame[count + 1] <- byte (s >>> 8)

    /// The end of programming: E1 02 and its seeded sum, `E1 02 8D 56` (C §4.4).
    [<CompiledName("EndFrame")>]
    let endFrame () =
        let f = [| 0xE1uy; 0x02uy; 0uy; 0uy |]
        seeded f 2
        f

    /// Record `index` of `image` as the original configurator sends it (C §5.1): `70 89`, the index's low byte, `00
    /// 84`, 132 bytes of the stream and the seeded sum. The last record holds what is left of the stream (the
    /// trailer), then the bytes of the record before it at the same offsets, as the original's reused buffer leaves
    /// them (SPEC §4 item 14).
    [<CompiledName("OldRecord")>]
    let oldRecord (image: RomImage) (index: int) : byte[] =
        if index < 0 || index >= image.Records then
            invalidArg (nameof index) $"record {index} is not one of the image's {image.Records}"

        let stream = image.Stream.Span
        let frame = Array.zeroCreate<byte>(5 + Rom.OldRecord + 2)
        frame[0] <- 0x70uy
        frame[1] <- 0x89uy
        frame[2] <- byte (index &&& 0xFF)
        frame[4] <- 0x84uy
        let start = index * Rom.OldRecord
        let length = min Rom.OldRecord (stream.Length - start)

        if length < Rom.OldRecord && index > 0 then
            stream.Slice(start - Rom.OldRecord + length, Rom.OldRecord - length).CopyTo(frame.AsSpan(5 + length))

        stream.Slice(start, length).CopyTo(frame.AsSpan 5)
        seeded frame (5 + Rom.OldRecord)
        frame

    /// The bootloader's answer, from the bytes read after a frame (C §6.1, §6.3, §6.4): "ASK1" and six more bytes, or
    /// four whose sum seeded with 0x5A is 0 modulo 256.
    [<CompiledName("Reply")>]
    let reply (bytes: byte[]) : BootReply =
        let digit (b: byte) =
            if b >= '0'B && b <= '9'B then int (b - '0'B) else -1

        if bytes.Length >= 10 && Encoding.ASCII.GetString(bytes, 0, 4) = "ASK1" then
            match digit bytes[7], digit bytes[8], digit bytes[9] with
            | a, b, c when a >= 0 && b >= 0 && c >= 0 -> Ask(100 * a + 10 * b + c)
            | _ -> Ask -1
        elif
            bytes.Length >= 4
            && (0x5A + int bytes[0] + int bytes[1] + int bytes[2] + int bytes[3]) &&& 0xFF = 0
        then
            Status bytes[0]
        else
            NoStatus

    /// An update's start: record 0 goes first.
    let start =
        {
            Index = 0
            Taken = 0
            Ending = false
            Refusals = 0
            Unanswered = 0
        },
        SendRecord 0

    /// After record `state.Index` of `records` got `answer`: the state and what to send next (C §4.3). AB takes the
    /// record and ends once AC came before it or no record is left; AC takes it and asks for one more; a refusal or no
    /// answer sends it again, up to `MaxRefusals` refusals or `Tries` tries. Unlike the original configurator, a
    /// refused last record is sent again (its "Given all" check ends instead), an unknown status stops (it sends the
    /// record again), and AD or ASK1 stop (it goes on in the 32-bit family's blocks, which Gatesmith does not send).
    let next (records: int) (state: OldBootState) (answer: BootReply) : OldBootState * OldBootStep =
        let i = state.Index

        match answer with
        | Status code when code = BootStatus.Taken || code = BootStatus.TakenEnding ->
            let taken = i + 1

            let ended = (code = BootStatus.Taken && state.Ending) || taken >= records

            {
                Index = taken
                Taken = taken
                Ending = state.Ending || code = BootStatus.TakenEnding
                Refusals = 0
                Unanswered = 0
            },
            (if ended then SendEnd else SendRecord taken)
        | Status code when code = BootStatus.Refused ->
            let refusals = state.Refusals + 1

            { state with
                Refusals = refusals
                Unanswered = 0
            },
            (if refusals >= MaxRefusals then
                 Fail $"the reader refused record {i} {refusals} times"
             else
                 SendRecord i)
        | Status code when code = BootStatus.TakenBlocks ->
            state, Fail $"the reader asked to go on in blocks (status AD after record {i}), as only newer readers do"
        | Ask block ->
            state, Fail $"the reader asked for block {block} (ASK1 after record {i}), as only newer readers do"
        | Status code -> state, Fail $"the reader answered record {i} with status {code:X2}"
        | NoStatus ->
            let tries = state.Unanswered + 1

            { state with Unanswered = tries },
            (if tries >= Tries then
                 Fail $"no answer to record {i} after {tries} tries"
             else
                 SendRecord i)