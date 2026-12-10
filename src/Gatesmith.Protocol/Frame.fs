namespace Gatesmith.Protocol

/// The frame-type byte (offset 1).
[<RequireQualifiedAccess>]
module FrameType =

    /// Every request except Write param, and the replies to them (a reply echoes its request's type, SPEC §8 row 18).
    [<Literal>]
    let Normal = 0x07uy

    /// Write param (1C) requests and their replies.
    [<Literal>]
    let WriteParams = 0x0Buy

/// The reply status byte (offset 4).
[<RequireQualifiedAccess>]
module Status =

    [<Literal>]
    let Ok = 0x55uy

    /// Seen on 1F: "The Object Card must be registered".
    [<Literal>]
    let CardMustBeRegistered = 0x20uy

/// A reply from the reader: 02 TT LEN CMD STATUS DATA… SUM16LE.
type Reply =
    {
        FrameType: byte
        Command: byte
        Status: byte
        Data: byte[]
        Raw: byte[]
    }

    member r.IsOk = r.Status = Status.Ok

/// What sits at the start of a receive buffer.
[<RequireQualifiedAccess>]
type ParseResult =
    /// More bytes are needed before anything can be decided.
    | NeedMore
    /// The first `count` bytes cannot start a frame: drop them and parse again.
    | Skip of count: int
    /// A complete reply with a valid checksum, `length` bytes long.
    | Frame of reply: Reply * length: int
    /// A candidate frame with a wrong checksum. Drop one byte and parse again to resync.
    | BadChecksum of raw: byte[]

/// Normal-mode framing (00_core §3). Bootloader traffic does not use this.
[<RequireQualifiedAccess>]
module Frame =

    [<Literal>]
    let Start = 0x02uy

    /// The smallest reply: 02 TT LEN CMD STATUS plus 2 checksum bytes.
    [<Literal>]
    let MinReplyLength = 7

    /// 02 TYPE LEN CMD DATA… SUM16LE, where LEN counts the whole frame.
    [<CompiledName("Build")>]
    let build (frameType: byte) (command: byte) (data: byte[]) : byte[] =
        let len = data.Length + 6

        if len > 255 then
            invalidArg (nameof data) "a frame is at most 255 bytes"

        let f = Array.zeroCreate<byte> len
        f[0] <- Start
        f[1] <- frameType
        f[2] <- byte len
        f[3] <- command
        Array.blit data 0 f 4 data.Length
        let s = Checksum.sum16 f 0 (len - 2)
        f[len - 2] <- byte (s &&& 0xFFus)
        f[len - 1] <- byte (s >>> 8)
        f

    /// A request with frame type 07.
    [<CompiledName("Request")>]
    let request (command: byte) (data: byte[]) = build FrameType.Normal command data

    /// Looks for a reply at buffer[0..count-1]. Rejects only on a bad checksum: type, echo and length
    /// are the caller's to judge.
    [<CompiledName("Parse")>]
    let parse (buffer: byte[]) (count: int) : ParseResult =
        if count <= 0 then
            ParseResult.NeedMore
        elif buffer[0] <> Start then
            let next = System.Array.IndexOf(buffer, Start, 1, count - 1)
            ParseResult.Skip(if next < 0 then count else next)
        elif count < 3 then
            ParseResult.NeedMore
        else
            let len = int buffer[2]

            if len < MinReplyLength then
                ParseResult.Skip 1
            elif count < len then
                ParseResult.NeedMore
            else
                let raw = buffer[0 .. len - 1]
                let sum = Checksum.sum16 raw 0 (len - 2)
                let wire = uint16 raw[len - 2] ||| (uint16 raw[len - 1] <<< 8)

                if sum <> wire then
                    ParseResult.BadChecksum raw
                else
                    let reply =
                        {
                            FrameType = raw[1]
                            Command = raw[3]
                            Status = raw[4]
                            Data = raw[5 .. len - 3]
                            Raw = raw
                        }

                    ParseResult.Frame(reply, len)

    /// How many leading bytes the caller should drop after a parse.
    [<CompiledName("Consumed")>]
    let consumed (result: ParseResult) =
        match result with
        | ParseResult.NeedMore -> 0
        | ParseResult.Skip n -> n
        | ParseResult.Frame(_, len) -> len
        | ParseResult.BadChecksum _ -> 1