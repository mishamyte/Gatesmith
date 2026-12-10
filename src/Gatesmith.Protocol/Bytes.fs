namespace Gatesmith.Protocol

open System

/// Hex helpers for logs and tests.
[<RequireQualifiedAccess>]
module Hex =

    /// Upper-case hex pairs separated by spaces: "02 07 07".
    [<CompiledName("Format")>]
    let format (bytes: byte[]) : string =
        String.Join(" ", bytes |> Array.map (fun b -> b.ToString("X2")))

    /// Parses hex pairs; spaces and dashes are ignored.
    [<CompiledName("Parse")>]
    let parse (text: string) : byte[] =
        let s = text.Replace(" ", "").Replace("-", "")

        if s.Length % 2 <> 0 then
            invalidArg (nameof text) "odd number of hex digits"

        Convert.FromHexString s

    /// Parses hex pairs, or None when the text is not hex.
    let tryParse (text: string) : byte[] option =
        try
            Some(parse text)
        with
        | :? FormatException
        | :? ArgumentException -> None

/// The checksum of every normal-mode frame: the plain 16-bit sum of all preceding bytes, no seed, sent
/// little-endian (00_core §3).
[<RequireQualifiedAccess>]
module Checksum =

    [<CompiledName("Sum16")>]
    let sum16 (bytes: byte[]) (offset: int) (count: int) : uint16 =
        let mutable s = 0

        for i in offset .. offset + count - 1 do
            s <- s + int bytes[i]

        uint16 (s &&& 0xFFFF)