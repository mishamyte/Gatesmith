/// Read operations: which requests go out (in the original order, plus 2B on the CP-Z-2 MF-I), and what comes back.
module Gatesmith.Device.Tests.ReaderTests

open System.Threading
open Xunit
open Swensen.Unquote
open Gatesmith.Protocol
open Gatesmith.Device
open Gatesmith.Device.Tests.FakeLink

let private ct = CancellationToken.None

/// A result field that the F# type marks `| null`; quotations lose that mark, so test it outside them.
let private present (x: obj | null) = not (isNull x)

let private paramsOf (r: ReadResult) =
    match box r.Params with
    | :? ParamBlock as p -> p
    | _ -> failwith "2A data missing"

let private filtersOf (r: ReadResult) =
    match box r.Filters with
    | :? FilterBlock as f -> f
    | _ -> failwith "2B data missing"

/// A Matrix-II's version reply: model 1, firmware 1.0.11.
let private matrix2 = replyFrame Command.Version 0x55uy (hex "0B 00 01 01")

let private cpz2 =
    byCommand
        [
            Command.Version, [ Cpz2.version ]
            Command.ReadParams, [ Cpz2.parameters ]
            Command.ReadFilters, [ Cpz2.filters ]
            Command.ReadKeySlot, [ Cpz2.keyRefused ]
        ]

[<Fact>]
let ``CP-Z-2 in protected mode: a read sends 28 and 2A, as the original does, then 2B (hardware)`` () =
    task {
        let s, link, _, _ = session cpz2
        let! r = Reader(s).ReadAllAsync(false, ct)

        test <@ link.Written = [ "02 07 07 28 00 38 00"; "02 07 07 2A 00 3A 00"; "02 07 07 2B 00 3B 00" ] @>

        test
            <@
                r.Device.Is Model.Cpz2Mfi
                && not r.FiltersReadByDefault
                && r.FiltersRead = BlockRead.Read
            @>

        test
            <@
                (filtersOf r).HasValidHeader
                && (paramsOf r).Mode = 1
                && r.ParamsRead = BlockRead.Read
            @>
    }

/// 2B on a CP-Z-2 is beyond the original's read: silence or a broken frame leaves the filters unread, not the reader.
[<Theory>]
[<InlineData("silence")>]
[<InlineData("broken")>]
let ``a CP-Z-2 that gives no usable 2B reply is read without its filters`` (reply: string) =
    task {
        let filters = if reply = "broken" then [ corrupt Cpz2.filters ] else []

        let s, link, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ Cpz2.version ]
                        Command.ReadParams, [ Cpz2.parameters ]
                        Command.ReadFilters, filters
                    ]
            )

        let! r = Reader(s).ReadAllAsync(false, ct)
        let filtersStatus = Option.ofNullable r.FiltersStatus
        let hasFilters = present r.Filters
        test <@ link.Written |> List.last = "02 07 07 2B 00 3B 00" @>
        test <@ filtersStatus = None && not hasFilters && r.FiltersRead = BlockRead.Unanswered @>
        test <@ r.ParamsRead = BlockRead.Read @>
    }

[<Fact>]
let ``a CP-Z-2's silence to 2B costs one timeout: the read retries only the original's requests`` () =
    task {
        let s, link =
            sessionWith
                SessionOptions.Default
                (NullTrafficLog())
                (byCommand [ Command.Version, [ Cpz2.version ]; Command.ReadParams, [ Cpz2.parameters ] ])

        let! r = Reader(s).ReadAllAsync(false, ct)
        let sent2B = link.Written |> List.filter ((=) "02 07 07 2B 00 3B 00") |> List.length
        test <@ sent2B = 1 && r.FiltersRead = BlockRead.Unanswered @>
    }

[<Fact>]
let ``a probe of 2B that gets no reply keeps the rest of the read`` () =
    task {
        let s, _, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ matrix2 ]
                        Command.ReadParams, [ replyFrame Command.ReadParams 0x55uy (hex "00 00 00 00 A7") ]
                    ]
            )

        let! r = Reader(s).ReadAllAsync(true, ct)
        test <@ r.FiltersRead = BlockRead.Unanswered && r.ParamsRead = BlockRead.Read @>
    }

