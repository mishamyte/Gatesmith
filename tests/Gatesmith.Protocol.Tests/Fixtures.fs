/// Access to fixtures/: real captures and expected values with their sources.
module Gatesmith.Protocol.Tests.Fixtures

open System
open System.IO
open System.Text.Json
open Gatesmith.Protocol

let hex (s: string) = Hex.parse s

/// The repository root (the folder holding Gatesmith.slnx).
let root =
    let rec up (d: DirectoryInfo | null) =
        match d with
        | null -> failwith "Gatesmith.slnx not found above the test binaries"
        | d when File.Exists(Path.Combine(d.FullName, "Gatesmith.slnx")) -> d.FullName
        | d -> up d.Parent

    up (DirectoryInfo AppContext.BaseDirectory)

/// A path under tests/fixtures.
let path (rel: string) =
    Path.Combine(root, "tests", "fixtures", rel.Replace('/', Path.DirectorySeparatorChar))

/// JSON objects of a .jsonl file.
let jsonl (rel: string) =
    File.ReadAllLines(path rel)
    |> Array.filter (fun l -> l.Trim() <> "")
    |> Array.map (fun l -> JsonDocument.Parse(l).RootElement)

let str (e: JsonElement) (name: string) =
    match e.TryGetProperty name with
    | true, v when v.ValueKind = JsonValueKind.String -> v.GetString() |> Option.ofObj
    | _ -> None

/// probe.py or gatesmith traffic logs: the first received frame for each command, as raw bytes.
let probeReplies (rel: string) : Map<string, byte[]> =
    jsonl rel
    |> Array.choose (fun e ->
        match str e "dir", str e "cmd", str e "hex" with
        | Some "rx", Some cmd, Some h when not (h.Contains '*') -> Some(cmd, hex h)
        | _ -> None)
    |> Array.rev
    |> Map.ofArray

/// Frida captures of the original: each TX frame followed by the bytes it read back (header + rest, joined).
let referenceExchanges (rel: string) : (byte[] * byte[]) list =
    let events =
        jsonl rel
        |> Array.choose (fun e ->
            match str e "ev", str e "hex" with
            | Some("tx" | "rx" as ev), Some h -> Some(ev, hex h)
            | _ -> None)
        |> List.ofArray

    let rec go acc evs =
        match evs with
        | ("tx", t) :: rest ->
            let rx =
                rest
                |> List.takeWhile (fun (ev, _) -> ev = "rx")
                |> List.collect (snd >> List.ofArray)

            go ((t, Array.ofList rx) :: acc) (rest |> List.skipWhile (fun (ev, _) -> ev = "rx"))
        | _ :: rest -> go acc rest
        | [] -> List.rev acc

    go [] events

type Expectation =
    {
        Field: string
        Value: string
        Source: string
    }

let knownSources =
    set [ "reference-screen"; "reference-traffic"; "hardware"; "spec-only" ]

let expectations (rel: string) =
    let doc = JsonDocument.Parse(File.ReadAllText(path rel)).RootElement

    [
        for e in doc.GetProperty("expect").EnumerateArray() ->
            {
                Field = e.GetProperty("field").GetString() |> string
                Value = e.GetProperty("value").GetString() |> string
                Source = e.GetProperty("source").GetString() |> string
            }
    ]

/// Parses one complete reply or fails the test.
let reply (raw: byte[]) =
    match Frame.parse raw raw.Length with
    | ParseResult.Frame(r, _) -> r
    | other -> failwith $"not a valid reply: {Hex.format raw} -> {other.GetType().Name}"

/// A synthetic firmware file (`.rom`, C §2): `payload` bytes, the banner, u32 banner length, u32 size.
let rom (banner: string) (payload: int) =
    let text = Text.Encoding.ASCII.GetBytes banner
    let size = payload + text.Length + 8

    Array.concat
        [
            Array.init payload byte
            text
            BitConverter.GetBytes(uint32 text.Length)
            BitConverter.GetBytes(uint32 size)
        ]