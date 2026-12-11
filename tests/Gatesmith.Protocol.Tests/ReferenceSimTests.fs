/// The original configurator, run against a simulated reader (tools/reference-harness), against Gatesmith's model
/// of it.
/// Source of every expectation here: reference-traffic and reference-screen from the harness captures in
/// tests/fixtures/captures/reference-sim. They show what the original sends and shows, not what a reader accepts.
module Gatesmith.Protocol.Tests.ReferenceSimTests

open System.IO
open System.Text.Json
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Protocol.Tests.Fixtures

type SimRun =
    {
        Name: string
        Version: byte[]
        Params: byte[] option
        Filters: byte[] option
        Steps: string list
        Sent: string list
        Ui: JsonElement
    }

let private optHex (e: JsonElement) (name: string) =
    match e.TryGetProperty name with
    | true, v when v.ValueKind = JsonValueKind.String -> Some(hex (v.GetString() |> string))
    | _ -> None

let private load (file: string) =
    let lines = jsonl file
    let meta = lines[0].GetProperty("meta")
    let reader = meta.GetProperty("reader")
    let name = meta.GetProperty("scenario").GetString() |> string

    {
        Name = name
        Version = hex (reader.GetProperty("version").GetString() |> string)
        Params = optHex reader "params"
        Filters = optHex reader "filters"
        Steps =
            [
                for s in meta.GetProperty("steps").EnumerateArray() -> s.GetString() |> string
            ]
        Sent =
            [
                for e in lines[1..] do
                    match str e "ev", str e "hex" with
                    | Some "tx", Some h -> yield h
                    | _ -> ()
            ]
        Ui = JsonDocument.Parse(File.ReadAllText(path $"captures/reference-sim/{name}-ui.json")).RootElement
    }

let private runs =
    lazy
        (Directory.GetFiles(path "captures/reference-sim", "*.jsonl")
         |> Array.map (fun f -> load ("captures/reference-sim/" + Path.GetFileName f))
         |> Array.sortBy _.Name)

let private run name =
    runs.Value |> Array.find (fun r -> r.Name = name)

let names () : obj[] seq =
    runs.Value |> Seq.map (fun r -> [| r.Name :> obj |])

/// Runs Gatesmith does not model on purpose: the original writes parameters to a Z-2 desktop reader from UI defaults,
/// without reading them first. Gatesmith keeps Z-2 readers read-only.
let private notModelled = set [ "m10-1.0.1-write" ]

/// The Z-2 filter boxes the original shows after Read param, by its own captions (B §4).
let private z2Boxes =
    dict
        [
            "OTP 1", FilterField.Otp1
            "OTP 2", FilterField.Otp2
            "Only ILogic", FilterField.ILogic
            "Only MPlus", FilterField.MPlus
            "Allow all local filers to work independently", FilterField.AllowAllLocalFilterWork
            "Local filter EN", FilterField.LocalFilterEn
        ]

/// The frames Gatesmith's core says the original sends for this run, or None where it does not model it.
let predict (r: SimRun) : string list option =
    let info = (DeviceInfo.tryDecode r.Version).Value
    let caps = Capabilities.ofDevice info

    let mutable block =
        if caps.ReadsParams then
            r.Params |> Option.map ParamBlock
        else
            None

    let readsFilters =
        caps.ReadsFilters && (block |> Option.exists (fun b -> b.Mode = 1))

    let filters =
        if readsFilters then
            r.Filters |> Option.map FilterBlock
        else
            None

    let mutable auto = false
    let mutable z2 = FilterSet.Default
    let mutable modelled = true

    let sent = ResizeArray<byte[]>()

    for step in r.Steps do
        match step with
        | "click:Read param" ->
            sent.Add(Requests.version ())

            if caps.ReadsParams then
                sent.Add(Requests.readParams ())

            if readsFilters then
                sent.Add(Requests.readFilters ())
        | "click:Write param" ->
            match block with
            | Some b when caps.WritePath <> WritePath.Blocked -> sent.Add(b.ToWriteFrame(caps, WritePolicy.Compatible))
            | _ -> modelled <- false
        | s when s.StartsWith "text:" ->
            // The original divides the typed milliseconds by 100.
            block <- block |> Option.map (fun b -> b.WithOpenTime100ms(int s[5..] / 100))
        | "check:Avto set filter" -> auto <- true // the original's own caption
        | "tabs" -> () // opens the original's tabs: nothing is sent
        | s when s.Contains ':' && z2Boxes.ContainsKey(s[s.IndexOf ':' + 1 ..]) ->
            z2 <- z2.With(z2Boxes[s[s.IndexOf ':' + 1 ..]], s.StartsWith "check:")
        | "click:Set filter" ->
            match caps.FilterWrite with
            // The original sends inferred 1F codes; Gatesmith refuses Z-2 writes, so the codes are modelled here only.
            | FilterWriteKind.OpCodes -> sent.AddRange(FilterWrite.z2Frames z2)
            | _ ->
                let filtersRead = filters |> Option.exists _.HasValidHeader

                let input =
                    {
                        Device = info
                        Auto = auto
                        FiltersRead = filtersRead
                    }

                match (FilterPlan.decide input).Path with
                | FilterWritePath.AutoSet -> sent.Add(FilterWrite.autoSet ())
                | FilterWritePath.Tlv -> sent.Add(FilterWrite.tlv (filters.Value.Decode caps.ZeroInverted))
                | _ -> () // "not supported" / "The filter parameters were not read."
        | other -> failwith $"no prediction for step '{other}'"

    if modelled then
        Some [ for f in sent -> Hex.format f ]
    else
        None