[<Fact>]
let ``a CP-Z-2 that refuses 2B is read without its filters`` () =
    task {
        let s, _, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ Cpz2.version ]
                        Command.ReadParams, [ Cpz2.parameters ]
                        Command.ReadFilters, [ replyFrame Command.ReadFilters 0x02uy [||] ]
                    ]
            )

        let! r = Reader(s).ReadAllAsync(false, ct)
        let filtersStatus = Option.ofNullable r.FiltersStatus
        let hasFilters = present r.Filters
        test <@ filtersStatus = Some 2uy && not hasFilters && r.FiltersRead = BlockRead.Refused @>

        test
            <@
                r.ParamsRead = BlockRead.Read
                && r.FirmwareRefusesFilters
                && not r.FiltersNeedMasterMode
            @>
    }

/// Reader mode and own-key mode: the CP-Z-2 is read as the original reads it.
[<Theory>]
[<InlineData("00 00 00 00 A7")>]
[<InlineData("02 00 00 00 A5")>]
let ``CP-Z-2 outside protected mode: a read sends 28 and 2A only`` (parameters: string) =
    task {
        let s, link, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ Cpz2.version ]
                        Command.ReadParams, [ replyFrame Command.ReadParams 0x55uy (hex parameters) ]
                        Command.ReadFilters, [ Cpz2.filters ]
                    ]
            )

        let! r = Reader(s).ReadAllAsync(false, ct)
        test <@ link.Written = [ "02 07 07 28 00 38 00"; "02 07 07 2A 00 3A 00" ] @>
        test <@ r.FiltersRead = BlockRead.NotSent @>
    }

[<Fact>]
let ``CP-Z-2 with probeFilters also reads 2B (hardware)`` () =
    task {
        let s, link, _, _ = session cpz2
        let! r = Reader(s).ReadAllAsync(true, ct)
        test <@ link.Written |> List.last = "02 07 07 2B 00 3B 00" @>
        test <@ (filtersOf r).HasValidHeader @>
    }

[<Fact>]
let ``Matrix-II in protected mode: a read includes 2B`` () =
    task {
        let s, link, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ matrix2 ]
                        Command.ReadParams, [ Cpz2.parameters ]
                        Command.ReadFilters, [ Cpz2.filters ]
                    ]
            )

        let! r = Reader(s).ReadAllAsync(false, ct)
        test <@ link.Written.Length = 3 && r.FiltersReadByDefault @>
        test <@ r.Capabilities.FilterLayout = FilterLayout.ZeroInverted @>
    }

/// A probe changes nothing here: 2B is the original's request either way.
[<Theory>]
[<InlineData(false)>]
[<InlineData(true)>]
let ``Matrix-II in protected mode that refuses 2B needs master mode, as the original says`` (probe: bool) =
    task {
        let s, _, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ matrix2 ]
                        Command.ReadParams, [ Cpz2.parameters ]
                        Command.ReadFilters, [ replyFrame Command.ReadFilters 0x02uy [||] ]
                    ]
            )

        let! r = Reader(s).ReadAllAsync(probe, ct)

        test
            <@
                r.FiltersRead = BlockRead.Refused
                && r.FiltersNeedMasterMode
                && not r.FirmwareRefusesFilters
            @>
    }

/// 2B on a Matrix-II in protected mode is the original's request, probe or not: retried once, and silence fails the
/// whole read. It never ends as Unanswered, so a note can say the reader answered when the filters cannot be read.
[<Theory>]
[<InlineData(false)>]
[<InlineData(true)>]
let ``Matrix-II in protected mode: silence to 2B fails the read, probe or not`` (probe: bool) =
    task {
        let s, link =
            sessionWith
                SessionOptions.Default
                (NullTrafficLog())
                (byCommand [ Command.Version, [ matrix2 ]; Command.ReadParams, [ Cpz2.parameters ] ])

        let! e =
            Assert.ThrowsAsync<DeviceException>(fun () -> Reader(s).ReadAllAsync(probe, ct) :> _)

        let sent2B = link.Written |> List.filter ((=) "02 07 07 2B 00 3B 00") |> List.length
        test <@ e.Code = ErrorCode.NoReply && sent2B = 2 @>
    }

