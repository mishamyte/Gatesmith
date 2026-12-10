namespace Gatesmith.Device

open System
open System.IO
open System.Text
open System.Text.Json
open Gatesmith.Protocol

/// How a backup's reader compares with the connected one.
type BackupMatch =
    /// Same model and firmware.
    | Same = 0
    /// Same model, other firmware: may be restored; restore and filters --from warn first.
    | OtherFirmware = 1
    /// Another model: never restored.
    | OtherModel = 2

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

    /// Format 2 gives each section its own schema; format 1 (hex strings) is still read.
    [<Literal>]
    let CurrentFormat = 2

    /// The layout of one section's data, versioned apart from the file format. Any other schema makes the whole
    /// backup unreadable; the FormatException names the section.
    [<Literal>]
    let SectionSchema = 1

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
            // Always the current layout, so always the current format (also for a backup read from format 1).
            w.WriteNumber("format", CurrentFormat)
            w.WriteString("created", b.Created.ToUniversalTime().ToString("O"))
            w.WriteString("tool", b.Tool)
            w.WriteStartObject("reader")
            w.WriteNumber("model", int d.ModelByte)
            w.WriteString("name", name d)
            w.WriteString("firmware", string d.Firmware)
            w.WriteString("version", Hex.format b.Version)
            w.WriteEndObject()

            let section (n: string) (data: byte[]) =
                w.WriteStartObject n
                w.WriteNumber("schema", SectionSchema)
                w.WriteString("data", Hex.format data)
                w.WriteEndObject()

            section "params" b.Params

            if b.Filters.Length = 0 then
                w.WriteNull("filters")
            else
                section "filters" b.Filters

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
            with
            | :? FormatException
            | :? ArgumentException -> bad $"'{n}' is not a hex string"

        // JsonElement accessors throw InvalidOperationException for a value of the wrong kind.
        let typed (f: unit -> 'T) =
            try
                f ()
            with :? InvalidOperationException as e ->
                bad $"a value has the wrong type ({e.Message})"

        if root.ValueKind <> JsonValueKind.Object then
            bad "the file is not a JSON object"

        let format = typed (fun () -> (prop root "format").GetInt32())

        if format < 1 || format > CurrentFormat then
            bad $"format {format}; this Gatesmith reads formats 1 to {CurrentFormat}"

        // Format 1 holds each section as a hex string, format 2 as {"schema", "data"}.
        let section (n: string) =
            if format = 1 then
                hexOf root n
            else
                let s = prop root n

                if s.ValueKind <> JsonValueKind.Object then
                    bad $"'{n}' is not an object"

                let schema = typed (fun () -> (prop s "schema").GetInt32())

                if schema <> SectionSchema then
                    bad $"'{n}' has schema {schema}; this Gatesmith reads schema {SectionSchema}"

                hexOf s "data"

        let reader = prop root "reader"

        if reader.ValueKind <> JsonValueKind.Object then
            bad "'reader' is not an object"

        let version = hexOf reader "version"
        let parameters = section "params"

        let filters =
            match (prop root "filters").ValueKind with
            | JsonValueKind.Null -> [||]
            | _ -> section "filters"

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

    /// The one reader-identity check: the model, then the firmware (the whole 28 reply).
    [<CompiledName("Match")>]
    let matchReader (b: Backup) (device: DeviceInfo) =
        if b.Device.ModelByte <> device.ModelByte then
            BackupMatch.OtherModel
        elif b.Version <> device.Raw then
            BackupMatch.OtherFirmware
        else
            BackupMatch.Same

    /// None when `device` is the backup's model; otherwise the reason. Enough for a filter block (the caller checks
    /// the block itself); a parameter restore uses `paramsRefusal`.
    [<CompiledName("Refusal")>]
    let refusal (b: Backup) (device: DeviceInfo) : string option =
        let saved = b.Device

        match matchReader b device with
        | BackupMatch.OtherModel ->
            Some
                $"this backup is from model {saved.ModelByte} ({name saved}); the reader is model {device.ModelByte} ({name device})"
        | _ -> None

    /// As `refusal`, for a parameter restore: also refused when the reader sends a block of another length.
    [<CompiledName("ParamsRefusal")>]
    let paramsRefusal (b: Backup) (device: DeviceInfo) (paramsLength: int) : string option =
        match refusal b device with
        | Some reason -> Some reason
        | None when b.Params.Length <> paramsLength ->
            Some $"the backup has {b.Params.Length} parameter bytes, the reader sends {paramsLength}"
        | None -> None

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

    /// Null when `device` is the backup's model; otherwise the reason. Enough for a filter block (the caller checks
    /// the block itself); a parameter restore uses ParamsRefusalFor.
    member b.RefusalFor(device) : string | null =
        match Backup.refusal b device with
        | Some reason -> reason
        | None -> null

    /// Null when this backup's parameters may be written to `device`, whose 2A data is `paramsLength` bytes long.
    member b.ParamsRefusalFor(device, paramsLength: int) : string | null =
        match Backup.paramsRefusal b device paramsLength with
        | Some reason -> reason
        | None -> null

    member b.Match(device) = Backup.matchReader b device