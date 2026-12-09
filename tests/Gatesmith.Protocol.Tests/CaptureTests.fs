/// Real captures against expected values. Each expected value names its source; captures hold raw bytes only.
module Gatesmith.Protocol.Tests.CaptureTests

open Xunit
open Swensen.Unquote
open System.Text.RegularExpressions
open Gatesmith.Protocol
open Gatesmith.Protocol.Tests.Fixtures

/// A real reader's captures: captures/<Name>/ and expected/<Name>.json.
type private RealReader =
    {
        Name: string
        ReadLog: string
        KeysLog: string
    }

let private readers =
    [
        {
            Name = "cpz2-mfi-1.7.28"
            ReadLog = "probe-read.jsonl"
            KeysLog = "probe-keys.jsonl"
        }
        {
            Name = "matrix2-mfi-0.0.15"
            ReadLog = "gatesmith-read.jsonl"
            KeysLog = "gatesmith-keys.jsonl"
        }
    ]

let private reader name =
    readers |> List.find (fun r -> r.Name = name)

let private dir (r: RealReader) = $"captures/{r.Name}"

let readerNames () : obj[] seq =
    readers |> Seq.map (fun r -> [| r.Name :> obj |])

let private b (v: bool) = if v then "true" else "false"

/// Status byte of the first 5E reply. Key bytes are masked in every log, the status byte is not.
let private keyStatus (r: RealReader) =
    jsonl $"{dir r}/{r.KeysLog}"
    |> Array.tryPick (fun e ->
        match str e "dir", str e "cmd", str e "hex" with
        | Some "rx", Some "5E", Some h -> Some(h.Split(' ')[4])
        | _ -> None)
    |> Option.defaultValue "missing"

/// The reader's reply to V15's Write param, where a write was captured.
let private writeReply (r: RealReader) =
    let file = $"{dir r}/v15-write-traffic.jsonl"

    if System.IO.File.Exists(path file) then
        match v15Exchanges file |> List.filter (fun (tx, _) -> tx[3] = Command.WriteParams) with
        | [ (_, rx) ] ->
            let w = reply rx

            [
                "write.replyType", w.FrameType.ToString("X2")
                "write.replyStatus", w.Status.ToString("X2")
            ]
        | many -> failwith $"{file}: {many.Length} writes"
    else
        []

/// Decodes the captured replies and returns the value for an expected-field name.
let private decoded (r: RealReader) : Map<string, string> =
    let replies = probeReplies $"{dir r}/{r.ReadLog}"
    let version = reply replies["28"]
    let info = (DeviceInfo.tryDecode version.Data).Value
    let caps = Capabilities.ofDevice info
    let p = ParamBlock (reply replies["2A"]).Data
    let filterReply = reply replies["2B"]
    let filters = FilterBlock filterReply.Data
    let fs = filters.Decode caps.ZeroInverted

    let on =
        [
            "Filter1", fs.Filter1
            "Filter2", fs.Filter2
            "Filter2Exception", fs.Filter2Exception
            "Zero", fs.Zero
            "Otp1", fs.Otp1
            "Otp2", fs.Otp2
            "Otp2Plus", fs.Otp2Plus
            "Mf3", fs.Mf3
            "SmKey", fs.SmKey
            "SmKeyPlus", fs.SmKeyPlus
            "Counter", fs.Counter
            "CounterMake", fs.CounterMake
            "CounterDelete", fs.CounterDelete
            "ILogic", fs.ILogic
            "MPlus", fs.MPlus
            "LocalFilterEn", fs.LocalFilterEn
            "AllowAllLocalFilterWork", fs.AllowAllLocalFilterWork
        ]
        |> List.filter snd
        |> List.map fst
        |> String.concat " "

    Map.ofList
        [
            "device.model", string info.Model
            "device.v15VersionText", info.V15VersionText
            "device.firmware", string info.Firmware
            "params.mode", string p.Mode
            "params.protocol", string p.Protocol
            "params.interface", string p.Interface
            "params.codeType", string p.CodeType
            "params.restrictTm", b p.RestrictTm
            "params.reverseCode", b p.ReverseCode
            "params.bcc7Uid", b p.Bcc7Uid
            "params.wiegandNoParity", b p.WiegandNoParity
            "params.pulseOnlyTm", b (caps.PulseOnlyTmVisible && p.Interface = 1)
            "params.dataLength", string p.Length
            "params.d4",
            (if p.D4.HasValue then
                 p.D4.Value.ToString("X2")
             else
                 "absent")
            "params.openTime",
            (if p.OpenTime100ms.HasValue then
                 string p.OpenTime100ms.Value
             else
                 "absent")
            "params.unusedBits", String.concat " " p.UnusedBitsSet
            "params.v15WriteFrame", Hex.format (p.ToWriteFrame(caps, WritePolicy.V15))
            "caps.bcc7UidVisible", b caps.Bcc7UidVisible
            "caps.pulseOnlyTmVisible", b caps.PulseOnlyTmVisible
            "caps.wiegandNoParityVisible", b caps.WiegandNoParityVisible
            "caps.lockVisible", b caps.LockVisible
            "caps.openTimeVisible", b caps.OpenTimeVisible
            "caps.v15ReadsFilters", b caps.V15ReadsFilters
            "filters.status", filterReply.Status.ToString("X2")
            "filters.header", b filters.HasValidHeader
            "filters.on", on
            "filters.zeroBit", b (filterReply.Data[0x10] &&& 0x10uy <> 0uy)
            "keys.slot0.status", keyStatus r
            yield! writeReply r
        ]

