/// The 8-bit family's bootloader: its frames, its answers and the order of an update (C §4–§6).
module Gatesmith.Protocol.Tests.BootTests

open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Protocol.Tests.Fixtures

/// Three whole records, then the 64-byte trailer in a fourth (images are synthetic: vendor files stay out of the repo).
let private image =
    match (Rom.read (rom "cpz2m(1-65535) /bild 12:51 29.03.23 /code 13:00 29.03.23" (3 * Rom.OldRecord))).Image with
    | null -> failwith "not read"
    | i -> i

let private stream = image.Stream.ToArray()

/// A 4-byte answer with its check byte: (0x5A + the four bytes) mod 256 = 0 (C §6.3).
let private status (code: byte) =
    [| code; 0uy; 0uy; byte ((0x100 - ((0x5A + int code) &&& 0xFF)) &&& 0xFF) |]

/// The steps an update takes for `answers`, one per frame, until it ends or fails.
let private steps (records: int) (answers: BootReply list) =
    let rec go state answers acc =
        match answers with
        | [] -> List.rev acc
        | a :: rest ->
            match Boot.next records state a with
            | s, (SendRecord _ as step) -> go s rest (step :: acc)
            | _, step -> List.rev (step :: acc)

    go (fst Boot.start) answers [ snd Boot.start ]

let private taken = Status BootStatus.Taken

[<Fact>]
let ``the end of programming is E1 02 and the sum seeded with 0x55AA`` () =
    test <@ Hex.format (Boot.endFrame ()) = "E1 02 8D 56" @>

[<Fact>]
let ``a record is 70 89, its index, 00 84, 132 bytes of the stream and the seeded sum`` () =
    let frame = Boot.oldRecord image 1
    let sum = (0x55AA + Array.sumBy int frame[0..136]) &&& 0xFFFF
    test <@ frame.Length = 139 @>
    test <@ Hex.format frame[0..4] = "70 89 01 00 84" @>
    test <@ frame[5..136] = stream[132..263] @>
    test <@ (int frame[137], int frame[138]) = (sum &&& 0xFF, sum >>> 8) @>

[<Fact>]
let ``the last record holds the trailer, then the record before it at the same offsets`` () =
    let last = Boot.oldRecord image 3
    test <@ image.Records = 4 && stream.Length - 3 * Rom.OldRecord = 64 @>
    test <@ last[5..68] = stream[396..459] @>
    test <@ last[69..136] = stream[264 + 64 .. 395] @>
    raises<System.ArgumentException> <@ Boot.oldRecord image 4 @>

[<Fact>]
let ``an answer is four bytes with a matching check byte, or ASK1 and a block number`` () =
    let ask = "ASK1???042"B
    let odd = "ASK1???04x"B
    let ab = status BootStatus.Taken
    let broken = Array.append ab[0..2] [| 0uy |]
    let short = ab[0..2]
    let longer = Array.append (status BootStatus.Refused) [| 0xFFuy |]
    test <@ Boot.reply ab = Status 0xABuy && Boot.reply longer = Status 0x02uy @>
    test <@ Boot.reply ask = Ask 42 && Boot.reply odd = Ask -1 @>
    test <@ [ broken; short; [||]; "ASK1"B ] |> List.map Boot.reply = List.replicate 4 NoStatus @>

[<Fact>]
let ``every record taken: each goes once, then the end`` () =
    test <@ steps 4 (List.replicate 4 taken) = [ SendRecord 0; SendRecord 1; SendRecord 2; SendRecord 3; SendEnd ] @>

[<Fact>]
let ``AC asks for one more record, and the answer to it ends the update`` () =
    let ac = Status BootStatus.TakenEnding
    test <@ steps 6 [ taken; ac; taken; taken ] = [ SendRecord 0; SendRecord 1; SendRecord 2; SendEnd ] @>
    test <@ steps 6 [ ac; ac; taken; taken ] = [ SendRecord 0; SendRecord 1; SendRecord 2; SendEnd ] @>
    test <@ steps 2 [ taken; ac ] = [ SendRecord 0; SendRecord 1; SendEnd ] @>

[<Fact>]
let ``a refused record goes again, the last one too, and ten refusals in a row stop`` () =
    let refused = Status BootStatus.Refused
    let tooMany = steps 4 (List.replicate Boot.MaxRefusals refused)

    test <@ steps 2 [ taken; refused; taken ] = [ SendRecord 0; SendRecord 1; SendRecord 1; SendEnd ] @>
    test <@ List.last tooMany = Fail "the reader refused record 0 10 times" @>
    test <@ tooMany.Length = Boot.MaxRefusals + 1 @>

[<Fact>]
let ``a record without an answer goes again, up to seven tries, and any answer starts the count again`` () =
    let silent = List.replicate (Boot.Tries - 1) NoStatus

    let recovered =
        steps 2 (silent @ [ Status BootStatus.Refused ] @ silent @ [ taken; taken ])

    let lost = steps 2 (List.replicate Boot.Tries NoStatus)

    test <@ List.last recovered = SendEnd @>

    test
        <@
            List.last lost = Fail "no answer to record 0 after 7 tries"
            && lost.Length = Boot.Tries + 1
        @>

[<Fact>]
let ``a reader asking for the 32-bit family's blocks, or an unknown status, stops the update`` () =
    let ends answer =
        match List.last (steps 4 [ taken; answer ]) with
        | Fail _ -> true
        | _ -> false

    test <@ [ Status BootStatus.TakenBlocks; Ask 1; Status 0x55uy ] |> List.forall ends @>