[<Theory>]
[<MemberData(nameof names)>]
let ``Gatesmith predicts every frame the original sends (reference-traffic)`` (name: string) =
    let r = run name

    match predict r with
    | Some expected -> test <@ r.Sent = expected @>
    | None -> test <@ notModelled.Contains r.Name @>

/// Controls by caption, as the original left them after the steps.
let private controls (r: SimRun) =
    [
        for c in r.Ui.GetProperty("controls").EnumerateArray() ->
            let text = c.GetProperty("text").GetString() |> string
            let cls = c.GetProperty("cls").GetString() |> string

            let isChecked =
                match c.TryGetProperty "checked" with
                | true, v -> v.ValueKind = JsonValueKind.True
                | _ -> false

            cls, text, c.GetProperty("visible").GetBoolean(), isChecked
    ]

/// (shown, checked). Delphi creates no window for a hidden control, so a missing box is a hidden one.
let private checkbox (r: SimRun) caption =
    match
        controls r
        |> List.filter (fun (cls, text, _, _) -> cls = "TCheckBox" && text = caption)
    with
    | [] -> false, false
    | [ (_, _, visible, isChecked) ] -> visible, isChecked
    | many -> failwith $"{r.Name}: {many.Length} check boxes '{caption}'"

[<Theory>]
[<MemberData(nameof names)>]
let ``the original shows the fields that Capabilities says it shows (reference-screen)`` (name: string) =
    let r = run name
    let caps = Capabilities.ofDevice (DeviceInfo.tryDecode r.Version).Value

    if caps.ReadsParams then
        let shown caption = fst (checkbox r caption)
        let bcc7 = shown "Convert for Z5000"
        let pulse = shown "Pulse + only TM"
        let parity = shown "Wiegand without parity"
        let lock = shown "Lock"
        let hid = shown "size Hid"
        test <@ bcc7 = caps.Bcc7UidVisible @>
        test <@ pulse = caps.PulseOnlyTmVisible @>
        test <@ parity = caps.WiegandNoParityVisible @>
        test <@ lock = caps.LockVisible @>
        test <@ hid = caps.HidAnalysisVisible @>

[<Theory>]
[<MemberData(nameof names)>]
let ``the original pre-selects PROG pgm exactly for new-boot-mode models (reference-screen)`` (name: string) =
    let r = run name
    let caps = Capabilities.ofDevice (DeviceInfo.tryDecode r.Version).Value
    let _, prog = checkbox r "PROG pgm"
    test <@ prog = (caps.BootMode = BootMode.New) @>

/// Filter check boxes. The local-filter twins of Counter, Only ILogic and Only MPlus stay hidden, so every
/// caption here is unique in the dumps.
let private filterBoxes (s: FilterSet) =
    [
        "Filter 1", s.Filter1
        "Filter 2", s.Filter2
        "Filter 2 Exc", s.Filter2Exception
        "Zero", s.Zero
        "OTP 1", s.Otp1
        "OTP 2", s.Otp2
        "OTP 2 Plus", s.Otp2Plus
        "MF3", s.Mf3
        "SMK", s.SmKey
        "SMK Plus", s.SmKeyPlus
        "Counter", s.Counter
        "cMake", s.CounterMake
        "cDelete", s.CounterDelete
        "Only ILogic", s.ILogic
        "Only MPlus", s.MPlus
        "Local filter EN", s.LocalFilterEn
        "Allow all local filers to work independently", s.AllowAllLocalFilterWork
    ]

[<Theory>]
[<InlineData("m1-1.0.11-filters-read")>]
[<InlineData("m15-1.0.1-allon-setfilter")>]
[<InlineData("m15-1.0.1-alloff-setfilter")>]
[<InlineData("m15-1.0.1-f1-f2exc-setfilter")>]
let ``filter decode plus the interlock matches the original's check boxes, Zero inverted on Matrix-II (reference-screen)``
    (name: string)
    =
    let r = run name
    let caps = Capabilities.ofDevice (DeviceInfo.tryDecode r.Version).Value

    let decoded =
        ((FilterBlock r.Filters.Value).Decode caps.ZeroInverted).WithInterlocks()

    let shown =
        filterBoxes decoded
        |> List.map (fun (caption, _) -> caption, snd (checkbox r caption))

    test <@ shown = filterBoxes decoded @>