let cases () : obj[] seq =
    readers
    |> Seq.collect (fun r ->
        expectations $"expected/{r.Name}.json"
        |> Seq.map (fun e -> [| r.Name :> obj; e.Field :> obj; e.Value :> obj; e.Source :> obj |]))

[<Theory>]
[<MemberData(nameof cases)>]
let ``real capture decodes to the expected value`` (readerName: string, field: string, value: string, source: string) =
    let d = decoded (reader readerName)
    test <@ knownSources.Contains source @>
    test <@ d.ContainsKey field @>
    test <@ d[field] = value @>

/// The reads V15's Read param makes (A §2, B §1): 28, 2A, then 2B in protected mode where the model has filters.
let private v15Reads (replies: Map<string, byte[]>) =
    let caps =
        Capabilities.ofDevice (DeviceInfo.tryDecode (reply replies["28"]).Data).Value

    let p = ParamBlock (reply replies["2A"]).Data

    [
        Requests.version ()
        Requests.readParams ()
        if caps.V15ReadsFilters && p.Mode = 1 then
            Requests.readFilters ()
    ]

[<Theory>]
[<MemberData(nameof readerNames)>]
let ``our request frames are byte-identical to V15's (v15-traffic)`` (readerName: string) =
    let r = reader readerName
    let sent = v15Exchanges $"{dir r}/v15-traffic.jsonl" |> List.map (fst >> Hex.format)
    let expected = v15Reads (probeReplies $"{dir r}/{r.ReadLog}") |> List.map Hex.format
    test <@ sent = expected @>

[<Theory>]
[<MemberData(nameof readerNames)>]
let ``V15 and Gatesmith got the same replies from the reader`` (readerName: string) =
    let r = reader readerName
    let ours = probeReplies $"{dir r}/{r.ReadLog}"
    let v15 = v15Exchanges $"{dir r}/v15-traffic.jsonl"

    let pairs =
        v15
        |> List.map (fun (tx, rx) -> Hex.format rx, Hex.format ours[tx[3].ToString("X2")])

    test <@ pairs |> List.forall (fun (a, b) -> a = b) @>

[<Theory>]
[<MemberData(nameof readerNames)>]
let ``no key bytes in the key capture`` (readerName: string) =
    let r = reader readerName

    for e in jsonl $"{dir r}/{r.KeysLog}" do
        match str e "dir", str e "cmd", str e "hex" with
        | Some "rx", Some "5E", Some h -> test <@ Regex.IsMatch(h, @"^02 07 [0-9A-F]{2} 5E [0-9A-F]{2}( \*\*)*\s*$") @>
        | _ -> ()

[<Fact>]
let ``Matrix-II Write param: V15 sent what the core predicts and the reader kept every byte (v15-traffic, hardware)``
    ()
    =
    let file = "captures/matrix2-mfi-0.0.15/v15-write-traffic.jsonl"

    let blocked =
        jsonl file
        |> Array.filter (fun e -> str e "ev" = Some "blocked")
        |> Array.length

    let exchanges = v15Exchanges file

    let at cmd =
        exchanges |> List.filter (fun (tx, _) -> tx[3] = cmd) |> List.map snd

    let version = at Command.Version |> List.head |> reply
    let caps = Capabilities.ofDevice (DeviceInfo.tryDecode version.Data).Value
    let paramsData = at Command.ReadParams |> List.map (fun rx -> (reply rx).Data)
    let filters = at Command.ReadFilters |> List.map Hex.format

    let predicted =
        Hex.format ((ParamBlock paramsData.Head).ToWriteFrame(caps, WritePolicy.V15))

    let sent =
        exchanges
        |> List.filter (fun (tx, _) -> tx[3] = Command.WriteParams)
        |> List.map (fst >> Hex.format)

    let paramsHex = paramsData |> List.map Hex.format
    test <@ blocked = 0 @>
    test <@ sent = [ predicted ] @>
    test <@ paramsHex.Length = 2 && paramsHex[1] = paramsHex[0] @>
    test <@ filters.Length = 2 && filters[1] = filters[0] @>
    let before, after = ParamBlock paramsData[0], ParamBlock paramsData[1]
    let frame = hex predicted
    test <@ ParamWrite.mismatches before frame after = [] @>
    test <@ ParamWrite.changedElsewhere before frame after = [] @>

