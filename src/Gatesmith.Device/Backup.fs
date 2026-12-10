namespace Gatesmith.Device

open System
open System.IO
open System.Text
open System.Text.Json
open Gatesmith.Protocol

/// A restore point: the reader's own reply bytes, saved before every write. Versioned JSON, no reflection.
type Backup =
    {
        Format: int
        Created: DateTimeOffset
        Tool: string
        /// 28 reply data: build, minor, major, model.
        Version: byte[]
        /// 2A reply data.
        Params: byte[]
        /// 2B reply data; empty when the filters were not read.
        Filters: byte[]
    }

    member b.Device = (DeviceInfo.tryDecode b.Version).Value

[<RequireQualifiedAccess>]
module Backup =

    [<Literal>]
    let CurrentFormat = 1

    let private name (d: DeviceInfo) =
        if d.IsKnownModel then ModelName.code d.Model else "unknown"

    [<CompiledName("Create")>]
    let create (device: DeviceInfo) (p: ParamBlock) (filters: FilterBlock | null) (tool: string) (now: DateTimeOffset) =
        {
            Format = CurrentFormat
            Created = now
            Tool = tool
            Version = Array.copy device.Raw
            Params = p.Raw
            Filters =
                match filters with
                | null -> [||]
                | f -> f.Raw
        }

    [<CompiledName("ToJson")>]
    let toJson (b: Backup) : string =
        use ms = new MemoryStream()

        do
            use w = new Utf8JsonWriter(ms, JsonWriterOptions(Indented = true))
            let d = b.Device
            w.WriteStartObject()
            w.WriteNumber("format", b.Format)
            w.WriteString("created", b.Created.ToUniversalTime().ToString("O"))
            w.WriteString("tool", b.Tool)
            w.WriteStartObject("reader")
            w.WriteNumber("model", int d.ModelByte)
            w.WriteString("name", name d)
            w.WriteString("firmware", string d.Firmware)
            w.WriteString("version", Hex.format b.Version)
            w.WriteEndObject()
            w.WriteString("params", Hex.format b.Params)

            if b.Filters.Length = 0 then
                w.WriteNull("filters")
            else
                w.WriteString("filters", Hex.format b.Filters)

            w.WriteEndObject()

        Encoding.UTF8.GetString(ms.ToArray()) + "\n"

    /// Reads a backup; FormatException says what is wrong with it.
    [<CompiledName("OfJson")>]
    let ofJson (text: string) : Backup =
        let bad (why: string) =
            raise (FormatException $"not a Gatesmith backup: {why}")

        let root =
            try
                JsonDocument.Parse(text).RootElement
            with :? JsonException as e ->
                bad e.Message

        let prop (e: JsonElement) (n: string) =
            match e.TryGetProperty n with
            | true, v -> v
            | _ -> bad $"'{n}' is missing"

        let hexOf (e: JsonElement) (n: string) =
            let v = prop e n

            if v.ValueKind <> JsonValueKind.String then
                bad $"'{n}' is not a hex string"

            try
                Hex.parse (v.GetString() |> string)
            with :? FormatException ->
                bad $"'{n}' is not a hex string"

        // JsonElement accessors throw InvalidOperationException for a value of the wrong kind.
        let typed (f: unit -> 'T) =
            try
                f ()
            with :? InvalidOperationException as e ->
                bad $"a value has the wrong type ({e.Message})"

        if root.ValueKind <> JsonValueKind.Object then
            bad "the file is not a JSON object"

        let format = typed (fun () -> (prop root "format").GetInt32())

        if format <> CurrentFormat then
            bad $"format {format}; this Gatesmith reads format {CurrentFormat}"

        let reader = prop root "reader"

        if reader.ValueKind <> JsonValueKind.Object then
            bad "'reader' is not an object"

        let version = hexOf reader "version"
        let parameters = hexOf root "params"

        let filters =
            match (prop root "filters").ValueKind with
            | JsonValueKind.Null -> [||]
            | _ -> hexOf root "filters"

        if version.Length <> 4 then
            bad "'reader.version' must be 4 bytes"

        if parameters.Length < 4 then
            bad "'params' must be at least 4 bytes"

        if filters.Length <> 0 && filters.Length <> 32 then
            bad "'filters' must be 32 bytes"

        {
            Format = format
            Created =
                typed (fun () ->
                    match DateTimeOffset.TryParse((prop root "created").GetString() |> string) with
                    | true, t -> t
                    | _ -> bad "'created' is not a date")
            Tool = typed (fun () -> (prop root "tool").GetString() |> string)
            Version = version
            Params = parameters
            Filters = filters
        }

    /// None when `b` may be restored onto `device`; otherwise the reason it may not.
    [<CompiledName("Refusal")>]
    let refusal (b: Backup) (device: DeviceInfo) : string option =
        let saved = b.Device

        if saved.ModelByte <> device.ModelByte then
            Some
                $"this backup is from model {saved.ModelByte} ({name saved}); the reader is model {device.ModelByte} ({name device})"
        else
            None

    /// The backup comes from another firmware version of the same model: allowed, but worth a warning.
    [<CompiledName("FirmwareDiffers")>]
    let firmwareDiffers (b: Backup) (device: DeviceInfo) =
        Hex.format b.Version <> Hex.format device.Raw

/// The same functions as members, for C#.
type Backup with

    /// A backup with the filter block.
    static member Create(device: DeviceInfo, p: ParamBlock, filters: FilterBlock, tool: string, now: DateTimeOffset) =
        Backup.create device p filters tool now

    /// A backup without filters (they were not read).
    static member Create(device: DeviceInfo, p: ParamBlock, tool: string, now: DateTimeOffset) =
        Backup.create device p null tool now

    static member OfJson(text) = Backup.ofJson text

    member b.ToJson() = Backup.toJson b

    /// Null when this backup may be restored onto `device`; otherwise the reason it may not.
    member b.RefusalFor(device) : string | null =
        match Backup.refusal b device with
        | Some reason -> reason
        | None -> null

    member b.FirmwareDiffers(device) = Backup.firmwareDiffers b device