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

/// The reader's reply to the original's Write param, where a write was captured.
let private writeReply (r: RealReader) =
    let file = $"{dir r}/reference-write-traffic.jsonl"

    if System.IO.File.Exists(path file) then
        match
            referenceExchanges file
            |> List.filter (fun (tx, _) -> tx[3] = Command.WriteParams)
        with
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
    let fs = filters.Decode caps.FilterLayout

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
            "device.versionText", info.VersionText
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
            "params.referenceWriteFrame", Hex.format (p.ToWriteFrame(caps, WritePolicy.Compatible))
            "caps.bcc7UidVisible", b caps.Bcc7UidVisible
            "caps.pulseOnlyTmVisible", b caps.PulseOnlyTmVisible
            "caps.wiegandNoParityVisible", b caps.WiegandNoParityVisible
            "caps.lockVisible", b caps.LockVisible
            "caps.openTimeVisible", b caps.OpenTimeVisible
            "caps.readsFilters", b caps.ReadsFilters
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

/// The reads of a normal read: 28, 2A, then 2B on models 1, 2, 15, 16 in protected mode (A §2.3, B §2).
let private referenceReads (replies: Map<string, byte[]>) =
    let caps =
        Capabilities.ofDevice (DeviceInfo.tryDecode (reply replies["28"]).Data).Value

    let p = ParamBlock (reply replies["2A"]).Data

    [
        Requests.version ()
        Requests.readParams ()
        if caps.ReadsFilters && p.Mode = 1 then
            Requests.readFilters ()
    ]

[<Theory>]
[<MemberData(nameof readerNames)>]
let ``our request frames are byte-identical to the original (reference-traffic)`` (readerName: string) =
    let r = reader readerName

    let sent =
        referenceExchanges $"{dir r}/reference-traffic.jsonl"
        |> List.map (fst >> Hex.format)

    let expected =
        referenceReads (probeReplies $"{dir r}/{r.ReadLog}") |> List.map Hex.format

    test <@ sent = expected @>

[<Theory>]
[<MemberData(nameof readerNames)>]
let ``the original and Gatesmith got the same replies from the reader`` (readerName: string) =
    let r = reader readerName
    let ours = probeReplies $"{dir r}/{r.ReadLog}"
    let original = referenceExchanges $"{dir r}/reference-traffic.jsonl"

    let pairs =
        original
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
let ``Matrix-II Write param: the original sent what the core predicts and the reader kept every byte (reference-traffic, hardware)``
    ()
    =
    let file = "captures/matrix2-mfi-0.0.15/reference-write-traffic.jsonl"

    let blocked =
        jsonl file
        |> Array.filter (fun e -> str e "ev" = Some "blocked")
        |> Array.length

    let exchanges = referenceExchanges file

    let at cmd =
        exchanges |> List.filter (fun (tx, _) -> tx[3] = cmd) |> List.map snd

    let version = at Command.Version |> List.head |> reply
    let caps = Capabilities.ofDevice (DeviceInfo.tryDecode version.Data).Value
    let paramsData = at Command.ReadParams |> List.map (fun rx -> (reply rx).Data)
    let filters = at Command.ReadFilters |> List.map Hex.format

    let predicted =
        Hex.format ((ParamBlock paramsData.Head).ToWriteFrame(caps, WritePolicy.Compatible))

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
    test <@ ParamWrite.mismatches before frame after = [||] @>
    test <@ ParamWrite.changedElsewhere before frame after = [||] @>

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

    let frame =
        original.WithReverseCode(true).ToWriteFrame(caps, WritePolicy.Compatible)

    let afterWrite = lastParams write

    // The write: the reads, the re-read guard, one 1C, the read-back.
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

    test <@ ParamWrite.mismatches original frame afterWrite = [||] @>
    // d4 is a check byte the reader recomputes; Gatesmith predicts it, so nothing is "changed elsewhere".
    test <@ Hex.format afterWrite.Raw = "01 00 04 00 A2" @>
    test <@ ParamWrite.changedElsewhere original frame afterWrite = [||] @>

    // The restore sends the unchanged-block frame and the reader is back to the original bytes.
    test <@ sent restore |> List.filter (fun f -> f.StartsWith "02 0B") = [ "02 0B 09 1C 00 00 00 32 00" ] @>
    test <@ Hex.format (lastParams restore).Raw = Hex.format original.Raw @>

