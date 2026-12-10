/// FsCheck properties: they guard invariants, not facts about readers.
module Gatesmith.Protocol.Tests.Properties

open FsCheck.Xunit
open Gatesmith.Protocol

let private block (d0: byte) d1 d2 d3 = ParamBlock [| d0; d1; d2; d3 |]

/// a and b differ only inside mask at index i.
let private onlyChanged (a: byte[]) (b: byte[]) i (mask: byte) =
    Array.length a = Array.length b
    && Array.forall2 (fun (x: byte) (y: byte) -> x = y) (Array.removeAt i a) (Array.removeAt i b)
    && (a[i] &&& ~~~mask) = (b[i] &&& ~~~mask)

[<Property>]
let ``each With… touches only its own bits`` (d0: byte, d1: byte, d2: byte, d3: byte, on: bool, n: byte) =
    let p = block d0 d1 d2 d3
    let r = p.Raw

    [
        (p.WithLock on).Raw, 1, 0x40uy
        (p.WithLockPolarity on).Raw, 1, 0x80uy
        (p.WithProtocol(int (n % 8uy))).Raw, 1, 0x07uy
        (p.WithInterface(int (n % 4uy))).Raw, 1, 0x18uy
        (p.WithRestrictTm on).Raw, 2, 0x01uy
        (p.WithHidAnalysis on).Raw, 2, 0x02uy
        (p.WithReverseCode on).Raw, 2, 0x04uy
        (p.WithWiegandNoParity on).Raw, 2, 0x08uy
        (p.WithRs485 on).Raw, 2, 0x10uy
        (p.WithCodeType(int (n % 4uy))).Raw, 3, 0x03uy
        (p.WithBcc7Uid on).Raw, 3, 0x04uy
    ]
    |> List.forall (fun (q, i, m) -> onlyChanged r q i m)

[<Property>]
let ``With… then read back gives the value`` (d1: byte, on: bool, n: byte) =
    let p = block 0uy d1 0uy 0uy

    (p.WithLock on).Lock = on
    && (p.WithProtocol(int (n % 8uy))).Protocol = int (n % 8uy)
    && (p.WithInterface(int (n % 4uy))).Interface = int (n % 4uy)
    && (p.WithCodeType(int (n % 4uy))).CodeType = int (n % 4uy)

[<Property>]
let ``full-path write with every Keep flag reproduces d1..d3`` (d1: byte, d2: byte, d3: byte) =
    let caps =
        Capabilities.ofDevice (DeviceInfo.tryDecode [| 0uy; 0uy; 1uy; 4uy |]).Value

    let keep =
        { WritePolicy.Compatible with
            KeepUnusedBits = true
            KeepHidAnalysis = true
            KeepHiddenBcc7Uid = true
        }

    let f = (block 0uy d1 d2 d3).ToWriteFrame(caps, keep)
    f[4] = d1 && f[5] = d2 && f[6] = d3

[<Property>]
let ``the compatible write is the read block with its masks`` (d1: byte, d2: byte, d3: byte) =
    let caps =
        Capabilities.ofDevice (DeviceInfo.tryDecode [| 0uy; 0uy; 1uy; 1uy |]).Value // Bcc7Uid hidden

    let f = (block 0uy d1 d2 d3).ToWriteFrame(caps, WritePolicy.Compatible)
    f[4] = (d1 &&& 0xDFuy) && f[5] = (d2 &&& 0x1Duy) && f[6] = (d3 &&& 0x03uy)

[<Property>]
let ``a reply survives garbage that holds no start byte`` (cmd: byte, status: byte, data: byte[], garbage: byte[]) =
    let reply =
        Frame.build FrameType.Normal cmd (Array.append [| status |] (Array.truncate 200 data))

    let junk = garbage |> Array.filter (fun b -> b <> Frame.Start)
    let mutable buf = Array.append junk reply
    let mutable found = None
    let mutable steps = 0

    while found.IsNone && steps < 3 do
        match Frame.parse buf buf.Length with
        | ParseResult.Frame(r, _) -> found <- Some r
        | other -> buf <- buf[Frame.consumed other ..]

        steps <- steps + 1

    match found with
    | Some r ->
        r.Command = cmd
        && r.Status = status
        && r.Data = Array.truncate 200 data
        && r.Raw = reply
    | None -> false

/// A file read as firmware: an image exactly when there is no problem (and reading never throws).
let private readsConsistently (file: byte[]) =
    let read = Rom.read file
    let image = read.Image
    (isNull image) = (read.Problem <> RomProblem.None)

[<Property>]
let ``any bytes read as firmware give an image exactly when there is no problem`` (file: byte[]) =
    readsConsistently file

[<Property>]
let ``a firmware file with any banner and sizes gives an image exactly when there is no problem``
    (payload: byte[], banner: byte[], bannerLength: uint32, size: uint32, honest: bool)
    =
    let bannerLength, size =
        if honest then
            uint32 banner.Length, uint32 (payload.Length + banner.Length + 8)
        else
            bannerLength, size

    readsConsistently (
        Array.concat
            [
                payload
                banner
                System.BitConverter.GetBytes bannerLength
                System.BitConverter.GetBytes size
            ]
    )

[<Property>]
let ``a file with a known banner reads as whole records the bootloader can count, or as damaged``
    (pick: byte, records: uint16, extra: bool)
    =
    let known =
        [|
            "cpz2m", Rom.OldRecord
            "MIIimfi", Rom.OldRecord
            "Z397V2", Rom.OldRecord
            "cpz2nfc_2", Rom.NewRecord
            "Z2_USB_MF-I_ST25", Rom.NewRecord
            "CP-Z-1-GSM", Rom.NewRecord
        |]

    let token, unit = known[int pick % known.Length]

    let text =
        System.Text.Encoding.ASCII.GetBytes(token + "(1-65535) /bild 10:00 01.02.19")

    let payload = int (records % 300us) * unit + (if extra then 1 else 0)

    let file =
        Array.concat
            [
                Array.zeroCreate payload
                text
                System.BitConverter.GetBytes(uint32 text.Length)
                System.BitConverter.GetBytes(uint32 (payload + text.Length + 8))
            ]

    let read = Rom.read file

    match read.Image with
    | null -> read.Problem = RomProblem.BadLength
    | image ->
        read.Problem = RomProblem.None
        && image.Records > 0
        && (unit = Rom.NewRecord || image.Records <= Rom.MaxOldRecords)