[<Fact>]
let ``a refused 2A leaves Params empty and keeps the status`` () =
    task {
        let s, _, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ Cpz2.version ]
                        Command.ReadParams, [ replyFrame Command.ReadParams 0x02uy [||] ]
                    ]
            )

        let! r = Reader(s).ReadAllAsync(false, ct)
        let status = Option.ofNullable r.ParamsStatus
        let hasParams = present r.Params
        test <@ not hasParams && status = Some 0x02uy && r.ParamsRead = BlockRead.Refused @>

        test
            <@
                r.FiltersRead = BlockRead.NotSent
                && not r.InProtectedMode
                && not r.FirmwareRefusesFilters
            @>
    }

[<Fact>]
let ``an accepted 2A too short to decode is told apart from a refusal`` () =
    task {
        let s, _, _, _ =
            session (
                byCommand
                    [
                        Command.Version, [ Cpz2.version ]
                        Command.ReadParams, [ replyFrame Command.ReadParams 0x55uy (hex "01 00") ]
                    ]
            )

        let! r = Reader(s).ReadAllAsync(false, ct)
        let hasParams = present r.Params
        test <@ not hasParams && r.ParamsRead = BlockRead.TooShort @>
    }

[<Fact>]
let ``key read stops at the first refusal (hardware: 5E refused)`` () =
    task {
        let s, link, _, _ = session cpz2
        let! slots = Reader(s).ReadKeysAsync(ct)
        test <@ slots.Length = 1 && slots[0].Refused && slots[0].Status = 0x02uy @>
        test <@ link.Written.Length = 1 @>
    }

[<Fact>]
let ``key read classifies keys and continues while they come`` () =
    task {
        let mutable n = 0

        let respond (request: byte[]) =
            n <- n + 1

            if n <= 2 then
                [ replyFrame Command.ReadKeySlot 0x55uy (hex "FF FF FF FF FF FF") ]
            else
                [ Cpz2.keyRefused ]

        let s, _, _, _ = session respond
        let! slots = Reader(s).ReadKeysAsync(ct)
        test <@ slots.Length = 3 @>
        let kind = Option.ofNullable slots[0].Kind
        test <@ kind = Some KeyKind.Default && slots[2].Refused @>
    }

[<Fact>]
let ``Z2USB-MF: a read sends 28 only; probeParams and probeFilters add 2A and 2B (hardware)`` () =
    task {
        let refused cmd = replyFrame cmd 0x02uy [||]

        let z2 =
            byCommand
                [
                    Command.Version, [ Z2.version ]
                    Command.ReadParams, [ refused Command.ReadParams ]
                    Command.ReadFilters, [ refused Command.ReadFilters ]
                ]

        let s, link, _, _ = session z2
        let! plain = Reader(s).ReadAllAsync(false, ct)
        test <@ link.Written = [ "02 07 07 28 00 38 00" ] @>

        test
            <@
                plain.Device.Is Model.Z2UsbMf
                && Option.ofNullable plain.ParamsStatus = None
                && plain.ParamsRead = BlockRead.NotSent
            @>

        let s, link, _, _ = session z2
        let! probed = Reader(s).ReadAllAsync(true, true, ct)
        let hasParams, hasFilters = present probed.Params, present probed.Filters
        test <@ link.Written = [ "02 07 07 28 00 38 00"; "02 07 07 2A 00 3A 00"; "02 07 07 2B 00 3B 00" ] @>
        test <@ Option.ofNullable probed.ParamsStatus = Some 0x02uy && not hasParams @>
        test <@ Option.ofNullable probed.FiltersStatus = Some 0x02uy && not hasFilters @>
        test <@ probed.ParamsRead = BlockRead.Refused && probed.FiltersRead = BlockRead.Refused @>
        test <@ not probed.FirmwareRefusesFilters @>
    }