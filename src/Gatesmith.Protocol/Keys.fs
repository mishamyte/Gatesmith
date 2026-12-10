namespace Gatesmith.Protocol

/// What a key from the 5E key table looks like, without revealing it.
type KeyKind =
    | Default = 0
    | MadA = 1
    | MadB = 2
    | Ndef = 3
    | AllZero = 4
    | Custom = 5

[<RequireQualifiedAccess>]
module KeySlot =

    /// Sector for slot 0..31 (slot >> 1). Inferred from the original configurator's key test.
    [<CompiledName("Sector")>]
    let sector (slot: int) = slot >>> 1

    /// 'A' for even slots, 'B' for odd ones. Inferred from the original configurator's key test.
    [<CompiledName("KeyLetter")>]
    let keyLetter (slot: int) = if slot &&& 1 = 1 then 'B' else 'A'

    [<CompiledName("Classify")>]
    let classify (key: byte[]) =
        match Hex.format key with
        | "FF FF FF FF FF FF" -> KeyKind.Default
        | "A0 A1 A2 A3 A4 A5" -> KeyKind.MadA
        | "B0 B1 B2 B3 B4 B5" -> KeyKind.MadB
        | "D3 F7 D3 F7 D3 F7" -> KeyKind.Ndef
        | "00 00 00 00 00 00" -> KeyKind.AllZero
        | _ -> KeyKind.Custom

/// What may be written to a log. Logs must never carry key-table bytes.
[<RequireQualifiedAccess>]
module Redaction =

    /// Hex for a log line. In a 5E reply everything after the status byte (key + checksum) is masked.
    [<CompiledName("ForLog")>]
    let forLog (command: byte) (isReply: bool) (raw: byte[]) =
        if command = Command.ReadKeySlot && isReply && raw.Length > 5 then
            Hex.format raw[0..4] + String.replicate (raw.Length - 5) " **"
        else
            Hex.format raw