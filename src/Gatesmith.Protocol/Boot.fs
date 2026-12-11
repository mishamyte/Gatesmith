namespace Gatesmith.Protocol

open System
open System.Globalization
open System.Text

/// What the bootloader answered a frame with (C §6.3, §6.4).
[<RequireQualifiedAccess>]
type BootReply =
    /// Four bytes whose check byte matches: the first is the status (`BootStatus`).
    | Status of code: byte
    /// "ASK1" and a block number: the 32-bit family's bootloader asking for a block (C §6.4); None when its digits
    /// are not digits.
    | Ask of block: int option
    /// Fewer than four bytes, or four whose check byte does not match: C §4.3's "No connection".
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

    /// Record taken; the original then sends one more and ends at the next AB (C §6.3). Whether the reader needs that
    /// record is open (C §9 item 3). On the last record the update ends at once.
    [<Literal>]
    let TakenEnding = 0xACuy

    /// Record taken; go on in the 32-bit family's blocks.
    [<Literal>]
    let TakenBlocks = 0xADuy

/// The next thing to send in an old-type update (C §4.3).
[<RequireQualifiedAccess>]
type OldBootStep =
    /// Record `index`: the next one, or the same again after a refusal or no answer.
    | SendRecord of index: int
    /// Every record was taken, or the reader asked to end: the end of programming (E1, C §4.4).
    | SendEnd
    /// Stop: the reader refused the same record too often, stopped answering, answered with a status Gatesmith does
    /// not know, or asked for what Gatesmith does not send. Why, in English.
    | Fail of why: string

/// Where an old-type update is (C §4.2): the image's records, those the reader took (so also the record in flight),
/// whether it asked to end (AC), and the refusals of the record in flight and the frames in a row without an answer.
type OldBootState =
    {
        Records: int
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

    /// Refusals of one record before Gatesmith stops; the original configurator never stops (SPEC §4 item 9).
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

    /// The length of a status answer (C §6.3).
    [<Literal>]
    let StatusLength = 4

    /// The length of an ASK1 answer: "ASK1", two more bytes and a three-digit block number (C §6.4).
    [<Literal>]
    let AskLength = 10

    /// How long the answer whose first `count` bytes are in `bytes` is: `AskLength` once they start "ASK1", else
    /// `StatusLength` (C §6.1).
    [<CompiledName("AnswerLength")>]
    let answerLength (bytes: byte[]) (count: int) =
        if
            count >= 4
            && bytes[0] = 'A'B
            && bytes[1] = 'S'B
            && bytes[2] = 'K'B
            && bytes[3] = '1'B
        then
            AskLength
        else
            StatusLength

    /// The bootloader's answer, from the bytes read after a frame (C §6.1, §6.3, §6.4): "ASK1" and six more bytes, or
    /// four whose sum seeded with 0x5A is 0 modulo 256.
    [<CompiledName("Reply")>]
    let reply (bytes: byte[]) : BootReply =
        if bytes.Length >= AskLength && answerLength bytes bytes.Length = AskLength then
            match
                Int32.TryParse(Encoding.ASCII.GetString(bytes, 7, 3), NumberStyles.None, CultureInfo.InvariantCulture)
            with
            | true, block -> BootReply.Ask(Some block)
            | _ -> BootReply.Ask None
        elif
            bytes.Length >= StatusLength
            && (0x5A + int bytes[0] + int bytes[1] + int bytes[2] + int bytes[3]) &&& 0xFF = 0
        then
            BootReply.Status bytes[0]
        else
            BootReply.NoStatus

    /// An update's start for an image of `records` records: record 0 goes first.
    let start (records: int) : OldBootState * OldBootStep =
        if records < 1 || records > Rom.MaxOldRecords then
            invalidArg (nameof records) $"an old-type image has 1 to {Rom.MaxOldRecords} records, not {records}"

        {
            Records = records
            Taken = 0
            Ending = false
            Refusals = 0
            Unanswered = 0
        },
        OldBootStep.SendRecord 0

    /// After record `state.Taken` got `answer`: the state and what to send next (C §4.3). AB takes the record and ends
    /// once AC came before it or no record is left; AC takes it and asks for one more (or ends, when none is left); a
    /// refusal or no answer sends it again, up to `MaxRefusals` refusals or `Tries` tries. Unlike the original
    /// configurator, the last record is sent again after a refusal or no answer (the original sends it once: its
    /// "Given all" check then ends), an unknown status stops (it sends the record again), and AD or ASK1 stop (it goes
    /// on in the 32-bit family's blocks, which Gatesmith does not send).
    let next (state: OldBootState) (answer: BootReply) : OldBootState * OldBootStep =
        let i = state.Taken

        match answer with
        | BootReply.Status(BootStatus.Taken | BootStatus.TakenEnding as code) ->
            let taken = i + 1
            let ended = (code = BootStatus.Taken && state.Ending) || taken >= state.Records

            { state with
                Taken = taken
                Ending = state.Ending || code = BootStatus.TakenEnding
                Refusals = 0
                Unanswered = 0
            },
            (if ended then
                 OldBootStep.SendEnd
             else
                 OldBootStep.SendRecord taken)
        | BootReply.Status BootStatus.Refused ->
            let refusals = state.Refusals + 1

            { state with
                Refusals = refusals
                Unanswered = 0
            },
            (if refusals >= MaxRefusals then
                 OldBootStep.Fail $"the reader refused record {i} {refusals} times"
             else
                 OldBootStep.SendRecord i)
        | BootReply.Status BootStatus.TakenBlocks ->
            state,
            OldBootStep.Fail
                $"the reader asked for the 32-bit family's blocks (AD after record {i}), which Gatesmith does not send"
        | BootReply.Ask block ->
            let which = block |> Option.map string |> Option.defaultValue "?"

            state,
            OldBootStep.Fail
                $"the reader asked for block {which} (ASK1 after record {i}), which Gatesmith does not send"
        | BootReply.Status code -> state, OldBootStep.Fail $"the reader answered record {i} with status {code:X2}"
        | BootReply.NoStatus ->
            let tries = state.Unanswered + 1

            { state with Unanswered = tries },
            (if tries >= Tries then
                 OldBootStep.Fail $"no answer to record {i} after {tries} tries"
             else
                 OldBootStep.SendRecord i)