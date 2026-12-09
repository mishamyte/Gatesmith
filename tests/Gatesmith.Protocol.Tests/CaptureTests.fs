/// Real captures against expected values. Each expected value names its source; captures hold raw bytes only.
module Gatesmith.Protocol.Tests.CaptureTests

open Xunit
open Swensen.Unquote
open System.Text.RegularExpressions
open Gatesmith.Protocol
open Gatesmith.Protocol.Tests.Fixtures

let private dir = "captures/cpz2-mfi-1.7.28"
let private expectedFile = "expected/cpz2-mfi-1.7.28.json"

let private b (v: bool) = if v then "true" else "false"

/// Decodes the captured replies and returns the value for an expected-field name.
let private decoded () : Map<string, string> =
    let replies = probeReplies $"{dir}/probe-read.jsonl"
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
            "keys.slot0.status", defaultArg (probeField $"{dir}/probe-keys.jsonl" "5E" "status") "missing"
        ]

let cases () : obj[] seq =
    expectations expectedFile
    |> Seq.map (fun e -> [| e.Field :> obj; e.Value :> obj; e.Source :> obj |])

[<Theory>]
[<MemberData(nameof cases)>]
let ``CP-Z-2 1.7.28 capture decodes to the expected value`` (field: string, value: string, source: string) =
    let d = decoded ()
    test <@ knownSources.Contains source @>
    test <@ d.ContainsKey field @>
    test <@ d[field] = value @>

[<Fact>]
let ``our request frames are byte-identical to V15's (v15-traffic)`` () =
    let exchanges = v15Exchanges $"{dir}/v15-traffic.jsonl"
    let sent = exchanges |> List.map (fst >> Hex.format)
    test <@ sent = [ Hex.format (Requests.version ()); Hex.format (Requests.readParams ()) ] @>

[<Fact>]
let ``V15 and the probe got the same replies from the reader`` () =
    let probe = probeReplies $"{dir}/probe-read.jsonl"
    let v15 = v15Exchanges $"{dir}/v15-traffic.jsonl" |> List.map (snd >> Hex.format)
    test <@ v15 = [ Hex.format probe["28"]; Hex.format probe["2A"] ] @>

[<Fact>]
let ``no key bytes in the key capture`` () =
    for e in jsonl $"{dir}/probe-keys.jsonl" do
        match str e "dir", str e "cmd", str e "hex" with
        | Some "rx", Some "5E", Some h -> test <@ Regex.IsMatch(h, @"^02 07 [0-9A-F]{2} 5E [0-9A-F]{2}( \*\*)*\s*$") @>
        | _ -> ()