/// TX frames and RX replies of a gatesmith traffic log, in order.
let private traffic (file: string) =
    [
        for e in jsonl file do
            match str e "dir", str e "hex" with
            | Some("tx" | "rx" as d), Some h -> d, h
            | _ -> ()
    ]

[<Fact>]
let ``Matrix-II round trip by Gatesmith: Reverse code on, then restore (hardware, TESTPLAN L2)`` () =
    let dir = "captures/matrix2-mfi-0.0.15"

    let write, restore =
        traffic $"{dir}/gatesmith-L2-write.jsonl", traffic $"{dir}/gatesmith-L2-restore.jsonl"

    let sent (t: (string * string) list) =
        t |> List.filter (fst >> (=) "tx") |> List.map snd

    let lastParams (t: (string * string) list) =
        ParamBlock (reply (hex (t |> List.findBack (fun (d, h) -> d = "rx" && h.Contains " 2A 55 ") |> snd))).Data

    let original = ParamBlock(hex "01 00 00 00 A6")
    let caps = Capabilities.ofDevice (DeviceInfo.tryDecode (hex "0F 00 00 01")).Value
    let frame = original.WithReverseCode(true).ToWriteFrame(caps, WritePolicy.V15)
    let afterWrite = lastParams write

    // The write: V15's reads, the re-read guard, one 1C, the read-back.
    test
        <@
            sent write =
                [
                    "02 07 07 28 00 38 00"
                    "02 07 07 2A 00 3A 00"
                    "02 07 07 2B 00 3B 00"
                    "02 07 07 28 00 38 00"
                    "02 07 07 2A 00 3A 00"
                    Hex.format frame
                    "02 07 07 2A 00 3A 00"
                ]
        @>

    test <@ ParamWrite.mismatches original frame afterWrite = [] @>
    // d4 is a check byte the reader recomputes; Gatesmith predicts it, so nothing is "changed elsewhere".
    test <@ Hex.format afterWrite.Raw = "01 00 04 00 A2" @>
    test <@ ParamWrite.changedElsewhere original frame afterWrite = [] @>

    // The restore sends V15's unchanged-block frame and the reader is back to the original bytes.
    test <@ sent restore |> List.filter (fun f -> f.StartsWith "02 0B") = [ "02 0B 09 1C 00 00 00 32 00" ] @>
    test <@ Hex.format (lastParams restore).Raw = Hex.format original.Raw @>

[<Fact>]
let ``Matrix-II check byte d4: d0..d4 sum to A7 after every write (hardware, SPEC §8 row 16)`` () =
    let dir = "captures/matrix2-mfi-0.0.15"

    let blocks =
        [
            "gatesmith-L2-write.jsonl"
            "gatesmith-L2-restore.jsonl"
            "gatesmith-d4-write.jsonl"
            "gatesmith-d4-restore.jsonl"
        ]
        |> List.collect (fun f ->
            traffic $"{dir}/{f}"
            |> List.filter (fun (d, h) -> d = "rx" && h.Contains " 2A 55 ")
            |> List.map (fun (_, h) -> (reply (hex h)).Data))

    let sums =
        blocks |> List.map (Array.sumBy int >> fun s -> s &&& 0xFF) |> List.distinct

    let d4s =
        blocks |> List.map (fun b -> b[4].ToString("X2")) |> List.distinct |> List.sort

    test <@ sums = [ 0xA7 ] @>
    test <@ d4s = [ "A2"; "A5"; "A6" ] @>

    let original = ParamBlock(hex "01 00 00 00 A6")
    let caps = Capabilities.ofDevice (DeviceInfo.tryDecode (hex "0F 00 00 01")).Value
    let frame = original.WithRestrictTm(true).ToWriteFrame(caps, WritePolicy.V15)
    test <@ Hex.format (ParamWrite.expectedAfter original frame).Raw = "01 00 01 00 A5" @>