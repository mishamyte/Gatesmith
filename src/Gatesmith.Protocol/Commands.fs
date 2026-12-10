namespace Gatesmith.Protocol

/// Command bytes (offset 3). 5F (key-table write) is deliberately absent.
[<RequireQualifiedAccess>]
module Command =

    [<Literal>]
    let WriteParams = 0x1Cuy

    [<Literal>]
    let ReadMode = 0x1Duy

    [<Literal>]
    let Restart = 0x1Euy

    [<Literal>]
    let Z2FilterCode = 0x1Fuy

    [<Literal>]
    let Version = 0x28uy

    [<Literal>]
    let ReadParams = 0x2Auy

    [<Literal>]
    let ReadFilters = 0x2Buy

    [<Literal>]
    let WriteFilters = 0x2Cuy

    [<Literal>]
    let ReadKeySlot = 0x5Euy

    [<Literal>]
    let EnterBoot = 0xE0uy

/// How much a command can change. Gatesmith asks for more confirmation as this rises.
type Risk =
    /// Reads only.
    | Read = 0
    /// Changes the reader's configuration.
    | ConfigWrite = 1
    /// Interrupts the reader (restart, bootloader).
    | Disruptive = 2
    /// Anything Gatesmith does not send.
    | Forbidden = 3

/// Ready-made request frames for the commands that take no edited data.
[<RequireQualifiedAccess>]
module Requests =

    [<CompiledName("Version")>]
    let version () = Frame.request Command.Version [| 0uy |]

    [<CompiledName("ReadParams")>]
    let readParams () =
        Frame.request Command.ReadParams [| 0uy |]

    [<CompiledName("ReadFilters")>]
    let readFilters () =
        Frame.request Command.ReadFilters [| 0uy |]

    [<CompiledName("ReadMode")>]
    let readMode () =
        Frame.request Command.ReadMode [| 0uy |]

    /// Key-table slot 0..31: data = slot&1 (key A/B?), slot>>1 (sector?). A test-only command in the original configurator.
    [<CompiledName("ReadKeySlot")>]
    let readKeySlot (slot: int) =
        if slot < 0 || slot > 31 then
            invalidArg (nameof slot) "slot is 0..31"

        Frame.request Command.ReadKeySlot [| byte (slot &&& 1); byte (slot >>> 1) |]

    /// Automatic filter setup: 2C 00, no payload.
    [<CompiledName("FilterAutoSet")>]
    let filterAutoSet () =
        Frame.request Command.WriteFilters [| 0uy |]

    [<CompiledName("Restart")>]
    let restart () = Frame.request Command.Restart [||]

    [<CompiledName("EnterBoot")>]
    let enterBoot () = Frame.request Command.EnterBoot [||]

    [<CompiledName("RiskOf")>]
    let riskOf (command: byte) =
        match command with
        | Command.Version
        | Command.ReadParams
        | Command.ReadFilters
        | Command.ReadMode
        | Command.ReadKeySlot -> Risk.Read
        | Command.WriteParams
        | Command.WriteFilters
        | Command.Z2FilterCode -> Risk.ConfigWrite
        | Command.Restart
        | Command.EnterBoot -> Risk.Disruptive
        | _ -> Risk.Forbidden