[<Fact>]
let ``check byte d4: d0..d4 sum to A7 after every write on both readers (hardware, SPEC §8 rows 16-17)`` () =
    let blocks =
        [
            "matrix2-mfi-0.0.15/gatesmith-L2-write.jsonl"
            "matrix2-mfi-0.0.15/gatesmith-L2-restore.jsonl"
            "matrix2-mfi-0.0.15/gatesmith-d4-write.jsonl"
            "matrix2-mfi-0.0.15/gatesmith-d4-restore.jsonl"
            "cpz2-mfi-1.7.28/gatesmith-L3-write.jsonl"
            "cpz2-mfi-1.7.28/gatesmith-L3-restore.jsonl"
        ]
        |> List.collect (fun f ->
            traffic $"captures/{f}"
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
    let frame = original.WithRestrictTm(true).ToWriteFrame(caps, WritePolicy.Compatible)
    test <@ Hex.format (ParamWrite.expectedAfter original frame).Raw = "01 00 01 00 A5" @>

[<Fact>]
let ``CP-Z-2 round trip by Gatesmith: Restrict TM on, then restore (hardware, TESTPLAN L3)`` () =
    let dir = "captures/cpz2-mfi-1.7.28"

    let write, restore =
        traffic $"{dir}/gatesmith-L3-write.jsonl", traffic $"{dir}/gatesmith-L3-restore.jsonl"

    let replies cmd (t: (string * string) list) =
        t
        |> List.filter (fun (d, h) -> d = "rx" && h.Split(' ')[3] = cmd)
        |> List.map (snd >> hex >> reply)

    let original = ParamBlock(hex "01 00 00 00 A6")
    let caps = Capabilities.ofDevice (DeviceInfo.tryDecode (hex "1C 07 01 04")).Value
    let frame = original.WithRestrictTm(true).ToWriteFrame(caps, WritePolicy.Compatible)
    let afterWrite = ParamBlock (replies "2A" write |> List.last).Data
    let writeReply = replies "1C" write |> List.exactlyOne
    let restored = Hex.format (replies "2A" restore |> List.last).Data
    test <@ Hex.format frame = "02 0B 09 1C 00 01 00 33 00" @>
    test <@ writeReply.Status = 0x55uy && writeReply.FrameType = 0x0Buy @>
    test <@ Hex.format afterWrite.Raw = Hex.format (ParamWrite.expectedAfter original frame).Raw @>
    test <@ ParamWrite.changedElsewhere original frame afterWrite = [||] @>
    test <@ restored = "01 00 00 00 A6" @>

[<Fact>]
let ``CP-Z-2 refuses 2C 00 in protected mode and its filter block stays the same (hardware, TESTPLAN L1)`` () =
    let t = traffic "captures/cpz2-mfi-1.7.28/gatesmith-L1-autoset.jsonl"

    let rx cmd =
        t
        |> List.filter (fun (d, h) -> d = "rx" && h.Split(' ')[3] = cmd)
        |> List.map snd

    let sent2C =
        t
        |> List.filter (fun (d, h) -> d = "tx" && h.Split(' ')[3] = "2C")
        |> List.map snd

    let blocks = rx "2B"
    test <@ sent2C = [ "02 07 07 2C 00 3C 00" ] @>
    // The reply echoes the request's frame type: 07 here, 0B after a 1C.
    test <@ rx "2C" = [ "02 07 07 2C 02 3E 00" ] @>
    test <@ blocks.Length = 3 && (blocks |> List.distinct).Length = 1 @>

[<Fact>]
let ``CP-Z-2 in master mode accepts 2C 00: it sets 0x11 bit 0x40 and its check byte (hardware, TESTPLAN L1)`` () =
    let t = traffic "captures/cpz2-mfi-1.7.28/gatesmith-L1-master-autoset.jsonl"

    let rx cmd =
        t
        |> List.filter (fun (d, h) -> d = "rx" && h.Split(' ')[3] = cmd)
        |> List.map snd

    let blocks = rx "2B" |> List.map (fun h -> (reply (hex h)).Data)
    let before, after = blocks[1], List.last blocks

    let changed =
        [
            for i in 0..31 do
                if before[i] <> after[i] then
                    i, before[i], after[i]
        ]

    let halfSums (b: byte[]) =
        Array.sumBy int b[0..15] &&& 0xFF, Array.sumBy int b[16..31] &&& 0xFF

    let params2A = rx "2A" |> List.map (fun h -> Hex.format (reply (hex h)).Data)
    // Master mode does not show in 2A: d0 stays 01 (protected).
    test <@ params2A = [ "01 00 00 00 A6" ] @>
    test <@ rx "2C" = [ "02 07 07 2C 55 91 00" ] @>
    test <@ changed = [ 0x11, 0x36uy, 0x76uy; 0x1F, 0x50uy, 0x10uy ] @>
    // Each 16-byte half of the CP-Z-2 block sums to A6, before and after: 0x1F is a check byte.
    test <@ halfSums before = (0xA6, 0xA6) && halfSums after = (0xA6, 0xA6) @>
    // No displayed switch changed.
    test
        <@
            FilterPlan.changes
                ((FilterBlock before).Decode FilterLayout.CpZ2)
                ((FilterBlock after).Decode FilterLayout.CpZ2)
                =
                [||]
        @>

[<Fact>]
let ``CP-Z-2 refuses 5E right after the user entered master mode, and the log holds no key bytes (hardware, TESTPLAN L4)``
    ()
    =
    let t = traffic "captures/cpz2-mfi-1.7.28/gatesmith-L4-keys-master.jsonl"
    test <@ t = [ "tx", "02 07 08 5E 00 00 6F 00"; "rx", "02 07 07 5E 02 ** **" ] @>

[<Fact>]
let ``Z2USB-MF desktop reader: the original and Gatesmith send only 28, and the original's screen equals the harness run (hardware)``
    ()
    =
    let dir = "captures/z2usb-mf-0.6.5"
    let ours = traffic $"{dir}/gatesmith-read.jsonl"
    let original = referenceExchanges $"{dir}/reference-traffic.jsonl"
    let version = reply (hex (ours |> List.find (fst >> (=) "rx") |> snd))
    let info = (DeviceInfo.tryDecode version.Data).Value
    let caps = Capabilities.ofDevice info

    test
        <@
            info.Is Model.Z2UsbMf
            && string info.Firmware = "0.6.5"
            && info.VersionText = "10.0.6.5"
        @>

    test <@ not caps.ReadsParams && caps.FilterWrite = FilterWriteKind.OpCodes @>
    test <@ ours |> List.filter (fst >> (=) "tx") |> List.map snd = [ Hex.format (Requests.version ()) ] @>
    test <@ original |> List.map (fst >> Hex.format) = [ Hex.format (Requests.version ()) ] @>

    test
        <@ original |> List.map (snd >> Hex.format) = [ Hex.format (hex (ours |> List.find (fst >> (=) "rx") |> snd)) ] @>

    let boxes (file: string) =
        let doc =
            System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path file)).RootElement

        [
            for c in doc.GetProperty("controls").EnumerateArray() do
                if c.GetProperty("cls").GetString() = "TCheckBox" then
                    let isChecked =
                        match c.TryGetProperty "checked" with
                        | true, v -> v.ValueKind = System.Text.Json.JsonValueKind.True
                        | _ -> false

                    c.GetProperty("text").GetString() |> string, c.GetProperty("visible").GetBoolean(), isChecked
        ]
        |> List.sort

    let real = boxes $"{dir}/reference-ui.json"
    let simulated = boxes "captures/reference-sim/m10-1.0.1-write-ui.json"
    test <@ real = simulated @>

[<Fact>]
let ``Z2USB-MF refuses 2A and 2B, which a normal read never sends (hardware, gatesmith read --probe-params --probe-filters)``
    ()
    =
    let t = traffic "captures/z2usb-mf-0.6.5/gatesmith-probe.jsonl"
    let rx = t |> List.filter (fst >> (=) "rx") |> List.map snd
    test <@ rx |> List.tail = [ "02 07 07 2A 02 3C 00"; "02 07 07 2B 02 3D 00" ] @>