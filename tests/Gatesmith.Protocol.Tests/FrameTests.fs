/// Frames from the spec cheat sheet (source: spec-only) and parsing behaviour.
module Gatesmith.Protocol.Tests.FrameTests

open System
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Protocol.Tests.Fixtures

[<Theory>]
[<InlineData("version", "02 07 07 28 00 38 00")>]
[<InlineData("readParams", "02 07 07 2A 00 3A 00")>]
[<InlineData("readFilters", "02 07 07 2B 00 3B 00")>]
[<InlineData("readMode", "02 07 07 1D 00 2D 00")>]
[<InlineData("filterAutoSet", "02 07 07 2C 00 3C 00")>]
[<InlineData("restart", "02 07 06 1E 2D 00")>]
[<InlineData("enterBoot", "02 07 06 E0 EF 00")>]
let ``request frames match the spec`` (name: string, expected: string) =
    let frame =
        match name with
        | "version" -> Requests.version ()
        | "readParams" -> Requests.readParams ()
        | "readFilters" -> Requests.readFilters ()
        | "readMode" -> Requests.readMode ()
        | "filterAutoSet" -> Requests.filterAutoSet ()
        | "restart" -> Requests.restart ()
        | "enterBoot" -> Requests.enterBoot ()
        | _ -> failwith name

    test <@ Hex.format frame = expected @>

[<Theory>]
[<InlineData(0, "02 07 08 5E 00 00 6F 00")>]
[<InlineData(1, "02 07 08 5E 01 00 70 00")>]
[<InlineData(31, "02 07 08 5E 01 0F 7F 00")>]
let ``key slot frames follow the original's key test`` (slot: int, expected: string) =
    test <@ Hex.format (Requests.readKeySlot slot) = expected @>

[<Fact>]
let ``key slot outside 0..31 is refused`` () =
    raises<ArgumentException> <@ Requests.readKeySlot 32 @>

[<Fact>]
let ``risk levels`` () =
    test <@ Requests.riskOf Command.ReadKeySlot = Risk.Read @>
    test <@ Requests.riskOf Command.WriteFilters = Risk.ConfigWrite @>
    test <@ Requests.riskOf Command.EnterBoot = Risk.Disruptive @>
    test <@ Requests.riskOf 0x5Fuy = Risk.Forbidden @>

[<Fact>]
let ``parse skips garbage up to the next start byte`` () =
    let buf = hex "FF 00 02 07 0B 28 55 1C 07 01 04 B9 00"
    test <@ Frame.parse buf buf.Length = ParseResult.Skip 2 @>
    let r = reply buf[2..]
    test <@ r.Command = 0x28uy && r.IsOk && Hex.format r.Data = "1C 07 01 04" @>

[<Fact>]
let ``parse waits for a split frame`` () =
    let buf = hex "02 07 0B 28 55 1C"
    test <@ Frame.parse buf buf.Length = ParseResult.NeedMore @>
    test <@ Frame.parse buf 2 = ParseResult.NeedMore @>

[<Fact>]
let ``bad checksum is reported, and consumes one byte to resync`` () =
    let buf = hex "02 07 0B 28 55 1C 07 01 04 B9 01"
    let r = Frame.parse buf buf.Length
    test <@ r = ParseResult.BadChecksum buf @>
    test <@ Frame.consumed r = 1 @>

[<Fact>]
let ``length below the minimum reply cannot start a frame`` () =
    let buf = hex "02 07 05 28 55 00 00"
    test <@ Frame.parse buf buf.Length = ParseResult.Skip 1 @>

[<Fact>]
let ``a refusal with no data parses (5E on CP-Z-2)`` () =
    let r = reply (hex "02 07 07 5E 02 70 00")
    test <@ not r.IsOk && r.Status = 0x02uy && r.Data.Length = 0 @>

[<Fact>]
let ``5E replies are masked for logs`` () =
    let raw = hex "02 07 0D 5E 55 A0 A1 A2 A3 A4 A5 00 00"
    test <@ Redaction.forLog Command.ReadKeySlot true raw = "02 07 0D 5E 55 ** ** ** ** ** ** ** **" @>
    test <@ Redaction.forLog Command.Version true raw = Hex.format raw @>