/// The JSONL traffic log: same shape as probe.py's captures, so fixtures and tools read both.
module Gatesmith.Device.Tests.TrafficLogTests

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open Xunit
open Swensen.Unquote
open Gatesmith.Device

[<Fact>]
let ``first line is meta, then one object per entry`` () =
    let path = Path.Combine(Path.GetTempPath(), $"gatesmith-{Guid.NewGuid():N}.jsonl")

    try
        let meta = Dictionary<string, string>(dict [ "tool", "gatesmith"; "port", "COM11" ])

        do
            use log = new JsonlTrafficLog(path, meta)

            (log :> ITrafficLog).Write
                {
                    Time = DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero)
                    Direction = "tx"
                    Command = 0x28uy
                    Hex = "02 07 07 28 00 38 00"
                    Note = ""
                }

        let lines = File.ReadAllLines path
        let meta = JsonDocument.Parse(lines[0]).RootElement.GetProperty("meta")
        let entry = JsonDocument.Parse(lines[1]).RootElement
        // JsonElement is a struct: read it outside the quotations.
        let port = meta.GetProperty("port").GetString()
        let dir = entry.GetProperty("dir").GetString()
        let cmd = entry.GetProperty("cmd").GetString()
        let hasNote, _ = entry.TryGetProperty "note"
        test <@ lines.Length = 2 @>
        test <@ port = "COM11" && dir = "tx" && cmd = "28" && not hasNote @>
    finally
        File.Delete path